<?php

namespace Tests\Feature;

use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\Mail;
use Tests\TestCase;

/** Superadministrador: estadísticas de dinero, familias y reportes por comunidad, y comparar comunidades. */
class SuperAdminEstadisticasTest extends TestCase
{
    use RefreshDatabase;

    private User $super;

    private Community $salto;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();
        $this->travelTo('2026-10-15 10:00:00');
        $this->super = User::factory()->superAdmin()->create();

        // El Salto: septiembre a $150; Ana pagó septiembre, Beto lo debe (venció el 10 de octubre).
        $this->salto = Community::factory()->create(['name' => 'El Salto', 'multa_dia_limite' => 10]);
        $admin = User::factory()->forCommunity($this->salto)
            ->create(['name' => 'Ana Admin', 'is_active' => true, 'activated_at' => now()])->assignRole(Roles::ADMIN);
        $this->useCommunity($this->salto);
        $this->actingAs($admin, 'api');
        $ana = $this->family('Ana', 'Calle 1');
        $this->family('Beto', 'Calle 2');
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 9, 'amount_cents' => 15000])->assertCreated();
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 10])->assertCreated();
        $sep = $this->getJson("/api/v1/cobranza/familias/{$ana}")->json('data.0.id');
        $this->postJson('/api/v1/pagos', ['familia_id' => $ana, 'cargo_ids' => [$sep]])->assertCreated();
        $banos = $this->postJson('/api/v1/ingresos/categorias', ['name' => 'Baños comunitarios'])->assertCreated()->json('data.id');
        $this->postJson('/api/v1/ingresos', ['categoria_id' => $banos, 'amount_cents' => 25000, 'received_on' => '2026-10-04'])->assertCreated();
        $this->postJson('/api/v1/gastos', ['concepto' => 'Cloro', 'amount_cents' => 4000, 'spent_on' => '2026-10-05'])->assertCreated();

        Community::factory()->create(['name' => 'Vacía']);
        $this->useCommunity(null);
        $this->actingAs($this->super, 'api');
    }

    private function family(string $given, string $address): string
    {
        return $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => $address],
            'titular' => ['given_names' => $given, 'paternal_surname' => 'López'],
            'familia' => ['name' => "Familia {$given}", 'email' => strtolower($given).'@correo.mx'],
        ])->assertCreated()->json('data.familia.id');
    }

    public function test_community_statistics_by_month_fund_family_and_collector(): void
    {
        $data = $this->getJson("/api/v1/admin/communities/{$this->salto->id}/estadisticas?meses=3")->assertOk()->json('data');

        $this->assertSame(['meses' => 3, 'desde' => '2026-08-01', 'hasta' => '2026-10-15', 'texto' => 'Agosto 2026 a octubre 2026'], $data['periodo']);
        $this->assertSame([
            'saldo_cents' => 36000, 'cuotas_cents' => 15000, 'extras_cents' => 25000, 'gastado_cents' => 4000,
            'recibos' => 1, 'por_cobrar_cents' => 45000, 'vencido_cents' => 15000,
        ], $data['resumen']);
        $this->assertSame(['total' => 2, 'al_corriente' => 1, 'con_adeudo' => 1, 'porcentaje_al_corriente' => 50], $data['familias']);

        $this->assertSame(['Agosto 2026', 'Septiembre 2026', 'Octubre 2026'], array_column($data['meses'], 'label'));
        $this->assertSame(['year' => 2026, 'month' => 10, 'label' => 'Octubre 2026', 'cuotas_cents' => 15000, 'extras_cents' => 25000, 'gastado_cents' => 4000],
            $data['meses'][2]);

        $fondos = array_column($data['fondos'], 'saldo_cents', 'nombre');
        $this->assertSame(11000, $fondos['Cuotas del agua']);
        $this->assertSame(25000, $fondos['Baños comunitarios']);
        $this->assertSame([['nombre' => 'Cuotas del agua', 'gastado_cents' => 4000, 'gastos' => 1]], $data['gastos_por_fondo']);
        $this->assertSame([['nombre' => 'Ana Admin', 'cobrado_cents' => 15000, 'recibos' => 1]], $data['cobradores']);
        $this->assertSame([['familia' => 'Familia Beto', 'domicilio' => 'Calle 2', 'cargos' => 1, 'adeudo_cents' => 15000]], $data['deudores']);
        $this->assertSame(0, $data['reportes']['total']);
        $this->assertCount(4, $data['reportes']['por_tipo']);
    }

    public function test_compare_communities_side_by_side(): void
    {
        $rows = collect($this->getJson('/api/v1/admin/estadisticas')->assertOk()->json('data'))->keyBy('name');

        $this->assertSame(2, $rows['El Salto']['familias']);
        $this->assertSame(50, $rows['El Salto']['porcentaje_al_corriente']);
        $this->assertSame(15000, $rows['El Salto']['cobrado_mes_cents']);
        $this->assertSame(15000, $rows['El Salto']['cuotas_cents']);
        $this->assertSame(25000, $rows['El Salto']['extras_cents']);
        $this->assertSame(4000, $rows['El Salto']['gastado_cents']);
        $this->assertSame(36000, $rows['El Salto']['saldo_cents']);
        $this->assertSame(15000, $rows['El Salto']['vencido_cents']);
        $this->assertSame(0, $rows['Vacía']['familias']);
        $this->assertSame(0, $rows['Vacía']['saldo_cents']);
    }

    public function test_only_superadmin_sees_statistics(): void
    {
        $admin = User::factory()->forCommunity($this->salto)->create()->assignRole(Roles::ADMIN);
        $this->actingAs($admin, 'api');

        $this->getJson("/api/v1/admin/communities/{$this->salto->id}/estadisticas")->assertForbidden();
        $this->getJson('/api/v1/admin/estadisticas')->assertForbidden();
    }
}
