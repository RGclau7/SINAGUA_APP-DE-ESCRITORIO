<?php

namespace Tests\Feature;

use App\Mail\FamilyPinMail;
use App\Models\AceptacionLegal;
use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\Config;
use Illuminate\Support\Facades\Mail;
use Tests\TestCase;

/** Aviso de privacidad y acuerdo del comité: qué se pide a cada quien y cómo queda la constancia. */
class LegalTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();
        $this->community = Community::factory()->create(['name' => 'San Isidro', 'contact_email' => 'comite@sanisidro.mx']);
    }

    private function user(string $role): User
    {
        $u = User::factory()->forCommunity($this->community)->create()->assignRole($role);
        $this->useCommunity($this->community);

        return $u;
    }

    public function test_admin_must_accept_aviso_and_acuerdo_and_cobrador_only_aviso(): void
    {
        $admin = $this->user(Roles::ADMIN);
        $this->actingAs($admin, 'api')->getJson('/api/v1/auth/me')
            ->assertOk()->assertJsonPath('data.legal_pendiente', ['aviso_privacidad', 'acuerdo_encargo']);

        $cobrador = $this->user(Roles::COBRADOR);
        $this->actingAs($cobrador, 'api')->getJson('/api/v1/auth/me')
            ->assertJsonPath('data.legal_pendiente', ['aviso_privacidad']);
    }

    public function test_accepting_records_version_and_clears_pending(): void
    {
        $admin = $this->user(Roles::ADMIN);
        $this->actingAs($admin, 'api')->postJson('/api/v1/legal/aceptar', ['documentos' => ['aviso_privacidad', 'acuerdo_encargo']])
            ->assertOk()->assertJsonPath('data.legal_pendiente', []);

        $this->assertSame(2, AceptacionLegal::where('user_id', $admin->id)->where('version', 'v1')->where('medio', 'escritorio')->count());
        $this->getJson('/api/v1/auth/me')->assertJsonPath('data.legal_pendiente', []);
    }

    public function test_cobrador_cannot_accept_the_committee_agreement(): void
    {
        $cobrador = $this->user(Roles::COBRADOR);
        $this->actingAs($cobrador, 'api')->postJson('/api/v1/legal/aceptar', ['documentos' => ['acuerdo_encargo']])
            ->assertOk()->assertJsonPath('data.legal_pendiente', ['aviso_privacidad']);
        $this->assertSame(0, AceptacionLegal::count());
    }

    public function test_unknown_documents_are_rejected(): void
    {
        $this->actingAs($this->user(Roles::ADMIN), 'api')->postJson('/api/v1/legal/aceptar', ['documentos' => ['otra_cosa']])
            ->assertStatus(422);
    }

    public function test_it_is_asked_only_once_even_if_the_text_changes(): void
    {
        $admin = $this->user(Roles::ADMIN);
        $this->actingAs($admin, 'api')->postJson('/api/v1/legal/aceptar', ['documentos' => ['aviso_privacidad', 'acuerdo_encargo']]);
        Config::set('legal.versiones.aviso_privacidad', 'v2');
        $this->getJson('/api/v1/auth/me')->assertJsonPath('data.legal_pendiente', []);
        $this->postJson('/api/v1/legal/aceptar', ['documentos' => ['aviso_privacidad']])->assertOk();
        $this->assertSame(1, AceptacionLegal::where('documento', 'aviso_privacidad')->count());
    }

    public function test_superadmin_accepts_nothing(): void
    {
        $super = User::factory()->create()->assignRole(Roles::SUPERADMIN);
        $this->actingAs($super, 'api')->getJson('/api/v1/auth/me')->assertJsonPath('data.legal_pendiente', []);
    }

    public function test_server_blocks_data_until_accepted(): void
    {
        Config::set('legal.exigir', true);
        $admin = $this->user(Roles::ADMIN);
        $this->actingAs($admin, 'api')->getJson('/api/v1/ajustes')
            ->assertForbidden()->assertJsonPath('error.code', 'legal_pendiente')
            ->assertJsonPath('error.details.legal_pendiente', ['aviso_privacidad', 'acuerdo_encargo']);
        $this->getJson('/api/v1/sync/pull?device_id='.\Illuminate\Support\Str::uuid().'&cursor=0&limit=10')->assertForbidden();
        // Lo de la sesión sí funciona: saber quién soy, aceptar y salir.
        $this->getJson('/api/v1/auth/me')->assertOk();
        // Solo el aviso no basta para el administrador: falta el acuerdo.
        $this->postJson('/api/v1/legal/aceptar', ['documentos' => ['aviso_privacidad']])->assertOk();
        $this->getJson('/api/v1/ajustes')->assertForbidden();
        $this->postJson('/api/v1/legal/aceptar', ['documentos' => ['acuerdo_encargo']])->assertOk();
        $this->getJson('/api/v1/ajustes')->assertOk();
    }

    public function test_accepting_requires_session(): void
    {
        $this->postJson('/api/v1/legal/aceptar', ['documentos' => ['aviso_privacidad']])->assertStatus(401);
        $this->postJson('/api/v1/app/legal/aceptar', ['aviso_privacidad' => true])->assertStatus(401);
    }

    public function test_family_accepts_aviso_in_the_app(): void
    {
        $admin = $this->user(Roles::ADMIN);
        $this->actingAs($admin, 'api')->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => 'Calle Hidalgo 10'],
            'titular' => ['given_names' => 'José', 'paternal_surname' => 'López'],
            'familia' => ['email' => 'jose@correo.mx'],
        ])->assertCreated();
        $pin = null;
        Mail::assertSent(FamilyPinMail::class, function (FamilyPinMail $m) use (&$pin) { $pin = $m->pin; return true; });

        $this->useCommunity(null);
        $token = $this->postJson('/api/v1/app/entrar', ['email' => 'jose@correo.mx', 'pin' => $pin])
            ->assertOk()->assertJsonPath('data.legal_pendiente', ['aviso_privacidad'])->json('data.token');
        $h = ['Authorization' => "Bearer {$token}"];

        Config::set('legal.exigir', true);
        $this->getJson('/api/v1/app/cuenta', $h)->assertForbidden()->assertJsonPath('error.code', 'legal_pendiente');
        $this->getJson('/api/v1/app/finanzas', $h)->assertForbidden();
        $this->getJson('/api/v1/app/yo', $h)->assertOk();
        $this->postJson('/api/v1/app/legal/aceptar', [], $h)->assertStatus(422);
        $this->postJson('/api/v1/app/legal/aceptar', ['aviso_privacidad' => true], $h)
            ->assertOk()->assertJsonPath('data.legal_pendiente', []);
        $this->getJson('/api/v1/app/yo', $h)->assertJsonPath('data.legal_pendiente', []);
        $this->getJson('/api/v1/app/cuenta', $h)->assertOk();
        $this->assertSame(1, AceptacionLegal::whereNotNull('familia_id')->where('medio', 'movil')->count());
    }

    public function test_public_pages_show_texts_without_personal_data(): void
    {
        $this->get('/privacidad')->assertOk()->assertSee('Aviso de privacidad integral de SINAGUA')
            ->assertHeader('X-Frame-Options', 'DENY')->assertHeader('Content-Security-Policy');
        $this->get('/acuerdo-comite')->assertOk()->assertSee('encargo de datos');
        $this->get("/privacidad/comunidad/{$this->community->id}")
            ->assertOk()->assertSee('Comité del Agua de San Isidro')->assertSee('comite@sanisidro.mx');
        $this->get('/privacidad/comunidad/00000000-0000-0000-0000-000000000000')->assertNotFound();
        $this->get('/privacidad/comunidad/no-es-uuid')->assertNotFound();
        $this->get('/privacidad')->assertSee('Ubicación del problema reportado')->assertSee('/eliminar-cuenta');
        $this->get('/eliminar-cuenta')->assertOk()->assertSee('Cómo eliminar tu cuenta de SINAGUA')
            ->assertSee('sinagua.pozo@gmail.com')->assertHeader('X-Frame-Options', 'DENY');
    }

    public function test_community_name_is_escaped_in_its_aviso(): void
    {
        $c = Community::factory()->create(['name' => '<script>alert(1)</script>']);
        $this->get("/privacidad/comunidad/{$c->id}")->assertOk()
            ->assertDontSee('<script>alert(1)</script>', false)->assertSee('&lt;script&gt;', false);
    }
}
