<?php

namespace Tests\Feature;

use App\Mail\ActivationPinMail;
use App\Mail\FamilyPinMail;
use App\Mail\NuevoReporteMail;
use App\Mail\StaffPinMail;
use App\Accounts\OneTimeCodes;
use App\Models\AuditLog;
use App\Models\OneTimeCode;
use App\Models\Community;
use App\FamiliaApp\ReportesService;
use App\Models\Reporte;
use App\Models\ReporteMensaje;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Http\Client\Request as HttpRequest;
use Illuminate\Http\UploadedFile;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Http;
use Illuminate\Support\Facades\Log;
use Illuminate\Support\Facades\Mail;
use Illuminate\Support\Facades\Storage;
use Illuminate\Support\Str;
use Tests\TestCase;

/**
 * App móvil: lo que ve la familia (cuenta, recibos, finanzas, reportes) y el perfil del
 * administrador y el cobrador, que entran con su propio PIN y solo ven y contestan reportes.
 */
class AppMovilTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    private User $admin;

    private User $cobrador;

    private User $otroCobrador;

    /** @var array{vivienda: string, familia: string, pin: string} */
    private array $ana;

    /** @var array{vivienda: string, familia: string, pin: string} */
    private array $beto;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Mail::fake();
        Storage::fake('s3');
        $this->travelTo('2026-10-15 10:00:00');

        $this->community = Community::factory()->create(['name' => 'San Isidro', 'multa_dia_limite' => 10]);
        $staff = fn (string $name, string $email, string $role) => User::factory()->forCommunity($this->community)
            ->create(['name' => $name, 'email' => $email, 'is_active' => true, 'activated_at' => now()])->assignRole($role);
        $this->admin = $staff('Ana Admin', 'admin@sanisidro.mx', Roles::ADMIN);
        $this->cobrador = $staff('José Cobrador', 'jose@sanisidro.mx', Roles::COBRADOR);
        $this->otroCobrador = $staff('Rosa Cobradora', 'rosa@sanisidro.mx', Roles::COBRADOR);
        $this->useCommunity($this->community);
        $this->actingAs($this->admin, 'api');

        $this->ana = $this->family('Ana', 'Calle 1');
        $this->beto = $this->family('Beto', 'Calle 2');
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 9, 'amount_cents' => 15000])->assertCreated();
        $this->postJson('/api/v1/periodos/generar', ['year' => 2026, 'month' => 10])->assertCreated();
        $this->postJson('/api/v1/asignaciones', ['cobrador_id' => $this->cobrador->id, 'vivienda_ids' => [$this->ana['vivienda']]])->assertCreated();
        $this->postJson('/api/v1/asignaciones', ['cobrador_id' => $this->otroCobrador->id, 'vivienda_ids' => [$this->beto['vivienda']]])->assertCreated();
    }

    /** @return array{vivienda: string, familia: string, email: string, pin: string} */
    private function family(string $given, string $address): array
    {
        $email = strtolower($given).'@correo.mx';
        $data = $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => $address],
            'titular' => ['given_names' => $given, 'paternal_surname' => 'López'],
            'familia' => ['name' => "Familia {$given}", 'email' => $email],
        ])->assertCreated()->json('data');

        $pin = null;
        Mail::assertSent(FamilyPinMail::class, function (FamilyPinMail $m) use ($email, &$pin) {
            if ($m->hasTo($email)) {
                $pin = $m->pin;
            }

            return true;
        });

        return ['vivienda' => $data['vivienda']['id'], 'familia' => $data['familia']['id'], 'email' => $email, 'pin' => $pin];
    }

    private function enter(string $email, string $pin): string
    {
        // Aquí varias personas entran desde la misma IP de prueba: no es un ataque de fuerza bruta.
        Cache::flush();

        return $this->postJson('/api/v1/app/entrar', ['email' => $email, 'pin' => $pin])->assertOk()->json('data.token');
    }

    /** Pide el PIN de la app para ese correo y devuelve el que llegó. */
    private function staffPin(string $email): string
    {
        $this->postJson('/api/v1/app/pedir-pin', ['email' => $email])->assertOk()->assertJsonPath('data.sent', true);

        $pin = null;
        Mail::assertSent(StaffPinMail::class, function (StaffPinMail $m) use ($email, &$pin) {
            if ($m->hasTo($email)) {
                $pin = $m->pin;
            }

            return true;
        });

        return $pin ?? $this->fail("No llegó PIN a {$email}.");
    }

    private function report(string $token, array $data = []): string
    {
        return $this->withToken($token)->post('/api/v1/app/reportes', [
            'tipo' => 'fuga',
            'descripcion' => 'Se sale el agua frente a la casa',
            'ubicacion' => 'Toma de la entrada',
            ...$data,
        ], ['Accept' => 'application/json'])->assertCreated()->json('data.id');
    }

    public function test_family_sees_its_account_receipts_and_community_money(): void
    {
        $this->postJson('/api/v1/gastos', ['concepto' => 'Cloro', 'amount_cents' => 4000, 'spent_on' => '2026-10-05'])->assertCreated();
        $sep = $this->getJson("/api/v1/cobranza/familias/{$this->ana['familia']}")->json('data.0.id');
        $folio = $this->postJson('/api/v1/pagos', ['familia_id' => $this->ana['familia'], 'cargo_ids' => [$sep]])->assertCreated()->json('data.folio');

        $token = $this->enter($this->ana['email'], $this->ana['pin']);

        // Septiembre ya está pagado; octubre se paga a más tardar el 10 de noviembre.
        $this->withToken($token)->getJson('/api/v1/app/cuenta')->assertOk()
            ->assertJsonPath('data.estado', 'pendiente')
            ->assertJsonPath('data.total_cents', 15000)
            ->assertJsonPath('data.fecha_limite', '2026-11-10')
            ->assertJsonPath('data.conceptos.0.concepto', 'Cuota de octubre 2026')
            ->assertJsonPath('data.recibos.0.folio', $folio)
            ->assertJsonPath('data.recibos.0.conceptos.0.concepto', 'Cuota de septiembre 2026');
        $this->assertStringStartsWith('F-', $this->withToken($token)->getJson('/api/v1/app/cuenta')->json('data.referencia'));

        // Beto no pagó septiembre (venció el 10 de octubre).
        $this->withToken($this->enter($this->beto['email'], $this->beto['pin']))->getJson('/api/v1/app/cuenta')
            ->assertJsonPath('data.estado', 'vencido')
            ->assertJsonPath('data.total_cents', 30000);

        $this->withToken($token)->getJson('/api/v1/app/recibos')->assertOk()->assertJsonCount(1, 'data');
        $this->withToken($token)->getJson('/api/v1/app/finanzas')->assertOk()
            ->assertJsonPath('data.ingresado_cents', 15000)
            ->assertJsonPath('data.gastado_cents', 4000)
            ->assertJsonPath('data.gastos.0.concepto', 'Cloro');
    }

    public function test_report_notifies_admins_and_the_assigned_cobrador(): void
    {
        $token = $this->enter($this->ana['email'], $this->ana['pin']);
        $id = $this->report($token, [
            'latitud' => 19.4326, 'longitud' => -99.1332,
            // PNG de 1x1 sin depender de la extensión GD (el contenedor no la trae).
            'foto' => UploadedFile::fake()->createWithContent('fuga.png', base64_decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==')),
        ]);

        $reporte = Reporte::findOrFail($id);
        $this->assertSame('recibido', $reporte->estado);
        $this->assertSame($this->ana['vivienda'], $reporte->vivienda_id);
        Storage::disk('s3')->assertExists($reporte->foto_path);
        $this->assertSame(1, AuditLog::where('action', 'reporte.created')->count());

        Mail::assertSent(NuevoReporteMail::class, fn (NuevoReporteMail $m) => $m->hasTo('admin@sanisidro.mx') && $m->tipo === 'Fuga de agua');
        Mail::assertSent(NuevoReporteMail::class, fn (NuevoReporteMail $m) => $m->hasTo('jose@sanisidro.mx'));
        // Todos los cobradores de la comunidad reciben el aviso, aunque la casa no sea de su ruta.
        Mail::assertSent(NuevoReporteMail::class, fn (NuevoReporteMail $m) => $m->hasTo('rosa@sanisidro.mx'));

        $this->withToken($token)->getJson('/api/v1/app/reportes')->assertOk()
            ->assertJsonPath('data.0.id', $id)
            ->assertJsonPath('data.0.tiene_foto', true)
            ->assertJsonMissingPath('data.0.foto_path');
        $this->withToken($token)->get("/api/v1/app/reportes/{$id}/foto")->assertOk();
        // Otra familia no ve la foto.
        $this->withToken($this->enter($this->beto['email'], $this->beto['pin']))->getJson("/api/v1/app/reportes/{$id}/foto")->assertNotFound();
    }

    public function test_report_is_validated(): void
    {
        $token = $this->enter($this->ana['email'], $this->ana['pin']);

        $this->withToken($token)->postJson('/api/v1/app/reportes', ['tipo' => 'inventado', 'descripcion' => 'x'])
            ->assertStatus(422)->assertJsonValidationErrors(['tipo', 'descripcion', 'ubicacion'], 'error.details');
        $this->assertSame(0, Reporte::count());

        // Un archivo que no es foto se rechaza con un mensaje claro.
        $this->withToken($token)->post('/api/v1/app/reportes', [
            'tipo' => 'fuga', 'descripcion' => 'Se sale el agua', 'ubicacion' => 'Calle 1',
            'foto' => UploadedFile::fake()->createWithContent('lista.pdf', '%PDF-1.4 no es foto'),
        ], ['Accept' => 'application/json'])->assertStatus(422)->assertJsonPath('error.details.foto.0', fn ($m) => str_contains($m, 'no se puede usar'));
        // Y no queda un reporte a medias.
        $this->assertSame(0, Reporte::count());
    }

    public function test_staff_get_their_pin_by_email_and_only_see_reports(): void
    {
        // Correo que no es del personal: misma respuesta, nada enviado.
        $this->postJson('/api/v1/app/pedir-pin', ['email' => 'nadie@correo.mx'])->assertOk()->assertJsonPath('data.sent', true);
        Mail::assertNotSent(StaffPinMail::class);

        $pin = $this->staffPin('jose@sanisidro.mx');
        $this->useCommunity(null);
        $token = $this->postJson('/api/v1/app/entrar', ['email' => 'jose@sanisidro.mx', 'pin' => $pin])->assertOk()
            ->assertJsonPath('data.tipo', 'personal')
            ->assertJsonPath('data.usuario.rol', 'cobrador')
            ->assertJsonPath('data.usuario.community.name', 'San Isidro')
            ->json('data.token');
        $this->useCommunity($this->community);

        $this->withToken($token)->getJson('/api/v1/app/yo')->assertJsonPath('data.usuario.name', 'José Cobrador');
        // Con el PIN del personal no se ve la cuenta de ninguna familia...
        $this->withToken($token)->getJson('/api/v1/app/cuenta')->assertForbidden();
        $this->withToken($token)->postJson('/api/v1/app/reportes', [])->assertForbidden();
        // ...ni la familia entra a la bandeja del personal.
        $this->withToken($this->enter($this->ana['email'], $this->ana['pin']))->getJson('/api/v1/app/personal/reportes')->assertForbidden();
        // Tampoco sirve para la API del escritorio.
        $this->app['auth']->forgetGuards();
        $this->withToken($token)->getJson('/api/v1/cobranza/buscar?search=calle')->assertUnauthorized();
    }

    public function test_cobrador_sees_assigned_reports_admin_sees_all_and_family_gets_the_answer(): void
    {
        $anaToken = $this->enter($this->ana['email'], $this->ana['pin']);
        $anaReport = $this->report($anaToken);
        $betoReport = $this->report($this->enter($this->beto['email'], $this->beto['pin']), ['tipo' => 'presion']);

        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $admin = $this->enter('admin@sanisidro.mx', $this->staffPin('admin@sanisidro.mx'));

        // Cualquier cobrador de la comunidad ve todos los reportes, aunque la casa no sea de su ruta.
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertOk()
            ->assertJsonCount(2, 'data')
            ->assertJsonPath('meta.sin_atender', 2);
        $this->withToken($admin)->getJson('/api/v1/app/personal/reportes')->assertJsonCount(2, 'data')->assertJsonPath('meta.sin_atender', 2);

        // José se hace cargo del reporte de Beto (no es de su ruta): queda en proceso a su nombre.
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$betoReport}/responder", ['estado' => 'en_revision'])->assertOk()
            ->assertJsonPath('data.respondido_por', 'José Cobrador');
        $this->withToken($admin)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('meta.sin_atender', 1);

        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$anaReport}/responder", [
            'estado' => 'en_revision', 'respuesta' => 'Mañana pasa el fontanero.',
        ])->assertOk()->assertJsonPath('data.estado', 'en_revision')->assertJsonPath('data.respondido_por', 'José Cobrador');
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$anaReport}/responder", ['estado' => 'cerrado'])->assertStatus(422);
        $this->assertSame(2, AuditLog::where('action', 'reporte.answered')->count());

        $this->withToken($anaToken)->getJson('/api/v1/app/reportes')
            ->assertJsonPath('data.0.estado', 'en_revision')
            ->assertJsonPath('data.0.respuesta', 'Mañana pasa el fontanero.');

        $this->withToken($admin)->getJson('/api/v1/app/personal/reportes?estado=pendientes')->assertJsonCount(2, 'data');
        $this->withToken($admin)->postJson("/api/v1/app/personal/reportes/{$anaReport}/responder", ['estado' => 'resuelto'])->assertOk();
        $this->withToken($admin)->getJson('/api/v1/app/personal/reportes?estado=resueltos')->assertJsonCount(1, 'data');
    }

    public function test_new_staff_pin_closes_old_sessions_and_deactivated_staff_lose_access(): void
    {
        $token = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $nuevo = $this->staffPin('jose@sanisidro.mx');
        $this->withToken($token)->getJson('/api/v1/app/yo')->assertUnauthorized();

        $token = $this->enter('jose@sanisidro.mx', $nuevo);
        $this->cobrador->forceFill(['is_active' => false])->save();
        $this->withToken($token)->getJson('/api/v1/app/yo')->assertUnauthorized();
    }

    public function test_live_chat_between_family_and_committee(): void
    {
        config(['sinagua.tiempo_real' => [
            'enabled' => true, 'app_id' => 'sinagua', 'key' => 'llave', 'secret' => 'secreto',
            'server_url' => 'http://tiempo-real:6001', 'public_path' => '/ws',
        ]]);
        Http::fake(['tiempo-real:6001/*' => Http::response(['ok' => true])]);

        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $this->withToken($ana)->getJson('/api/v1/app/yo')->assertJsonPath('data.tiempo_real.activo', true)->assertJsonPath('data.tiempo_real.key', 'llave');
        $id = $this->report($ana);
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $rosa = $this->enter('rosa@sanisidro.mx', $this->staffPin('rosa@sanisidro.mx'));

        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => '¿Ya vieron la fuga?'])
            ->assertCreated()->assertJsonPath('data.autor', 'familia')->assertJsonPath('data.nombre', 'Familia Ana');
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/mensajes", ['texto' => 'Sí, voy en camino'])
            ->assertCreated()->assertJsonPath('data.nombre', 'José Cobrador')->assertJsonPath('data.user_id', $this->cobrador->id);

        // Al contestar el comité por primera vez, el reporte pasa a "en revisión".
        $this->withToken($ana)->getJson("/api/v1/app/reportes/{$id}/mensajes")->assertOk()
            ->assertJsonCount(2, 'data')
            ->assertJsonPath('data.1.texto', 'Sí, voy en camino');
        $this->withToken($ana)->getJson('/api/v1/app/reportes')
            ->assertJsonPath('data.0.estado', 'en_revision')
            ->assertJsonPath('data.0.ultimo_mensaje.texto', 'Sí, voy en camino');

        // Cada mensaje se publicó firmado en el canal privado del reporte.
        Http::assertSent(function (HttpRequest $r) use ($id) {
            $body = json_decode($r->body(), true);

            return str_starts_with($r->url(), 'http://tiempo-real:6001/apps/sinagua/events?')
                && str_contains($r->url(), 'auth_signature=')
                && $body['channels'] === ["private-reporte.{$id}"]
                && $body['name'] === 'mensaje'
                && json_decode($body['data'], true)['texto'] === '¿Ya vieron la fuga?';
        });
        Http::assertSent(fn (HttpRequest $r) => json_decode($r->body(), true)['name'] === 'estado');

        // Solo entra al canal en vivo quien puede ver el reporte.
        $canal = ['socket_id' => '123.456', 'channel_name' => "private-reporte.{$id}"];
        $this->withToken($ana)->postJson('/api/v1/app/tiempo-real/auth', $canal)->assertOk()
            ->assertExactJson(['auth' => 'llave:'.hash_hmac('sha256', "123.456:private-reporte.{$id}", 'secreto')]);
        $this->withToken($jose)->postJson('/api/v1/app/tiempo-real/auth', $canal)->assertOk();
        // Rosa también es cobradora de la comunidad: ahora ve todos los reportes.
        $this->withToken($rosa)->postJson('/api/v1/app/tiempo-real/auth', $canal)->assertOk();
        $this->withToken($this->enter($this->beto['email'], $this->beto['pin']))->postJson('/api/v1/app/tiempo-real/auth', $canal)->assertForbidden();
        $this->withToken($rosa)->getJson("/api/v1/app/personal/reportes/{$id}/mensajes")->assertOk();
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => ''])->assertStatus(422);
    }

    public function test_messages_are_saved_even_if_the_live_server_is_down(): void
    {
        config(['sinagua.tiempo_real.enabled' => true, 'sinagua.tiempo_real.secret' => 'secreto']);
        Http::fake(['*' => Http::response('caído', 500)]);
        $this->withoutExceptionHandling();

        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $id = $this->report($ana);
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => 'Hola'])->assertCreated();
        $this->withToken($ana)->getJson("/api/v1/app/reportes/{$id}/mensajes")->assertJsonCount(1, 'data');
    }

    public function test_long_conversation_shows_the_latest_messages(): void
    {
        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $id = $this->report($ana);
        $reporte = Reporte::findOrFail($id);
        $viejos = [];
        for ($i = 1; $i <= ReportesService::MAX_HISTORIAL + 5; $i++) {
            $viejos[] = [
                'id' => (string) Str::uuid7(now()->subDay()->addSeconds($i)),
                'community_id' => $reporte->community_id,
                'reporte_id' => $id,
                'autor' => ReporteMensaje::FAMILIA,
                'texto' => "viejo {$i}",
                'created_at' => now()->subDay()->addSeconds($i),
            ];
        }
        foreach (array_chunk($viejos, 100) as $parte) {
            ReporteMensaje::insert($parte);
        }

        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => 'El más nuevo'])->assertCreated();

        $mensajes = $this->withToken($ana)->getJson("/api/v1/app/reportes/{$id}/mensajes")->assertOk()->json('data');
        $this->assertCount(ReportesService::MAX_HISTORIAL, $mensajes);
        $this->assertSame('El más nuevo', end($mensajes)['texto']);
        $this->assertSame('viejo 7', $mensajes[0]['texto']);
    }

    public function test_families_on_the_same_wifi_do_not_block_each_other(): void
    {
        Cache::flush();
        // Muchas entradas de la misma familia sí se frenan…
        for ($i = 0; $i < 10; $i++) {
            $this->postJson('/api/v1/app/pedir-pin', ['email' => $this->ana['email']])->assertOk();
        }
        $this->postJson('/api/v1/app/pedir-pin', ['email' => $this->ana['email']])->assertStatus(429);
        // …pero otra familia desde la misma red entra sin problema.
        $this->postJson('/api/v1/app/entrar', ['email' => $this->beto['email'], 'pin' => $this->beto['pin']])->assertOk();
    }

    public function test_wrong_pin_is_not_written_to_the_error_log(): void
    {
        Log::spy();

        $this->postJson('/api/v1/app/entrar', ['email' => $this->ana['email'], 'pin' => '000000'])->assertUnauthorized();

        Log::shouldNotHaveReceived('error');
    }

    public function test_family_that_lost_its_pin_gets_a_new_one_by_email(): void
    {
        $viejo = $this->ana['pin'];
        $token = $this->enter('ana@correo.mx', $viejo);

        $this->postJson('/api/v1/app/pedir-pin', ['email' => 'ANA@correo.mx'])->assertOk()->assertJsonPath('data.sent', true);

        $nuevo = null;
        Mail::assertSent(FamilyPinMail::class, function (FamilyPinMail $m) use (&$nuevo) {
            if ($m->hasTo('ana@correo.mx')) {
                $nuevo = $m->pin;
            }

            return true;
        });
        $this->assertNotSame($viejo, $nuevo);

        Cache::flush();
        $this->withToken($token)->getJson('/api/v1/app/yo')->assertUnauthorized();
        $this->postJson('/api/v1/app/entrar', ['email' => 'ana@correo.mx', 'pin' => $viejo])->assertStatus(401);
        $this->postJson('/api/v1/app/entrar', ['email' => 'ana@correo.mx', 'pin' => $nuevo])->assertOk()->assertJsonPath('data.familia.id', $this->ana['familia']);
    }

    public function test_desktop_codes_typed_in_the_app_get_a_clear_message(): void
    {
        $codes = app(OneTimeCodes::class);
        $this->useCommunity(null);

        // Cobrador activo que escribe el código de «entrar en un equipo nuevo» del escritorio.
        $login = $codes->issue($this->cobrador, OneTimeCode::LOGIN, now()->addMinutes(10));
        $this->postJson('/api/v1/app/entrar', ['email' => 'jose@sanisidro.mx', 'pin' => $login])->assertStatus(401)
            ->assertJsonPath('error.code', 'desktop_code')
            ->assertJsonPath('error.message', fn ($m) => str_contains($m, 'tu PIN para la app del celular'));

        // Cobrador nuevo que todavía no activa su cuenta y escribe el PIN de activación.
        $luis = User::factory()->forCommunity($this->community)
            ->create(['email' => 'luis@sanisidro.mx', 'is_active' => true, 'invited_at' => now(), 'activated_at' => null])
            ->assignRole(Roles::COBRADOR);
        $activar = $codes->issue($luis, OneTimeCode::ACTIVATION, now()->addHours(48));
        $this->postJson('/api/v1/app/entrar', ['email' => 'LUIS@sanisidro.mx ', 'pin' => $activar])->assertStatus(403)
            ->assertJsonPath('error.code', 'account_not_activated');
        // Con cualquier otro PIN también se le dice que primero active su cuenta (y no cuenta como intento).
        for ($i = 0; $i < 6; $i++) {
            $this->postJson('/api/v1/app/entrar', ['email' => 'luis@sanisidro.mx', 'pin' => '123456'])->assertStatus(403)
                ->assertJsonPath('error.code', 'account_not_activated')
                ->assertJsonPath('error.message', fn ($m) => str_contains($m, 'Activar mi cuenta'));
        }

        // El código de otra persona no da pista: es un PIN incorrecto normal.
        $this->postJson('/api/v1/app/entrar', ['email' => 'rosa@sanisidro.mx', 'pin' => $login])->assertStatus(401)
            ->assertJsonPath('error.code', 'invalid_pin');

        // Las pistas no cuentan como intento fallido: el primer error real deja 4 intentos.
        $this->postJson('/api/v1/app/entrar', ['email' => 'jose@sanisidro.mx', 'pin' => $login])->assertJsonPath('error.code', 'desktop_code');
        $otro = $login === '000000' ? '000001' : '000000';
        $this->postJson('/api/v1/app/entrar', ['email' => 'jose@sanisidro.mx', 'pin' => $otro])->assertStatus(401)
            ->assertJsonPath('error.code', 'invalid_pin')
            ->assertJsonPath('error.details.remaining_attempts', 4);

        // Y con su PIN de la app entra normal.
        $pin = $this->staffPin('jose@sanisidro.mx');
        $this->useCommunity(null);
        $this->postJson('/api/v1/app/entrar', ['email' => 'jose@sanisidro.mx', 'pin' => $pin])->assertOk();
    }

    public function test_staff_without_activated_account_get_the_activation_pin_again(): void
    {
        $luis = User::factory()->forCommunity($this->community)
            ->create(['email' => 'luis@sanisidro.mx', 'is_active' => true, 'invited_at' => now(), 'activated_at' => null])
            ->assignRole(Roles::COBRADOR);

        $this->postJson('/api/v1/app/pedir-pin', ['email' => 'Luis@sanisidro.mx'])->assertOk()->assertJsonPath('data.sent', true);
        Mail::assertSent(ActivationPinMail::class, fn (ActivationPinMail $m) => $m->hasTo('luis@sanisidro.mx'));
        Mail::assertNotSent(StaffPinMail::class, fn (StaffPinMail $m) => $m->hasTo('luis@sanisidro.mx'));
        $this->assertSame(1, OneTimeCode::where('user_id', $luis->id)->where('purpose', OneTimeCode::ACTIVATION)->count());

        // Si lo vuelve a pedir enseguida no le llega otro; pasados 2 minutos, sí.
        $this->postJson('/api/v1/app/pedir-pin', ['email' => 'luis@sanisidro.mx'])->assertOk();
        $this->assertSame(1, OneTimeCode::where('user_id', $luis->id)->where('purpose', OneTimeCode::ACTIVATION)->count());
        $this->travel(3)->minutes();
        $this->postJson('/api/v1/app/pedir-pin', ['email' => 'luis@sanisidro.mx'])->assertOk();
        $this->assertSame(2, OneTimeCode::where('user_id', $luis->id)->where('purpose', OneTimeCode::ACTIVATION)->count());
    }

    public function test_family_can_report_something_else(): void
    {
        $this->withToken($this->enter($this->ana['email'], $this->ana['pin']))
            ->post('/api/v1/app/reportes', ['tipo' => 'otro', 'descripcion' => 'Se rompió la tapa del registro', 'ubicacion' => 'Calle 1'], ['Accept' => 'application/json'])
            ->assertCreated()
            ->assertJsonPath('data.tipo', 'otro')
            ->assertJsonPath('data.tipo_texto', 'Otra cosa');
    }

    public function test_report_arrives_even_if_the_photo_cannot_be_saved(): void
    {
        $token = $this->enter($this->ana['email'], $this->ana['pin']);
        $disk = \Mockery::mock(\Illuminate\Contracts\Filesystem\Filesystem::class);
        $disk->shouldReceive('putFileAs')->andReturn(false);
        Storage::shouldReceive('disk')->andReturn($disk);

        $this->withToken($token)->post('/api/v1/app/reportes', [
            'tipo' => 'fuga', 'descripcion' => 'Fuga en la esquina', 'ubicacion' => 'Calle 1',
            'foto' => UploadedFile::fake()->createWithContent('fuga.png', base64_decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==')),
        ], ['Accept' => 'application/json'])
            ->assertCreated()
            ->assertJsonPath('data.foto_guardada', false)
            ->assertJsonPath('data.tiene_foto', false);

        $this->assertSame(1, Reporte::count());
        Mail::assertSent(NuevoReporteMail::class, fn (NuevoReporteMail $m) => $m->hasTo('jose@sanisidro.mx'));
    }

    public function test_cobrador_of_another_community_does_not_see_the_reports(): void
    {
        $id = $this->report($this->enter($this->ana['email'], $this->ana['pin']));
        $otra = Community::factory()->create(['name' => 'El Llano']);
        User::factory()->forCommunity($otra)
            ->create(['name' => 'Lalo', 'email' => 'lalo@llano.mx', 'is_active' => true, 'activated_at' => now()])->assignRole(Roles::COBRADOR);
        $lalo = $this->enter('lalo@llano.mx', $this->staffPin('lalo@llano.mx'));

        $this->withToken($lalo)->getJson('/api/v1/app/personal/reportes')->assertOk()->assertJsonCount(0, 'data');
        $this->withToken($lalo)->getJson("/api/v1/app/personal/reportes/{$id}/mensajes")->assertNotFound();
        $this->withToken($lalo)->postJson("/api/v1/app/personal/reportes/{$id}/responder", ['estado' => 'resuelto'])->assertNotFound();
    }

    public function test_unread_counter_for_family_and_staff(): void
    {
        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $id = $this->report($ana);
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $rosa = $this->enter('rosa@sanisidro.mx', $this->staffPin('rosa@sanisidro.mx'));

        // Reporte nuevo: para el personal cuenta como 1 sin leer hasta que lo abren.
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('data.0.no_leidos', 1);
        $this->withToken($jose)->getJson("/api/v1/app/personal/reportes/{$id}/mensajes")->assertOk();
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('data.0.no_leidos', 0);
        // Cada persona del comité lleva su cuenta.
        $this->withToken($rosa)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('data.0.no_leidos', 1);

        // José contesta dos veces: la familia tiene 2 sin leer; José ninguno.
        $this->travel(1)->seconds();
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/mensajes", ['texto' => 'Vamos para allá'])->assertCreated();
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/mensajes", ['texto' => 'Llegamos en 10 min'])->assertCreated();
        $this->withToken($ana)->getJson('/api/v1/app/reportes')->assertJsonPath('data.0.no_leidos', 2);
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('data.0.no_leidos', 0);

        // La familia abre la conversación y responde: ella queda en 0 y José con 1.
        $this->travel(1)->seconds();
        $this->withToken($ana)->getJson("/api/v1/app/reportes/{$id}/mensajes")->assertOk();
        $this->withToken($ana)->getJson('/api/v1/app/reportes')->assertJsonPath('data.0.no_leidos', 0);
        $this->travel(1)->seconds();
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => 'Gracias'])->assertCreated();
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('data.0.no_leidos', 1);
    }

    public function test_messages_and_new_reports_reach_phones_outside_the_chat(): void
    {
        config(['sinagua.tiempo_real' => [
            'enabled' => true, 'app_id' => 'sinagua', 'key' => 'llave', 'secret' => 'secreto',
            'server_url' => 'http://tiempo-real:6001', 'public_path' => '/ws',
        ], 'sinagua.push.enabled' => true]);
        Http::fake([
            'tiempo-real:6001/*' => Http::response(['ok' => true]),
            'exp.host/*' => Http::response(['data' => [['status' => 'ok']]]),
        ]);
        $pushA = fn (string $token) => fn (HttpRequest $r) => str_starts_with($r->url(), 'https://exp.host/')
            && in_array($token, array_column(json_decode($r->body(), true), 'to'), true);

        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $this->withToken($ana)->postJson('/api/v1/app/push-token', ['token' => 'ExponentPushToken[ana123]'])->assertOk();
        $this->withToken($jose)->postJson('/api/v1/app/push-token', ['token' => 'ExponentPushToken[jose456]'])->assertOk();
        $this->withToken($jose)->postJson('/api/v1/app/push-token', ['token' => 'cualquier-cosa'])->assertStatus(422);
        // Apagar y volver a prender las notificaciones desde Ajustes de la app.
        $this->withToken($jose)->deleteJson('/api/v1/app/push-token')->assertOk()->assertJsonPath('data.registrado', false);
        $this->assertDatabaseMissing('push_tokens', ['token' => 'ExponentPushToken[jose456]']);
        $this->withToken($jose)->postJson('/api/v1/app/push-token', ['token' => 'ExponentPushToken[jose456]'])->assertOk();

        // Reporte nuevo: al personal le llega notificación y aviso en vivo en su canal.
        $id = $this->report($ana);
        Http::assertSent(fn (HttpRequest $r) => $pushA('ExponentPushToken[jose456]')($r)
            && json_decode($r->body(), true)[0]['title'] === 'Reporte nuevo: Fuga de agua'
            && json_decode($r->body(), true)[0]['data']['reporte_id'] === $id);
        Http::assertSent(fn (HttpRequest $r) => str_contains($r->url(), 'tiempo-real')
            && json_decode($r->body(), true)['channels'] === ['private-personal.'.$this->community->id]
            && json_decode($r->body(), true)['name'] === 'aviso');

        // El comité contesta: a la familia le llega, esté donde esté.
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/mensajes", ['texto' => 'Voy en camino'])->assertCreated();
        Http::assertSent(fn (HttpRequest $r) => $pushA('ExponentPushToken[ana123]')($r)
            && json_decode($r->body(), true)[0]['body'] === 'Voy en camino'
            && json_decode($r->body(), true)[0]['title'] === 'Fuga de agua · José Cobrador');
        Http::assertSent(fn (HttpRequest $r) => str_contains($r->url(), 'tiempo-real')
            && json_decode($r->body(), true)['channels'] === ['private-familia.'.$this->ana['familia']]);

        // La familia contesta: le llega al personal.
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => 'Gracias'])->assertCreated();
        Http::assertSent(fn (HttpRequest $r) => $pushA('ExponentPushToken[jose456]')($r)
            && json_decode($r->body(), true)[0]['title'] === 'Familia Ana · Fuga de agua');

        // Tras salir, ese teléfono ya no recibe notificaciones.
        $this->withToken($ana)->postJson('/api/v1/app/salir')->assertOk();
        $antes = count(Http::recorded(fn (HttpRequest $r) => $pushA('ExponentPushToken[ana123]')($r)));
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/mensajes", ['texto' => '¿Sigue la fuga?'])->assertCreated();
        $this->assertCount($antes, Http::recorded(fn (HttpRequest $r) => $pushA('ExponentPushToken[ana123]')($r)));

        // Canales de avisos: cada quien solo el suyo.
        $canal = fn (string $c) => ['socket_id' => '1.2', 'channel_name' => $c];
        $ana2 = $this->enter($this->ana['email'], $this->ana['pin']);
        $beto = $this->enter($this->beto['email'], $this->beto['pin']);
        $this->withToken($ana2)->postJson('/api/v1/app/tiempo-real/auth', $canal('private-familia.'.$this->ana['familia']))->assertOk();
        $this->withToken($beto)->postJson('/api/v1/app/tiempo-real/auth', $canal('private-familia.'.$this->ana['familia']))->assertForbidden();
        $this->withToken($ana2)->postJson('/api/v1/app/tiempo-real/auth', $canal('private-personal.'.$this->community->id))->assertForbidden();
        $this->withToken($jose)->postJson('/api/v1/app/tiempo-real/auth', $canal('private-personal.'.$this->community->id))->assertOk();
        $this->withToken($jose)->postJson('/api/v1/app/tiempo-real/auth', $canal('private-personal.'.Str::uuid()))->assertForbidden();
    }

    public function test_phones_that_no_longer_exist_are_forgotten(): void
    {
        config(['sinagua.push.enabled' => true]);
        Http::fake(['exp.host/*' => Http::response(['data' => [['status' => 'error', 'details' => ['error' => 'DeviceNotRegistered']]]])]);

        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $this->withToken($jose)->postJson('/api/v1/app/push-token', ['token' => 'ExponentPushToken[viejo]'])->assertOk();
        $this->report($ana);

        $this->assertDatabaseMissing('push_tokens', ['token' => 'ExponentPushToken[viejo]']);
    }

    public function test_staff_see_their_profile_photo_in_the_app(): void
    {
        Storage::fake(config('sinagua.fotos_disk'));
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $this->withToken($jose)->get('/api/v1/app/personal/foto', ['Accept' => 'application/json'])->assertNotFound();

        Storage::disk(config('sinagua.fotos_disk'))->put('fotos/jose.png', 'png');
        $this->cobrador->forceFill(['photo_path' => 'fotos/jose.png'])->save();
        $this->withToken($jose)->get('/api/v1/app/personal/foto')->assertOk()->assertHeader('Content-Type', 'image/png');

        // Las familias no tienen esa foto.
        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $this->withToken($ana)->getJson('/api/v1/app/personal/foto')->assertForbidden();
    }

    public function test_resolved_report_closes_the_chat_and_thanks_the_family(): void
    {
        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $id = $this->report($ana);
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('meta.pendientes', 1);

        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/responder", ['estado' => 'resuelto'])
            ->assertOk()->assertJsonPath('data.estado', 'resuelto');

        // La familia recibe el agradecimiento como último mensaje.
        $this->withToken($ana)->getJson("/api/v1/app/reportes/{$id}/mensajes")->assertOk()
            ->assertJsonCount(1, 'data')
            ->assertJsonPath('data.0.texto', ReportesService::GRACIAS)
            ->assertJsonPath('data.0.autor', 'personal');

        // Nadie puede escribir más en ese chat.
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => 'Otra cosa'])
            ->assertStatus(409)->assertJsonPath('error.code', 'reporte_cerrado');
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/mensajes", ['texto' => 'Algo más'])
            ->assertStatus(409);
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('meta.pendientes', 0);

        // Marcarlo resuelto otra vez no repite el agradecimiento; si se reabre, se puede escribir.
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/responder", ['estado' => 'resuelto'])->assertOk();
        $this->withToken($jose)->postJson("/api/v1/app/personal/reportes/{$id}/responder", ['estado' => 'en_revision'])->assertOk();
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/mensajes", ['texto' => 'Volvió a fallar'])->assertCreated();
        $this->withToken($ana)->getJson("/api/v1/app/reportes/{$id}/mensajes")->assertJsonCount(2, 'data');
    }

    public function test_message_ticks_sent_delivered_and_read(): void
    {
        $ana = $this->enter($this->ana['email'], $this->ana['pin']);
        $id = $this->report($ana);
        $jose = $this->enter('jose@sanisidro.mx', $this->staffPin('jose@sanisidro.mx'));
        $estado = fn (string $token, string $ruta, int $i = 0) => $this->withToken($token)->getJson($ruta)->json("data.{$i}.estado");
        $chatAna = "/api/v1/app/reportes/{$id}/mensajes";
        $chatJose = "/api/v1/app/personal/reportes/{$id}/mensajes";

        // Enviado: una palomita gris.
        $this->travel(1)->seconds();
        $this->withToken($jose)->postJson($chatJose, ['texto' => 'Vamos para allá'])->assertCreated()->assertJsonPath('data.estado', 'enviado');
        $this->assertSame('enviado', $estado($jose, $chatJose));

        // Le llegó el aviso al teléfono de la familia: dos grises.
        $this->travel(1)->seconds();
        $this->withToken($ana)->postJson("/api/v1/app/reportes/{$id}/recibido")->assertOk();
        $this->assertSame('recibido', $estado($jose, $chatJose));

        // La familia abre el chat: dos azules.
        $this->travel(1)->seconds();
        $this->withToken($ana)->getJson($chatAna)->assertOk();
        $this->assertSame('leido', $estado($jose, $chatJose));

        // Al revés: la familia escribe; con abrir la bandeja ya le llegó al comité.
        $this->travel(1)->seconds();
        $this->withToken($ana)->postJson($chatAna, ['texto' => 'Gracias'])->assertCreated();
        $this->assertSame('enviado', $estado($ana, $chatAna, 1));
        $this->travel(1)->seconds();
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertOk();
        $this->assertSame('recibido', $estado($ana, $chatAna, 1));
        $this->travel(1)->seconds();
        $this->withToken($jose)->getJson($chatJose)->assertOk();
        $this->assertSame('leido', $estado($ana, $chatAna, 1));

        // En la lista también se ven las palomitas del último mensaje.
        $this->withToken($ana)->getJson('/api/v1/app/reportes')
            ->assertJsonPath('data.0.ultimo_mensaje.autor', 'familia')
            ->assertJsonPath('data.0.ultimo_mensaje.estado', 'leido');
        $this->travel(1)->seconds();
        $this->withToken($jose)->postJson($chatJose, ['texto' => 'Ya llegamos'])->assertCreated();
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')
            ->assertJsonPath('data.0.ultimo_mensaje.estado', 'enviado')
            ->assertJsonPath('data.0.ultimo_mensaje.user_id', $this->cobrador->id);
        $this->travel(1)->seconds();
        $this->withToken($ana)->getJson('/api/v1/app/reportes')->assertOk();
        $this->withToken($jose)->getJson('/api/v1/app/personal/reportes')->assertJsonPath('data.0.ultimo_mensaje.estado', 'recibido');

        // Solo quien puede ver el reporte puede marcarlo.
        $beto = $this->enter($this->beto['email'], $this->beto['pin']);
        $this->withToken($beto)->postJson("/api/v1/app/reportes/{$id}/recibido")->assertNotFound();
    }
}
