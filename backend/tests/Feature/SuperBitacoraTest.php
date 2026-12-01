<?php

namespace Tests\Feature;

use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use App\Tenancy\CurrentCommunity;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\Mail;
use Tests\TestCase;

/** Bitácora de superadministradores: lo que ellos hacen, sin lo de dentro de las comunidades. */
class SuperBitacoraTest extends TestCase
{
    use RefreshDatabase;

    public function test_shows_superadmin_actions_but_not_what_happens_inside_communities(): void
    {
        $this->seed(RoleSeeder::class);
        Mail::fake();
        $super = User::factory()->superAdmin()->create(['name' => 'Claudia', 'password' => 'clave-del-super']);
        $c = Community::factory()->create(['name' => 'El Salto']);
        $admin = User::factory()->forCommunity($c)->create(['name' => 'Ana'])->assignRole(Roles::ADMIN);
        $sistema = app(CurrentCommunity::class);

        // Dentro de la comunidad: la administradora cobra (no debe salir).
        $sistema->runAsSystem(fn () => AuditLog::record('movement.voided', ['community_id' => $c->id, 'user_id' => $admin->id, 'data' => ['motivo' => 'secreto de la comunidad']]));
        // Lo que hace la superadministradora: en el sistema y sobre una comunidad (sí deben salir).
        $this->actingAs($super, 'api');
        $this->putJson('/api/v1/admin/security-pin', ['password' => 'clave-del-super', 'pin' => '482913', 'pin_confirmation' => '482913'])->assertOk();
        $this->postJson('/api/v1/admin/superadmins', ['name' => 'Jordan', 'email' => 'jordan@sinagua.mx', 'phone' => '4151234567', 'pin' => '482913', 'permisos' => ['estadisticas']])->assertCreated();
        $sistema->runAsSystem(fn () => AuditLog::record('community.deactivated', ['community_id' => $c->id, 'user_id' => $super->id, 'data' => ['motivo' => 'No pagó el servicio']]));

        $rows = $this->getJson('/api/v1/admin/bitacora')->assertOk()->json('data');
        $acciones = array_column($rows, 'action');
        $this->assertContains('user.invited', $acciones);
        $this->assertContains('security_pin.created', $acciones);
        $this->assertContains('community.deactivated', $acciones);
        $this->assertNotContains('movement.voided', $acciones);

        $baja = collect($rows)->firstWhere('action', 'community.deactivated');
        $this->assertSame('El Salto', $baja['community_name']);
        $this->assertSame('Claudia', $baja['user_name']);
        $this->assertSame('motivo: No pagó el servicio', $baja['detail']);
        $alta = collect($rows)->firstWhere('action', 'user.invited');
        $this->assertSame('Jordan (jordan@sinagua.mx) · como superadministrador', $alta['detail']);
        $this->assertNull($alta['community_name']);

        // Un superadministrador sin ese permiso no la ve; un administrador tampoco.
        $jordan = User::where('email', 'jordan@sinagua.mx')->firstOrFail();
        $this->actingAs($jordan, 'api');
        $this->getJson('/api/v1/admin/bitacora')->assertForbidden();
        $this->actingAs($admin, 'api');
        $this->useCommunity($c);
        $this->getJson('/api/v1/admin/bitacora')->assertForbidden();
    }
}
