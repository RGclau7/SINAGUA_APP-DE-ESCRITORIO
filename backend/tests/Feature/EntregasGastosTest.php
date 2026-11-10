<?php

namespace Tests\Feature;

use App\Models\Cargo;
use App\Models\Community;
use App\Models\Device;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Str;
use Tests\TestCase;

/**
 * Cortes con gastos: lo que el cobrador pagó con el dinero cobrado (y registró como gasto) se
 * descuenta de lo que tiene que entregar, una sola vez.
 */
class EntregasGastosTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    private User $admin;

    private User $cobrador;

    private string $familia;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        $this->travelTo('2026-10-15 10:00:00');

        $this->community = Community::factory()->create();
        $this->admin = User::factory()->forCommunity($this->community)->create(['name' => 'Ana Admin'])->assignRole(Roles::ADMIN);
        $this->cobrador = User::factory()->forCommunity($this->community)->create(['name' => 'José Cobrador'])->assignRole(Roles::COBRADOR);
        $this->useCommunity($this->community);
        Device::create(['id' => (string) Str::uuid(), 'name' => 'Caja', 'receipt_prefix' => 'E01']);
        $this->actingAs($this->admin, 'api');

        $data = $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => 'Calle 1'],
            'titular' => ['given_names' => 'Juana', 'paternal_surname' => 'López'],
            'familia' => ['name' => 'Familia Juana', 'email' => 'juana@correo.mx'],
        ])->assertCreated()->json('data');
        $this->familia = $data['familia']['id'];
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 9, 'amount_cents' => 15000])->assertCreated();
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 10])->assertCreated();
        $this->postJson('/api/v1/asignaciones', ['cobrador_id' => $this->cobrador->id, 'vivienda_ids' => [$data['vivienda']['id']]])->assertCreated();
    }

    /** José cobra septiembre y octubre ($300) y paga $50 de cloro con ese dinero. */
    private function cobraYGasta(int $gastoCents = 5000): array
    {
        $this->actingAs($this->cobrador, 'api');
        $pagos = [];
        foreach (Cargo::where('familia_id', $this->familia)->orderBy('month')->pluck('id') as $cargo) {
            $pagos[] = $this->postJson('/api/v1/pagos', ['familia_id' => $this->familia, 'cargo_ids' => [$cargo]])->assertCreated()->json('data.id');
        }
        $gasto = $this->postJson('/api/v1/gastos', ['concepto' => 'Cloro', 'amount_cents' => $gastoCents, 'spent_on' => now()->toDateString()])
            ->assertCreated()->json('data.id');
        $this->actingAs($this->admin, 'api');

        return [$pagos, $gasto];
    }

    public function test_the_cobrador_expense_is_discounted_from_his_corte_once(): void
    {
        [$pagos, $gasto] = $this->cobraYGasta();

        $corte = $this->getJson('/api/v1/cortes')->assertOk()->json('data.0');
        $this->assertSame(['recibos' => 2, 'cobrado_cents' => 30000, 'gastos' => 1, 'gastos_cents' => 5000, 'total_cents' => 25000],
            array_intersect_key($corte, array_flip(['recibos', 'cobrado_cents', 'gastos', 'gastos_cents', 'total_cents'])));

        // Entrega $250: cuadra, sin nota.
        $entrega = $this->postJson('/api/v1/entregas', ['cobrador_id' => $this->cobrador->id, 'pago_ids' => $pagos, 'gasto_ids' => [$gasto], 'received_cents' => 25000])
            ->assertCreated()->assertJsonPath('notices', [])
            ->assertJsonPath('data.expected_cents', 25000)->assertJsonPath('data.gastos_cents', 5000)->assertJsonPath('data.gasto_ids', [$gasto])
            ->json('data.id');
        $this->getJson('/api/v1/cortes')->assertJsonPath('data', []);

        // El mismo gasto no se descuenta dos veces.
        $this->postJson('/api/v1/entregas', ['cobrador_id' => $this->cobrador->id, 'gasto_ids' => [$gasto], 'received_cents' => 0])
            ->assertStatus(409)->assertJsonPath('error.code', 'already_delivered');

        // Si la entrega se anula, recibos y gasto vuelven al corte.
        $this->postJson("/api/v1/movements/entregas/{$entrega}/void", ['reason' => 'Se contó mal'])->assertOk();
        $this->getJson('/api/v1/cortes')->assertJsonPath('data.0.total_cents', 25000);
    }

    public function test_handing_the_full_amount_without_the_expense_needs_a_note(): void
    {
        [$pagos, $gasto] = $this->cobraYGasta();

        $this->postJson('/api/v1/entregas', ['cobrador_id' => $this->cobrador->id, 'pago_ids' => $pagos, 'gasto_ids' => [$gasto], 'received_cents' => 20000])
            ->assertStatus(422)->assertJsonPath('error.code', 'note_required');
        $this->postJson('/api/v1/entregas', ['cobrador_id' => $this->cobrador->id, 'pago_ids' => $pagos, 'gasto_ids' => [$gasto], 'received_cents' => 20000, 'note' => 'Faltó un billete'])
            ->assertCreated()->assertJsonPath('notices.0.message', 'Faltaron $50.00 en la entrega de José Cobrador.');
    }

    public function test_spending_more_than_collected_means_paying_him_back(): void
    {
        [$pagos, $gasto] = $this->cobraYGasta(40000);

        $this->getJson('/api/v1/cortes')->assertJsonPath('data.0.total_cents', -10000);
        $this->postJson('/api/v1/entregas', ['cobrador_id' => $this->cobrador->id, 'pago_ids' => $pagos, 'gasto_ids' => [$gasto], 'received_cents' => 0])
            ->assertCreated()
            ->assertJsonPath('data.expected_cents', -10000)
            ->assertJsonPath('notices', [['code' => 'reponer', 'message' => 'José Cobrador gastó $100.00 más de lo que cobró; hay que reponérselo.']]);
    }

    public function test_admin_expenses_come_from_the_caja_not_a_corte(): void
    {
        $gasto = $this->postJson('/api/v1/gastos', ['concepto' => 'Bomba', 'amount_cents' => 5000, 'spent_on' => now()->toDateString()])->json('data.id');

        $this->getJson('/api/v1/cortes')->assertJsonPath('data', []);
        $this->postJson('/api/v1/entregas', ['cobrador_id' => $this->admin->id, 'gasto_ids' => [$gasto], 'received_cents' => 0])
            ->assertStatus(422);
    }
}
