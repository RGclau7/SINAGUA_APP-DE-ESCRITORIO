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
use Tests\TestCase;

/**
 * App móvil: la familia entra solo con el PIN que le llegó por correo al registrarla.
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

    private function wrongPin(string $pin): string
    {
        return str_pad((string) (((int) $pin + 1) % 1000000), 6, '0', STR_PAD_LEFT);
    }

    public function test_family_enters_with_only_its_pin(): void
    {
        [$id, $pin] = $this->registerFamily();
        // El teléfono no trae comunidad: la deduce el servidor a partir del PIN.
        $this->useCommunity(null);

        $response = $this->postJson('/api/v1/app/entrar', ['pin' => $pin])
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

        $this->postJson('/api/v1/app/entrar', ['pin' => $this->wrongPin($pin)])
            ->assertStatus(401)
            ->assertJsonPath('error.code', 'invalid_pin');
        $this->postJson('/api/v1/app/entrar', ['pin' => '123'])->assertStatus(401);
        $this->postJson('/api/v1/app/entrar', [])->assertStatus(422);

        $this->assertSame(0, FamiliaSession::count());
    }

    public function test_too_many_attempts_are_blocked(): void
    {
        [, $pin] = $this->registerFamily();

        for ($i = 0; $i < 5; $i++) {
            $this->postJson('/api/v1/app/entrar', ['pin' => $this->wrongPin($pin)])->assertStatus(401);
        }
        $this->postJson('/api/v1/app/entrar', ['pin' => $pin])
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
        $token = $this->postJson('/api/v1/app/entrar', ['pin' => $pin])->json('data.token');

        $this->withToken($token)->postJson('/api/v1/app/salir')->assertOk();
        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
    }

    public function test_deactivated_family_loses_access(): void
    {
        [$id, $pin] = $this->registerFamily();
        $token = $this->postJson('/api/v1/app/entrar', ['pin' => $pin])->json('data.token');

        Familia::whereKey($id)->update(['is_active' => false]);

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
        $this->postJson('/api/v1/app/entrar', ['pin' => $pin])->assertStatus(401);
    }

    public function test_new_pin_closes_sessions_opened_with_the_old_one(): void
    {
        [$id, $old] = $this->registerFamily();
        $token = $this->postJson('/api/v1/app/entrar', ['pin' => $old])->json('data.token');

        $this->postJson("/api/v1/padron/familias/{$id}/pin")->assertOk();
        $new = $this->lastPinSentTo('jose@correo.mx');

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
        $this->postJson('/api/v1/app/entrar', ['pin' => $new])->assertOk()->assertJsonPath('data.familia.id', $id);
    }

    public function test_expired_session_stops_working(): void
    {
        [, $pin] = $this->registerFamily();
        $token = $this->postJson('/api/v1/app/entrar', ['pin' => $pin])->json('data.token');

        $this->travel(31)->days();

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertStatus(401);
    }

    public function test_inactive_community_cannot_enter(): void
    {
        [, $pin] = $this->registerFamily();
        $this->community->forceFill(['is_active' => false])->save();

        $this->postJson('/api/v1/app/entrar', ['pin' => $pin])
            ->assertStatus(403)
            ->assertJsonPath('error.code', 'community_inactive');
    }
}
