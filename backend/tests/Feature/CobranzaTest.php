<?php

namespace Tests\Feature;

use App\Models\AuditLog;
use App\Models\Cargo;
use App\Models\Community;
use App\Models\Device;
use App\Models\Pago;
use App\Models\Roles;
use App\Models\SyncChange;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Str;
use Laravel\Sanctum\Sanctum;
use Tests\TestCase;

/**
 * Cobranza (M7): cada cargo se paga completo, con folio; el cobrador solo cobra lo suyo.
 */
class CobranzaTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    private User $admin;

    private User $cobrador;

    private string $deviceId;

    /** @var array{vivienda: string, familia: string} */
    private array $ana;

    /** @var array{vivienda: string, familia: string} */
    private array $beto;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        $this->travelTo('2026-10-15 10:00:00');

        $this->community = Community::factory()->create();
        $this->admin = User::factory()->forCommunity($this->community)->create(['name' => 'Ana Admin'])->assignRole(Roles::ADMIN);
        $this->cobrador = User::factory()->forCommunity($this->community)->create(['name' => 'José Cobrador'])->assignRole(Roles::COBRADOR);
        $this->useCommunity($this->community);
        $this->deviceId = (string) Str::uuid();
        Device::create(['id' => $this->deviceId, 'name' => 'Caja', 'receipt_prefix' => 'E01']);
        Sanctum::actingAs($this->admin);

        $this->ana = $this->family('Ana', 'Calle 1');
        $this->beto = $this->family('Beto', 'Calle 2');
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 9, 'amount_cents' => 15000])->assertCreated();
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 10])->assertCreated();
        $this->postJson('/api/v1/multas', ['familia_ids' => [$this->ana['familia']], 'description' => 'No asistió a la faena', 'amount_cents' => 10000, 'year' => 2026, 'month' => 10])->assertCreated();
        $this->postJson('/api/v1/asignaciones', ['cobrador_id' => $this->cobrador->id, 'vivienda_ids' => [$this->ana['vivienda']]])->assertCreated();
    }

    /** @return array{vivienda: string, familia: string} */
    private function family(string $given, string $address): array
    {
        $data = $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => $address],
            'titular' => ['given_names' => $given, 'paternal_surname' => 'López'],
            'familia' => ['name' => "Familia {$given}"],
        ])->assertCreated()->json('data');

        return ['vivienda' => $data['vivienda']['id'], 'familia' => $data['familia']['id']];
    }

    private function cargos(string $familiaId): array
    {
        return Cargo::where('familia_id', $familiaId)->orderBy('month')->orderBy('concept')->pluck('id')->all();
    }

    public function test_paying_marks_cells_and_reduces_debt(): void
    {
        $grid = $this->getJson("/api/v1/cobranza/familias/{$this->ana['familia']}")->assertOk()->json('data');
        $this->assertSame(['Cuota de septiembre 2026', 'Cuota de octubre 2026', 'Multa: No asistió a la faena (octubre 2026)'], array_column($grid, 'label'));
        $this->assertSame(['por_pagar', 'por_pagar', 'por_pagar'], array_column($grid, 'status'));

        $pago = $this->postJson('/api/v1/pagos', ['familia_id' => $this->ana['familia'], 'cargo_ids' => [$grid[0]['id'], $grid[2]['id']]])
            ->assertCreated()
            ->assertJsonPath('data.folio', 'W-000001')
            ->assertJsonPath('data.total_cents', 25000)
            ->assertJsonCount(2, 'data.lines');

        $grid = $this->getJson("/api/v1/cobranza/familias/{$this->ana['familia']}")->json('data');
        $this->assertSame(['pagado', 'por_pagar', 'pagado'], array_column($grid, 'status'));
        $this->assertSame('W-000001', $grid[0]['folio']);

        // Lo ya pagado no se cobra dos veces; lo que falta sí.
        $this->postJson('/api/v1/pagos', ['familia_id' => $this->ana['familia'], 'cargo_ids' => [$grid[0]['id']]])
            ->assertStatus(409)->assertJsonPath('error.code', 'already_paid')
            ->assertJsonPath('error.message', 'Cuota de septiembre 2026 ya se pagó con el folio W-000001.');
        $this->postJson('/api/v1/pagos', ['familia_id' => $this->ana['familia'], 'cargo_ids' => [$grid[1]['id']]])->assertJsonPath('data.folio', 'W-000002');

        $this->getJson('/api/v1/cobranza/buscar?search=calle 1')->assertJsonPath('data.0.familias.0.owed_cents', 0);
        $this->getJson('/api/v1/cobranza/buscar?search=calle 2')->assertJsonPath('data.0.familias.0.owed_cents', 30000);
        $this->postJson("/api/v1/padron/familias/{$this->ana['familia']}/deactivate")->assertOk(); // ya no debe nada
        $log = AuditLog::where('action', 'pago.created')->first();
        $this->assertSame(['Cuota de septiembre 2026', 'Multa: No asistió a la faena (octubre 2026)'], $log->data['conceptos']);
    }

    public function test_cannot_pay_other_family_voided_or_partial_cargos(): void
    {
        [$sep] = $this->cargos($this->beto['familia']);
        $this->postJson('/api/v1/pagos', ['familia_id' => $this->ana['familia'], 'cargo_ids' => [$sep]])
            ->assertStatus(422)->assertJsonPath('error.code', 'invalid_cargos');

        $this->postJson("/api/v1/movements/cargos/{$sep}/void", ['reason' => 'Exenta por acuerdo'])->assertOk();
        $this->postJson('/api/v1/pagos', ['familia_id' => $this->beto['familia'], 'cargo_ids' => [$sep]])
            ->assertStatus(409)->assertJsonPath('error.code', 'cargo_voided');

        // Desde un equipo, cobrar menos del monto se rechaza.
        [, $oct] = $this->cargos($this->beto['familia']);
        $this->postJson('/api/v1/sync/push', ['device_id' => $this->deviceId, 'mutations' => [[
            'mutation_id' => (string) Str::uuid(), 'entity' => 'pagos', 'entity_id' => (string) Str::uuid(), 'op' => 'create',
            'payload' => ['familia_id' => $this->beto['familia'], 'folio' => 'E01-000001', 'lines' => [['cargo_id' => $oct, 'amount_cents' => 10000]]],
        ]]])->assertJsonPath('data.results.0.code', 'partial_payment')
            ->assertJsonPath('data.results.0.message', 'Cuota de octubre 2026 se paga completo: $150.00.');
    }

    public function test_cobrador_collects_only_his_viviendas_offline(): void
    {
        Sanctum::actingAs($this->cobrador);
        $anaCargos = $this->cargos($this->ana['familia']);
        $push = fn (string $familia, array $cargos, string $folio, ?string $id = null) => $this->postJson('/api/v1/sync/push', ['device_id' => $this->deviceId, 'mutations' => [[
            'mutation_id' => (string) Str::uuid(), 'entity' => 'pagos', 'entity_id' => $id ?? (string) Str::uuid(), 'op' => 'create',
            'payload' => ['familia_id' => $familia, 'folio' => $folio, 'paid_at' => '2026-10-15T09:30:00-06:00',
                'lines' => array_map(fn ($c) => ['cargo_id' => $c, 'amount_cents' => Cargo::find($c)->amount_cents], $cargos)],
        ]]]);

        $id = (string) Str::uuid();
        $push($this->ana['familia'], $anaCargos, 'E01-000001', $id)->assertJsonPath('data.results.0.status', 'accepted');
        $pago = Pago::findOrFail($id);
        $this->assertSame($this->cobrador->id, $pago->cobrador_id);
        $this->assertSame(40000, $pago->total_cents);

        // Folio repetido, de otro equipo, o vivienda no asignada: rechazados.
        $push($this->ana['familia'], [], 'E01-000001')->assertJsonPath('data.results.0.status', 'rejected');
        $push($this->beto['familia'], $this->cargos($this->beto['familia']), 'E01-000002')->assertJsonPath('data.results.0.code', 'forbidden');
        $push($this->ana['familia'], $anaCargos, 'E09-000001')->assertJsonPath('data.results.0.code', 'invalid_folio');

        // Otro equipo cobró lo mismo sin conexión: se rechaza para no cobrar dos veces.
        $push($this->ana['familia'], [$anaCargos[0]], 'E01-000003')->assertJsonPath('data.results.0.code', 'already_paid');

        // El cobrador descarga sus pagos; no los de otras familias.
        $pull = collect($this->getJson("/api/v1/sync/pull?device_id={$this->deviceId}")->json('data.changes'));
        $this->assertSame([$id], $pull->where('entity', 'pagos')->pluck('entity_id')->unique()->values()->all());
        $this->getJson('/api/v1/cobranza/buscar')->assertJsonPath('meta.total', 1);
        $this->getJson("/api/v1/cobranza/familias/{$this->beto['familia']}")->assertForbidden();

        // Solo el administrador anula; los cargos vuelven a quedar por pagar.
        $this->postJson("/api/v1/movements/pagos/{$id}/void", ['reason' => 'Billete falso'])->assertForbidden();
        Sanctum::actingAs($this->admin);
        $this->postJson("/api/v1/movements/pagos/{$id}/void", ['reason' => 'Billete falso'])->assertOk();
        $this->assertSame(['por_pagar', 'por_pagar', 'por_pagar'], array_column($this->getJson("/api/v1/cobranza/familias/{$this->ana['familia']}")->json('data'), 'status'));
        $this->assertSame('void', SyncChange::where('entity', 'pagos')->latest('id')->value('op'));
    }
}
