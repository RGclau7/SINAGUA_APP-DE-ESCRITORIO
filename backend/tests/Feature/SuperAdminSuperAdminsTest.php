<?php

namespace Tests\Feature;

use App\Mail\ActivationPinMail;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Http\UploadedFile;
use Illuminate\Support\Facades\Mail;
use Illuminate\Support\Facades\Storage;
use Tests\TestCase;

/** Un superadministrador da de alta a otro superadministrador (con su PIN de seguridad). */
class SuperAdminSuperAdminsTest extends TestCase
{
    use RefreshDatabase;

    private User $super;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();
        Storage::fake('s3');
        $this->super = User::factory()->superAdmin()->create(['name' => 'Claudia', 'password' => 'clave-del-super']);
        $this->actingAs($this->super, 'api');
    }

    private function withPin(string $pin = '482913'): void
    {
        $this->putJson('/api/v1/admin/security-pin', ['password' => 'clave-del-super', 'pin' => $pin, 'pin_confirmation' => $pin])->assertOk();
    }

    private function sentPin(string $email): string
    {
        $pin = null;
        Mail::assertSent(ActivationPinMail::class, function (ActivationPinMail $m) use ($email, &$pin) {
            if ($m->hasTo($email)) {
                $pin = $m->pin;

                return true;
            }

            return false;
        });

        return $pin;
    }

    public function test_superadmin_invites_another_superadmin_who_activates_and_logs_in(): void
    {
        $this->withPin();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => '  Jordan   Cázares ', 'email' => 'Jordan@Sinagua.mx', 'pin' => '482913', 'permisos' => ['comunidades.alta', 'superadmins']])
            ->assertCreated()->assertJsonPath('data.status', 'pending')->assertJsonPath('data.name', 'Jordan Cázares');

        $nuevo = User::where('email', 'jordan@sinagua.mx')->firstOrFail();
        $this->assertTrue($nuevo->isSuperAdmin());
        $this->assertNull($nuevo->community_id);
        $this->assertNull($nuevo->activated_at);
        Mail::assertSent(ActivationPinMail::class, fn ($m) => $m->roleLabel === 'superadministrador' && $m->communityName === 'SINAGUA');
        $this->assertSame(1, app(\App\Tenancy\CurrentCommunity::class)->runAsSystem(fn () => AuditLog::where('action', 'user.invited')->whereNull('community_id')->where('user_id', $this->super->id)->count()));

        $this->getJson('/api/v1/admin/superadmins')->assertOk()
            ->assertJsonPath('data.0.name', 'Claudia')->assertJsonPath('data.0.is_me', true)->assertJsonPath('data.0.status', 'active')
            ->assertJsonPath('data.1.email', 'jordan@sinagua.mx')->assertJsonPath('data.1.status', 'pending');

        // Activa con el PIN del correo, su contraseña y su foto, y entra como superadministrador.
        $pin = $this->sentPin('jordan@sinagua.mx');
        $this->post('/api/v1/activation', [
            'email' => 'jordan@sinagua.mx', 'pin' => $pin, 'password' => 'otra-clave-segura', 'password_confirmation' => 'otra-clave-segura',
            'photo' => UploadedFile::fake()->createWithContent('yo.png', base64_decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==')),
        ], ['Accept' => 'application/json'])->assertOk();

        $this->postJson('/api/v1/auth/login', ['email' => 'jordan@sinagua.mx', 'password' => 'otra-clave-segura'])
            ->assertOk()->assertJsonPath('data.user.panel', Roles::SUPERADMIN);
        $this->assertNotNull($nuevo->fresh()->activated_at);

        // Y ya puede dar de alta a otros (después de crear su propio PIN).
        $this->actingAs($nuevo->fresh(), 'api');
        $this->getJson('/api/v1/admin/superadmins')->assertOk()->assertJsonCount(2, 'data');
    }

    public function test_requires_the_security_pin(): void
    {
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Jordan', 'email' => 'j@sinagua.mx', 'pin' => '111111', 'permisos' => ['comunidades.alta', 'superadmins']])
            ->assertStatus(409)->assertJsonPath('error.code', 'pin_not_set');

        $this->withPin();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Jordan', 'email' => 'j@sinagua.mx', 'pin' => '111111', 'permisos' => ['comunidades.alta', 'superadmins']])
            ->assertUnprocessable()->assertJsonPath('error.code', 'pin_invalid');
        $this->assertNull(User::where('email', 'j@sinagua.mx')->first());
        Mail::assertNothingSent();
    }

    public function test_an_email_already_in_use_is_rejected_and_a_pending_one_gets_a_new_pin(): void
    {
        $this->withPin();
        $c = Community::factory()->create();
        User::factory()->forCommunity($c)->create(['email' => 'cobrador@salto.mx'])->assignRole(Roles::COBRADOR);

        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Alguien', 'email' => 'cobrador@salto.mx', 'pin' => '482913', 'permisos' => ['comunidades.alta', 'superadmins']])
            ->assertUnprocessable()->assertJsonPath('error.details.email.0', 'Ese correo ya está registrado.');
        $this->assertFalse(User::where('email', 'cobrador@salto.mx')->first()->isSuperAdmin());

        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Jordan', 'email' => 'j@sinagua.mx', 'pin' => '482913', 'permisos' => ['comunidades.alta', 'superadmins']])->assertCreated();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Jordan', 'email' => 'j@sinagua.mx', 'pin' => '482913', 'permisos' => ['comunidades.alta', 'superadmins']])->assertCreated();
        Mail::assertSent(ActivationPinMail::class, 2);
        $this->assertSame(1, User::where('email', 'j@sinagua.mx')->count());
    }

    public function test_only_superadmins_can_list_or_invite(): void
    {
        $c = Community::factory()->create();
        $admin = User::factory()->forCommunity($c)->create()->assignRole(Roles::ADMIN);
        $this->actingAs($admin, 'api');
        $this->useCommunity($c);

        $this->getJson('/api/v1/admin/superadmins')->assertForbidden();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Yo', 'email' => 'yo@x.mx', 'pin' => '000000', 'permisos' => ['comunidades.alta', 'superadmins']])->assertForbidden();
    }

    public function test_superadmin_edits_own_data_and_another_superadmin(): void
    {
        $this->withPin();
        $otro = User::factory()->superAdmin()->create(['name' => 'Jordan', 'email' => 'jordan@sinagua.mx']);

        // Sus propios datos.
        $this->patchJson("/api/v1/admin/superadmins/{$this->super->id}", ['name' => 'Claudia Abigail', 'email' => 'claudia@sinagua.mx', 'phone' => '(415) 111-2233', 'pin' => '482913'])
            ->assertOk()->assertJsonPath('data.is_me', true)->assertJsonPath('data.phone', '4151112233');
        $this->assertSame('Claudia Abigail', $this->super->fresh()->name);
        $this->assertSame('claudia@sinagua.mx', $this->super->fresh()->email);

        // Los de otro superadministrador.
        $this->patchJson("/api/v1/admin/superadmins/{$otro->id}", ['name' => 'Jordan Cázares Elías', 'email' => 'jordan@sinagua.mx', 'pin' => '482913'])
            ->assertOk()->assertJsonPath('data.name', 'Jordan Cázares Elías')->assertJsonPath('data.is_me', false);

        $logs = app(\App\Tenancy\CurrentCommunity::class)->runAsSystem(fn () => AuditLog::where('action', 'user.updated')->whereNull('community_id')->get());
        $this->assertCount(2, $logs);
        $this->assertSame(['name' => 'Jordan'], $logs->firstWhere('entity_id', $otro->id)->data['before']);
    }

    public function test_edit_needs_the_pin_a_free_email_and_a_superadmin_target(): void
    {
        $this->withPin();
        $otro = User::factory()->superAdmin()->create(['email' => 'jordan@sinagua.mx']);
        $c = Community::factory()->create();
        $admin = User::factory()->forCommunity($c)->create(['email' => 'admin@salto.mx'])->assignRole(Roles::ADMIN);

        $this->patchJson("/api/v1/admin/superadmins/{$otro->id}", ['name' => 'Jordan', 'email' => 'jordan@sinagua.mx', 'pin' => '000000'])
            ->assertUnprocessable()->assertJsonPath('error.code', 'pin_invalid');
        $this->patchJson("/api/v1/admin/superadmins/{$otro->id}", ['name' => 'Jordan', 'email' => 'admin@salto.mx', 'pin' => '482913'])
            ->assertUnprocessable()->assertJsonPath('error.details.email.0', 'Ese correo ya está registrado.');
        $this->patchJson("/api/v1/admin/superadmins/{$admin->id}", ['name' => 'Otro', 'email' => 'admin@salto.mx', 'pin' => '482913'])
            ->assertNotFound();
        $this->assertSame('jordan@sinagua.mx', $otro->fresh()->email);
    }

    public function test_changing_the_email_of_a_pending_account_sends_a_new_pin_there(): void
    {
        $this->withPin();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Jordan', 'email' => 'mal@sinagua.mx', 'pin' => '482913', 'permisos' => ['comunidades.alta', 'superadmins']])->assertCreated();
        $id = User::where('email', 'mal@sinagua.mx')->value('id');

        $this->patchJson("/api/v1/admin/superadmins/{$id}", ['name' => 'Jordan', 'email' => 'bien@sinagua.mx', 'pin' => '482913'])
            ->assertOk()->assertJsonPath('data.status', 'pending');
        $this->sentPin('bien@sinagua.mx');
    }

    public function test_permissions_are_chosen_on_invite_and_enforced(): void
    {
        $this->withPin();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Solo Mira', 'email' => 'mira@sinagua.mx', 'pin' => '482913', 'permisos' => ['estadisticas']])
            ->assertCreated()->assertJsonPath('data.permisos', ['estadisticas']);
        $mira = User::where('email', 'mira@sinagua.mx')->firstOrFail();
        $mira->forceFill(['activated_at' => now(), 'password' => 'clave-de-mira'])->save();

        // El existente (sin lista) tiene todos.
        $this->getJson('/api/v1/admin/superadmins')->assertOk()
            ->assertJsonPath('data.0.permisos', \App\Models\SuperPermisos::todos())
            ->assertJsonPath('data.1.permisos', ['estadisticas']);

        $this->actingAs($mira, 'api');
        $c = Community::factory()->create();
        $this->getJson('/api/v1/admin/communities')->assertOk();
        $this->getJson('/api/v1/admin/estadisticas?meses=3')->assertOk();
        $this->postJson('/api/v1/admin/communities', [])->assertForbidden()
            ->assertJsonPath('error.message', 'Su cuenta no tiene permiso para esto: dar de alta comunidades. Pídaselo a otro superadministrador.');
        $this->postJson("/api/v1/admin/communities/{$c->id}/deactivate", ['pin' => '000000'])->assertForbidden();
        $this->postJson("/api/v1/admin/communities/{$c->id}/admin", ['pin' => '000000'])->assertForbidden();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Otro', 'email' => 'o@x.mx', 'pin' => '000000', 'permisos' => ['estadisticas']])->assertForbidden();

        // Sus propios datos sí; los de otro no; y no puede darse permisos.
        $this->putJson('/api/v1/admin/security-pin', ['password' => 'clave-de-mira', 'pin' => '135790', 'pin_confirmation' => '135790'])->assertOk();
        $this->patchJson("/api/v1/admin/superadmins/{$mira->id}", ['name' => 'Mira Pérez', 'email' => 'mira@sinagua.mx', 'pin' => '135790'])->assertOk();
        $this->patchJson("/api/v1/admin/superadmins/{$mira->id}", ['name' => 'Mira Pérez', 'email' => 'mira@sinagua.mx', 'pin' => '135790', 'permisos' => ['estadisticas', 'superadmins']])
            ->assertUnprocessable()->assertJsonPath('error.details.permisos.0', 'No puede cambiar sus propios permisos.');
        $this->patchJson("/api/v1/admin/superadmins/{$this->super->id}", ['name' => 'X', 'email' => 'x@sinagua.mx', 'pin' => '135790'])->assertForbidden();
    }

    public function test_editing_permissions_of_another_and_only_granting_own_ones(): void
    {
        $this->withPin();
        $otro = User::factory()->superAdmin()->create(['email' => 'otro@sinagua.mx', 'super_permisos' => ['estadisticas']]);

        $this->patchJson("/api/v1/admin/superadmins/{$otro->id}", ['name' => $otro->name, 'email' => 'otro@sinagua.mx', 'pin' => '482913', 'permisos' => ['comunidades.activar', 'superadmins']])
            ->assertOk()->assertJsonPath('data.permisos', ['comunidades.activar', 'superadmins']);
        $log = app(\App\Tenancy\CurrentCommunity::class)->runAsSystem(fn () => AuditLog::where('action', 'user.updated')->where('entity_id', $otro->id)->firstOrFail());
        $this->assertSame(['estadisticas'], $log->data['before']['super_permisos']);

        // Quien solo tiene algunos permisos no puede dar los que no tiene.
        $limitado = User::factory()->superAdmin()->create(['password' => 'clave-limitada', 'super_permisos' => ['superadmins']]);
        $this->actingAs($limitado, 'api');
        $this->putJson('/api/v1/admin/security-pin', ['password' => 'clave-limitada', 'pin' => '246802', 'pin_confirmation' => '246802'])->assertOk();
        $this->postJson('/api/v1/admin/superadmins', ['phone' => '4151234567', 'name' => 'Nuevo', 'email' => 'n@sinagua.mx', 'pin' => '246802', 'permisos' => ['comunidades.alta']])
            ->assertUnprocessable()->assertJsonPath('error.details.permisos.0', 'Solo puede dar permisos que usted tiene.');
        // Y al editar a otro le respeta los permisos que ya tenía aunque él no los tenga.
        $this->patchJson("/api/v1/admin/superadmins/{$otro->id}", ['name' => $otro->name, 'email' => 'otro@sinagua.mx', 'pin' => '246802', 'permisos' => ['comunidades.activar']])
            ->assertOk()->assertJsonPath('data.permisos', ['comunidades.activar']);
    }

    public function test_phone_and_at_least_one_permission_are_required_to_invite(): void
    {
        $this->withPin();
        $details = $this->postJson('/api/v1/admin/superadmins', ['name' => 'Jordan', 'email' => 'j@sinagua.mx', 'pin' => '482913', 'permisos' => []])
            ->assertUnprocessable()->json('error.details');
        $this->assertSame('Escriba el teléfono (10 dígitos).', $details['phone'][0]);
        $this->assertSame('Elija qué permisos le da: todos o solo algunos.', $details['permisos'][0]);

        $this->postJson('/api/v1/admin/superadmins', ['name' => 'Jordan', 'email' => 'j@sinagua.mx', 'phone' => '(415) 555-0101', 'pin' => '482913', 'permisos' => \App\Models\SuperPermisos::todos()])
            ->assertCreated()->assertJsonPath('data.phone', '4155550101');
    }
}
