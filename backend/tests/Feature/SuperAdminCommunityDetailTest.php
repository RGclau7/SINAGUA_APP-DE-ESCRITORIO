<?php

namespace Tests\Feature;

use App\Models\Community;
use App\Models\Reporte;
use App\Models\ReporteMensaje;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\Mail;
use Illuminate\Support\Facades\Storage;
use Tests\TestCase;

/** Superadministrador: al abrir una comunidad ve su detalle (sin los reportes de la app). */
class SuperAdminCommunityDetailTest extends TestCase
{
    use RefreshDatabase;

    private User $super;

    private Community $salto;

    private Community $otra;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();
        Storage::fake('s3');

        $this->super = User::factory()->superAdmin()->create();
        $this->salto = Community::factory()->create(['name' => 'El Salto', 'municipality' => 'Dolores', 'contact_phone' => '4150000000']);
        $this->otra = Community::factory()->create(['name' => 'Otra']);
    }

    private function member(Community $c, string $role, array $attrs = []): User
    {
        return User::factory()->forCommunity($c)->create(['is_active' => true, 'activated_at' => now(), ...$attrs])->assignRole($role);
    }

    /** Registra una familia y le crea un reporte, como si lo hubiera mandado desde la app. */
    private function reporte(Community $c, User $admin, string $address, string $estado, string $tipo = 'fuga', bool $foto = false): Reporte
    {
        $this->useCommunity($c);
        $this->actingAs($admin, 'api');
        $data = $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => $address],
            'titular' => ['given_names' => 'Rosa', 'paternal_surname' => 'López'],
            'familia' => ['name' => "Familia {$address}", 'email' => uniqid().'@correo.mx'],
        ])->assertCreated()->json('data');

        $reporte = new Reporte;
        $reporte->forceFill([
            'familia_id' => $data['familia']['id'],
            'vivienda_id' => $data['vivienda']['id'],
            'tipo' => $tipo,
            'descripcion' => "Falla en {$address}",
            'ubicacion' => 'Frente a la tienda',
            'estado' => $estado,
            'foto_path' => $foto ? 'reportes/foto.jpg' : null,
            'foto_mime' => $foto ? 'image/jpeg' : null,
        ])->save();
        if ($foto) {
            Storage::disk('s3')->put('reportes/foto.jpg', 'jpeg');
        }

        return $reporte;
    }

    private function asSuper(): void
    {
        $this->useCommunity(null);
        $this->actingAs($this->super, 'api');
    }

    public function test_detail_shows_data_people_families_and_report_summary(): void
    {
        $admin = $this->member($this->salto, Roles::ADMIN, ['name' => 'Ana Pérez', 'phone' => '4151112233']);
        $this->member($this->salto, Roles::COBRADOR);
        $this->member($this->salto, Roles::COBRADOR, ['activated_at' => null, 'invited_at' => now()]);
        $this->reporte($this->salto, $admin, 'Calle 1', 'recibido');
        $this->reporte($this->salto, $admin, 'Calle 2', 'en_revision');
        $this->reporte($this->salto, $admin, 'Calle 3', 'resuelto');
        $this->asSuper();

        $data = $this->getJson("/api/v1/admin/communities/{$this->salto->id}")->assertOk()->json('data');

        $this->assertSame('El Salto', $data['name']);
        $this->assertSame('Dolores', $data['municipality']);
        $this->assertSame('4150000000', $data['contact_phone']);
        $this->assertSame('Ana Pérez', $data['admin']['name']);
        $this->assertSame(3, $data['users_count']);
        $this->assertSame(['administradores' => 1, 'cobradores' => 2, 'pendientes' => 1, 'inactivos' => 0], $data['people']);
        $this->assertSame(3, $data['familias_count']);
        $this->assertArrayNotHasKey('reportes', $data);
    }

    public function test_only_superadmin_sees_detail_and_not_app_reports(): void
    {
        $admin = $this->member($this->salto, Roles::ADMIN);
        $this->actingAs($admin, 'api');

        $this->getJson("/api/v1/admin/communities/{$this->salto->id}")->assertForbidden();
        // Los reportes de la app no se ven desde el superadministrador.
        $this->actingAs($this->super, 'api');
        $this->useCommunity(null);
        $this->getJson("/api/v1/admin/communities/{$this->salto->id}/reportes")->assertNotFound();
    }
}
