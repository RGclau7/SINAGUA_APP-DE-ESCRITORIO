<?php

namespace Tests\Feature;

use App\Mail\FamilyPinMail;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Device;
use App\Models\Familia;
use App\Models\Roles;
use App\Models\SyncChange;
use App\Models\User;
use App\Padron\FamilyPins;
use Database\Seeders\DemoSeeder;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\Mail;
use Illuminate\Support\Str;
use Tests\TestCase;

/**
 * Al registrar una familia se pide su correo y le llega un PIN único (de 6 números) que será
 * su entrada en la app móvil, junto con el correo.
 */
class FamilyPinTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    private User $admin;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();

        $this->community = Community::factory()->create(['name' => 'San Isidro']);
        $this->admin = User::factory()->forCommunity($this->community)->create()->assignRole(Roles::ADMIN);
        $this->useCommunity($this->community);
        $this->actingAs($this->admin, 'api');
    }

    private function register(string $address, string $given, ?string $email, array $extra = [])
    {
        return $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => $address, ...($extra['vivienda'] ?? [])],
            'titular' => ['given_names' => $given, 'paternal_surname' => 'López'],
            'familia' => ['email' => $email],
            ...array_diff_key($extra, ['vivienda' => true]),
        ]);
    }

    /** El PIN que llegó por correo a esa dirección (el último). */
    private function pinSentTo(string $email): string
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

    public function test_registration_asks_for_the_family_email(): void
    {
        $this->register('Calle Hidalgo 10', 'José', null)
            ->assertStatus(422)
            ->assertJsonPath('error.code', 'validation_error');
        $this->register('Calle Hidalgo 10', 'José', 'no-es-correo')
            ->assertStatus(422)
            ->assertJsonPath('error.code', 'validation_error');

        $this->assertSame(0, Familia::count());
        Mail::assertNothingSent();
    }

    public function test_family_receives_a_six_digit_pin_by_email(): void
    {
        $res = $this->register('Calle Hidalgo 10', 'José', '  Jose.Lopez@Correo.MX ')->assertCreated()
            ->assertJsonPath('data.familia.email', 'jose.lopez@correo.mx');

        $pin = $this->pinSentTo('jose.lopez@correo.mx');
        $this->assertMatchesRegularExpression('/^\d{6}$/', $pin);
        Mail::assertSent(FamilyPinMail::class, fn (FamilyPinMail $m) => $m->familyName === 'López' && $m->communityName === 'San Isidro');

        // Solo se guarda la huella, nunca el PIN, y la huella no sale en la API.
        $familia = Familia::findOrFail($res->json('data.familia.id'));
        $this->assertSame(FamilyPins::lookup($pin), $familia->pin_lookup);
        $this->assertNotNull($familia->pin_sent_at);
        $this->assertArrayNotHasKey('pin_lookup', $res->json('data.familia'));
        $this->assertStringNotContainsString($pin, json_encode(AuditLog::all()->toArray()));
        $this->assertStringNotContainsString($pin, json_encode(SyncChange::all()->toArray()));

        // Los equipos se enteran de que el PIN ya salió.
        $last = SyncChange::where('entity', 'familias')->where('entity_id', $familia->id)->latest('id')->first();
        $this->assertNotNull($last->payload['pin_sent_at']);
    }

    public function test_each_family_gets_a_different_pin_even_in_the_same_house(): void
    {
        $this->register('Calle Dos 2', 'Ana', 'ana@correo.mx', [
            'vivienda' => ['paquete_id' => 'p2'],
            'otros_titulares' => [['given_names' => 'Beto', 'paternal_surname' => 'Ruiz', 'email' => 'beto@correo.mx']],
        ])->assertCreated();

        $this->assertNotSame($this->pinSentTo('ana@correo.mx'), $this->pinSentTo('beto@correo.mx'));
        $this->assertSame(2, Familia::whereNotNull('pin_lookup')->distinct()->count('pin_lookup'));
    }

    public function test_other_titulares_also_need_an_email(): void
    {
        $this->register('Calle Dos 2', 'Ana', 'ana@correo.mx', [
            'vivienda' => ['paquete_id' => 'p2'],
            'otros_titulares' => [['given_names' => 'Beto', 'paternal_surname' => 'Ruiz']],
        ])->assertStatus(422)
            ->assertJsonPath('error.details', fn ($d) => isset($d['otros_titulares.0.email']));
        $this->assertSame(0, Familia::count());
    }

    public function test_pin_and_email_identify_the_family_for_the_mobile_app(): void
    {
        $id = $this->register('Calle Hidalgo 10', 'José', 'jose@correo.mx')->assertCreated()->json('data.familia.id');
        $pin = $this->pinSentTo('jose@correo.mx');
        $pins = app(FamilyPins::class);

        $this->assertSame($id, $pins->authenticate('JOSE@correo.mx', $pin)?->id);
        $this->assertNull($pins->authenticate('otro@correo.mx', $pin));
        $wrong = str_pad((string) (((int) $pin + 1) % 1000000), 6, '0', STR_PAD_LEFT);
        $this->assertNull($pins->authenticate('jose@correo.mx', $wrong));

        // Una familia dada de baja ya no entra.
        Familia::whereKey($id)->update(['is_active' => false]);
        $this->assertNull($pins->authenticate('jose@correo.mx', $pin));
    }

    public function test_admin_can_resend_a_new_pin_and_the_old_one_stops_working(): void
    {
        $id = $this->register('Calle Hidalgo 10', 'José', 'jose@correo.mx')->assertCreated()->json('data.familia.id');
        $old = $this->pinSentTo('jose@correo.mx');

        $this->postJson("/api/v1/padron/familias/{$id}/pin")->assertOk()
            ->assertJsonPath('data.email', 'jose@correo.mx');

        Mail::assertSent(FamilyPinMail::class, 2);
        $new = $this->pinSentTo('jose@correo.mx');
        $pins = app(FamilyPins::class);
        $this->assertSame($id, $pins->authenticate('jose@correo.mx', $new)?->id);
        if ($new !== $old) {
            $this->assertNull($pins->authenticate('jose@correo.mx', $old));
        }
        $this->assertSame(1, AuditLog::where('action', 'familia.pin_resent')->count());
    }

    public function test_changing_the_email_sends_a_new_pin_to_the_new_address(): void
    {
        $id = $this->register('Calle Hidalgo 10', 'José', 'jose@correo.mx')->assertCreated()->json('data.familia.id');

        $this->patchJson("/api/v1/padron/familias/{$id}", ['email' => 'nuevo@correo.mx'])->assertOk()
            ->assertJsonPath('data.email', 'nuevo@correo.mx');

        $pin = $this->pinSentTo('nuevo@correo.mx');
        $this->assertSame($id, app(FamilyPins::class)->authenticate('nuevo@correo.mx', $pin)?->id);
        $this->assertNull(app(FamilyPins::class)->authenticate('jose@correo.mx', $pin));

        // Editar otra cosa no manda otro PIN.
        $this->patchJson("/api/v1/padron/familias/{$id}", ['name' => 'Familia López'])->assertOk();
        Mail::assertSent(FamilyPinMail::class, 2);
    }

    public function test_family_without_email_cannot_get_a_pin(): void
    {
        $id = $this->register('Calle Hidalgo 10', 'José', 'jose@correo.mx')->assertCreated()->json('data.familia.id');
        Familia::whereKey($id)->update(['email' => null]);

        $this->postJson("/api/v1/padron/familias/{$id}/pin")->assertStatus(422)
            ->assertJsonPath('error.code', 'validation_error');
    }

    public function test_family_registered_offline_gets_its_pin_when_it_syncs(): void
    {
        $deviceId = (string) Str::uuid();
        Device::create(['id' => $deviceId, 'name' => 'Caja', 'receipt_prefix' => 'E01']);
        $vivienda = (string) Str::uuid();
        $familia = (string) Str::uuid();
        $titular = (string) Str::uuid();
        $push = fn (array $mutations) => $this->postJson('/api/v1/sync/push', [
            'device_id' => $deviceId,
            'mutations' => array_map(fn ($m) => ['mutation_id' => (string) Str::uuid(), ...$m], $mutations),
        ])->assertOk();

        $push([
            ['entity' => 'viviendas', 'entity_id' => $vivienda, 'op' => 'create', 'payload' => ['address' => 'Calle Hidalgo 10', 'is_active' => true]],
            ['entity' => 'familias', 'entity_id' => $familia, 'op' => 'create',
                'payload' => ['vivienda_id' => $vivienda, 'name' => 'López Ruiz', 'email' => 'lopez@correo.mx', 'head_id' => null, 'is_active' => true]],
            ['entity' => 'habitantes', 'entity_id' => $titular, 'op' => 'create',
                'payload' => ['familia_id' => $familia, 'given_names' => 'José', 'paternal_surname' => 'López', 'is_active' => true]],
            // La edición que fija al titular repite el correo: no manda otro PIN.
            ['entity' => 'familias', 'entity_id' => $familia, 'op' => 'update',
                'payload' => ['vivienda_id' => $vivienda, 'name' => 'López Ruiz', 'email' => 'lopez@correo.mx', 'head_id' => $titular, 'is_active' => true]],
        ])->assertJsonPath('data.results.1.status', 'accepted')
            ->assertJsonPath('data.results.3.status', 'accepted');

        Mail::assertSent(FamilyPinMail::class, 1);
        $pin = $this->pinSentTo('lopez@correo.mx');
        $this->assertSame($familia, app(FamilyPins::class)->authenticate('lopez@correo.mx', $pin)?->id);

        // "Reenviar PIN" desde el escritorio viaja como una edición con resend_pin.
        $push([
            ['entity' => 'familias', 'entity_id' => $familia, 'op' => 'update',
                'payload' => ['vivienda_id' => $vivienda, 'name' => 'López Ruiz', 'email' => 'lopez@correo.mx', 'head_id' => $titular, 'is_active' => true, 'resend_pin' => true]],
        ])->assertJsonPath('data.results.0.status', 'accepted');
        Mail::assertSent(FamilyPinMail::class, 2);
    }

    public function test_a_failed_email_keeps_the_family_registered(): void
    {
        Mail::shouldReceive('to')->andThrow(new \RuntimeException('SMTP caído'));

        $id = $this->register('Calle Hidalgo 10', 'José', 'jose@correo.mx')->assertCreated()->json('data.familia.id');

        $familia = Familia::findOrFail($id);
        $this->assertNotNull($familia->pin_lookup);
        $this->assertNull($familia->pin_sent_at);
    }

    public function test_demo_data_families_have_an_email_and_get_their_pin(): void
    {
        $this->seed(DemoSeeder::class);

        Mail::assertSent(FamilyPinMail::class, 5);
        $pin = $this->pinSentTo('juana.perez@sanisidro.test');
        $this->assertSame('Pérez Gómez', app(FamilyPins::class)->authenticate('juana.perez@sanisidro.test', $pin)?->name);
    }
}
