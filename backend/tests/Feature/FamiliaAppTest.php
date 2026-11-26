<?php

namespace Tests\Feature;

use App\Mail\FamilyPinMail;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\Mail;
use Illuminate\Testing\TestResponse;
use Tests\TestCase;

/**
 * App móvil: la familia entra con su correo y el PIN que le llegó ahí al registrarla;
 * tras 5 PIN incorrectos seguidos con el mismo correo, la entrada se bloquea 15 minutos.
 */
class FamiliaAppTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();

        $this->community = Community::factory()->create(['name' => 'San Isidro']);
        $admin = User::factory()->forCommunity($this->community)->create()->assignRole(Roles::ADMIN);
        $this->useCommunity($this->community);
        $this->actingAs($admin, 'api');
    }

    /** Registra una familia desde el escritorio y devuelve [id, pin que le llegó]. */
    private function registerFamily(string $address = 'Calle Hidalgo 10', string $email = 'jose@correo.mx'): array
    {
        $id = $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => $address],
            'titular' => ['given_names' => 'José', 'paternal_surname' => 'López'],
            'familia' => ['email' => $email],
        ])->assertCreated()->json('data.familia.id');

        return [$id, $this->lastPinSentTo($email)];
    }

    private function lastPinSentTo(string $email): string
    {
        $pin = null;
        Mail::assertSent(FamilyPinMail::class, function (FamilyPinMail $mail) use ($email, &$pin) {
            if ($mail->hasTo($email)) {
                $pin = $mail->pin;
            }

            return true;
        });

        return $pin ?? $this->fail("No llegó ningún PIN a {$email}.");
    }

    private function enter(string $pin, string $email = 'jose@correo.mx'): TestResponse
    {
        return $this->postJson('/api/v1/app/entrar', ['email' => $email, 'pin' => $pin]);
    }

    private function wrongPin(string $pin): string
    {
        return str_pad((string) (((int) $pin + 1) % 1000000), 6, '0', STR_PAD_LEFT);
    }

    public function test_family_enters_with_its_email_and_pin(): void
    {
        [$id, $pin] = $this->registerFamily();
        // El teléfono no trae comunidad: la deduce el servidor a partir del correo y el PIN.
        $this->useCommunity(null);

        $response = $this->enter($pin)
            ->assertOk()
            ->assertJsonPath('data.token_type', 'Bearer')
            ->assertJsonPath('data.tipo', 'familia')
            ->assertJsonPath('data.familia.id', $id)
            ->assertJsonPath('data.familia.titular', 'José López')
            ->assertJsonPath('data.familia.address', 'Calle Hidalgo 10')
            ->assertJsonPath('data.familia.community.name', 'San Isidro')
            ->assertJsonMissingPath('data.familia.pin_lookup');

        $token = $response->json('data.token');
        $this->assertSame(64, strlen($token));
        // En la base solo queda la huella del token, nunca el token.
        $this->assertSame(0, FamiliaSession::where('token_hash', $token)->count());
        $this->assertSame(1, FamiliaSession::where('token_hash', hash('sha256', $token))->count());
        $this->useCommunity($this->community);
        $this->assertSame(1, AuditLog::where('action', 'familia.app_login')->count());

        $this->withToken($token)->getJson('/api/v1/app/yo')
            ->assertOk()
            ->assertJsonPath('data.tipo', 'familia')
            ->assertJsonPath('data.familia.id', $id)
            ->assertJsonPath('data.familia.address', 'Calle Hidalgo 10');
    }

    public function test_wrong_or_malformed_pin_is_rejected(): void
    {
        [, $pin] = $this->registerFamily();

        $this->enter($this->wrongPin($pin))
            ->assertStatus(401)
            ->assertJsonPath('error.code', 'invalid_pin')
            ->assertJsonPath('error.details.remaining_attempts', 4);
        $this->enter('123')->assertStatus(401);
        $this->postJson('/api/v1/app/entrar', ['email' => 'jose@correo.mx'])->assertStatus(422);
        $this->postJson('/api/v1/app/entrar', ['pin' => $pin])->assertStatus(422);

        $this->assertSame(0, FamiliaSession::count());
    }

    public function test_right_pin_with_another_email_is_rejected(): void
    {
        [, $pin] = $this->registerFamily();
        $this->registerFamily('Calle Morelos 5', 'ana@correo.mx');

        $this->enter($pin, 'ana@correo.mx')->assertStatus(401)->assertJsonPath('error.code', 'invalid_pin');
        $this->enter($pin, 'nadie@correo.mx')->assertStatus(401);
        // El correo no distingue mayúsculas ni espacios.
        $this->enter($pin, '  JOSE@Correo.MX ')->assertOk();
    }

    public function test_five_wrong_pins_lock_that_email_for_fifteen_minutes(): void
    {
        [, $pin] = $this->registerFamily();
        [, $anaPin] = $this->registerFamily('Calle Morelos 5', 'ana@correo.mx');

        foreach ([4, 3, 2, 1] as $left) {
            $this->enter($this->wrongPin($pin))->assertStatus(401)->assertJsonPath('error.details.remaining_attempts', $left);
        }
        $this->enter($this->wrongPin($pin))
            ->assertStatus(423)
            ->assertJsonPath('error.code', 'app_login_locked')
            ->assertJsonPath('error.details.retry_after_seconds', 900);

        // Bloqueado: ni con el PIN bueno entra.
        $this->enter($pin)->assertStatus(423)->assertJsonPath('error.code', 'app_login_locked');
        // Otra familia, con su propio correo, entra sin problema.
        $this->enter($anaPin, 'ana@correo.mx')->assertOk();
        // El comité lo ve en la bitácora.
        $this->assertSame(1, AuditLog::where('action', 'familia.app_locked')->count());

        $this->travel(16)->minutes();
        $this->enter($pin)->assertOk();
    }

    public function test_right_pin_resets_the_count(): void
    {
        [, $pin] = $this->registerFamily();

        for ($i = 0; $i < 4; $i++) {
            $this->enter($this->wrongPin($pin))->assertStatus(401);
        }
        $this->enter($pin)->assertOk();

        // Empieza de nuevo: el siguiente error deja 4 intentos.
        $this->enter($this->wrongPin($pin))->assertStatus(401)->assertJsonPath('error.details.remaining_attempts', 4);
    }

    public function test_unknown_email_is_locked_the_same_way(): void
    {
        // Mismas respuestas que con un correo registrado: no revela qué correos existen.
        for ($i = 0; $i < 4; $i++) {
            $this->enter('123456', 'nadie@correo.mx')->assertStatus(401);
        }
        $this->enter('123456', 'nadie@correo.mx')->assertStatus(423)->assertJsonPath('error.code', 'app_login_locked');
    }

    public function test_too_many_requests_from_one_ip_are_slowed_down(): void
    {
        [, $pin] = $this->registerFamily();

        // Treinta correos distintos en un minuto desde la misma IP: el freno general por IP actúa.
        // (Es alto a propósito: varias familias pueden entrar desde el mismo Wi-Fi.)
        for ($i = 0; $i < 30; $i++) {
            $this->enter($this->wrongPin($pin), "otro{$i}@correo.mx")->assertStatus(401);
        }
        $this->enter($pin)
            ->assertStatus(429)
            ->assertJsonPath('error.code', 'too_many_requests');
    }

    public function test_routes_need_a_valid_family_token(): void
    {
        $this->getJson('/api/v1/app/yo')->assertStatus(401);
        $this->withToken('no-es-un-token')->getJson('/api/v1/app/yo')->assertStatus(401);
    }

    public function test_logout_closes_the_session(): void
    {
        [, $pin] = $this->registerFamily();
        $token = $this->enter($pin)->json('data.token');

        $this->withToken($token)->postJson('/api/v1/app/salir')->assertOk();
        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
    }

    public function test_deactivated_family_loses_access(): void
    {
        [$id, $pin] = $this->registerFamily();
        $token = $this->enter($pin)->json('data.token');

        Familia::whereKey($id)->update(['is_active' => false]);

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
        $this->enter($pin)->assertStatus(401);
    }

    public function test_new_pin_closes_sessions_opened_with_the_old_one(): void
    {
        [$id, $old] = $this->registerFamily();
        $token = $this->enter($old)->json('data.token');

        $this->postJson("/api/v1/padron/familias/{$id}/pin")->assertOk();
        $new = $this->lastPinSentTo('jose@correo.mx');

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
        $this->enter($new)->assertOk()->assertJsonPath('data.familia.id', $id);
    }

    public function test_expired_session_stops_working(): void
    {
        [, $pin] = $this->registerFamily();
        $token = $this->enter($pin)->json('data.token');

        $this->travel(31)->days();

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
    }

    public function test_inactive_community_cannot_enter(): void
    {
        [, $pin] = $this->registerFamily();
        $this->community->forceFill(['is_active' => false])->save();

        $this->enter($pin)
            ->assertStatus(403)
            ->assertJsonPath('error.code', 'community_inactive');
    }
}
