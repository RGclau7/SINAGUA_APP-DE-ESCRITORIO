<?php

namespace Tests\Feature;

use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use Database\Seeders\RoleSeeder;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Http\UploadedFile;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Mail;
use Illuminate\Support\Facades\Storage;
use Tests\TestCase;

/**
 * Página web pública: cada comunidad decide desde el escritorio si publica sus totales, su
 * ubicación y su foto. La API pública solo trae totales, sin datos personales.
 */
class PaginaWebTest extends TestCase
{
    use RefreshDatabase;

    private Community $community;

    private User $admin;

    protected function setUp(): void
    {
        parent::setUp();
        $this->seed(RoleSeeder::class);
        Storage::fake('s3');
        Mail::fake();
        Cache::flush();

        $this->community = Community::factory()->create(['name' => 'San Isidro', 'municipality' => 'Dolores Hidalgo', 'state' => 'Guanajuato', 'contact_phone' => '4180000000']);
        $this->admin = User::factory()->forCommunity($this->community)->create(['name' => 'Ana Pérez'])->assignRole(Roles::ADMIN);
        $this->comoAdmin();
    }

    private function comoAdmin(): void
    {
        $this->useCommunity($this->community);
        $this->actingAs($this->admin, 'api');
    }

    /** PNG real (cabecera, datos y fin) del tamaño pedido, sin depender de GD. */
    private static function png(int $w, int $h): string
    {
        $chunk = fn (string $type, string $data) => pack('N', strlen($data)).$type.$data.pack('N', crc32($type.$data));
        $raw = str_repeat("\0".str_repeat("\x0b\x6e\x99", $w), $h);

        return "\x89PNG\r\n\x1a\n".$chunk('IHDR', pack('NNCCCCC', $w, $h, 8, 2, 0, 0, 0)).$chunk('IDAT', gzcompress($raw)).$chunk('IEND', '');
    }

    private function datosPublicos(): array
    {
        Cache::flush();
        $this->useCommunity(null);
        $data = $this->getJson('/api/v1/publico/comunidades')->assertOk()->json('data');
        $this->comoAdmin();

        return $data;
    }

    public function test_only_communities_that_choose_to_publish_appear(): void
    {
        $this->assertSame([], $this->datosPublicos()['comunidades']);

        $this->patchJson('/api/v1/ajustes', ['publicar_web' => true, 'lat' => 21.1561, 'lng' => -100.9312])
            ->assertOk()->assertJsonPath('data.publicar_web', true)->assertJsonPath('data.lat', 21.1561);

        $lista = $this->datosPublicos()['comunidades'];
        $this->assertCount(1, $lista);
        $this->assertSame('san-isidro', $lista[0]['slug']);
        $this->assertSame('Dolores Hidalgo', $lista[0]['municipio']);
        $this->assertSame(-100.9312, $lista[0]['lng']);
        $this->assertNull($lista[0]['foto']);
        $this->assertCount(12, $lista[0]['meses']);

        // Una comunidad desactivada por el superadministrador deja de aparecer.
        $this->community->forceFill(['is_active' => false])->save();
        $this->assertSame([], $this->datosPublicos()['comunidades']);
    }

    public function test_public_totals_match_the_community_and_have_no_personal_data(): void
    {
        $this->postJson('/api/v1/padron/registro', [
            'vivienda' => ['address' => 'Calle Hidalgo 12'],
            'titular' => ['given_names' => 'Rosa', 'paternal_surname' => 'López'],
            'familia' => ['name' => 'Familia López', 'email' => 'rosa@correo.mx', 'phone' => '4181234567'],
        ])->assertCreated();
        $cat = $this->postJson('/api/v1/ingresos/categorias', ['name' => 'Baños comunitarios'])->json('data.id');
        $this->postJson('/api/v1/ingresos', ['categoria_id' => $cat, 'amount_cents' => 150000, 'received_on' => now()->toDateString()])->assertCreated();
        foreach (['Cloro' => 20000, 'cloro ' => 5000, 'Luz de la bomba' => 40000] as $concepto => $cents) {
            $this->postJson('/api/v1/gastos', ['fondo_id' => $cat, 'concepto' => $concepto, 'amount_cents' => $cents, 'spent_on' => now()->toDateString()])->assertCreated();
        }
        $this->patchJson('/api/v1/ajustes', ['publicar_web' => true])->assertOk();

        Cache::flush();
        $this->useCommunity(null);
        $res = $this->getJson('/api/v1/publico/comunidades')->assertOk();
        $c = $res->json('data.comunidades.0');

        $this->assertSame(1500, $c['meses'][11]['entro']);
        $this->assertSame([['concepto' => 'Luz de la bomba', 'monto' => 400], ['concepto' => 'Cloro', 'monto' => 250]], $c['meses'][11]['gastos']);
        $this->assertSame(850, $c['caja']);
        $this->assertSame(1, $c['familias']);
        $this->assertSame(1, $c['alCorriente']);
        $this->assertNull($c['ultimoCorte']);

        // Nada personal: ni familias, ni personal, ni domicilios, ni teléfonos.
        $json = $res->getContent();
        foreach (['López', 'Rosa', 'Hidalgo 12', 'rosa@correo.mx', '4181234567', '4180000000', 'Ana Pérez'] as $dato) {
            $this->assertStringNotContainsString($dato, $json);
        }
        $this->assertStringContainsString('public', (string) $res->headers->get('Cache-Control'));
    }

    public function test_admin_uploads_and_removes_the_cover_photo(): void
    {
        $this->patchJson('/api/v1/ajustes', ['publicar_web' => true])->assertOk();

        $data = $this->post('/api/v1/ajustes/foto', ['foto' => UploadedFile::fake()->createWithContent('pozo.png', self::png(800, 400))], ['Accept' => 'application/json'])
            ->assertOk()->assertJsonPath('data.tiene_foto', true)->json('data');
        $this->assertTrue($data['publicar_web']);

        $foto = $this->datosPublicos()['comunidades'][0]['foto'];
        $this->assertSame('png', $foto['tipo']);
        $this->assertStringStartsWith('/api/v1/publico/comunidades/san-isidro/foto?v=', $foto['url']);

        $this->useCommunity(null);
        $this->get($foto['url'])->assertOk()->assertHeader('Content-Type', 'image/png');
        $this->comoAdmin();

        $this->deleteJson('/api/v1/ajustes/foto')->assertOk()->assertJsonPath('data.tiene_foto', false);
        $this->assertNull($this->datosPublicos()['comunidades'][0]['foto']);
        $this->assertSame([], Storage::disk('s3')->allFiles());
        $this->getJson('/api/v1/publico/comunidades/san-isidro/foto')->assertNotFound();
    }

    public function test_desktop_sees_the_saved_photo_even_if_not_published(): void
    {
        $this->getJson('/api/v1/ajustes/foto')->assertNotFound();
        $this->post('/api/v1/ajustes/foto', ['foto' => UploadedFile::fake()->createWithContent('pozo.png', self::png(800, 400))], ['Accept' => 'application/json'])
            ->assertOk()->assertJsonPath('data.publicar_web', false);

        $this->get('/api/v1/ajustes/foto')->assertOk()->assertHeader('Content-Type', 'image/png');
        $this->getJson('/api/v1/publico/comunidades/san-isidro/foto')->assertNotFound(); // sin publicar no es pública
    }

    public function test_rejects_files_that_are_not_photos_or_too_small(): void
    {
        $this->post('/api/v1/ajustes/foto', ['foto' => UploadedFile::fake()->createWithContent('pozo.png', '<?php echo 1;')], ['Accept' => 'application/json'])
            ->assertStatus(422)->assertJsonPath('error.code', 'validation_error');
        $this->post('/api/v1/ajustes/foto', ['foto' => UploadedFile::fake()->createWithContent('chica.png', self::png(100, 80))], ['Accept' => 'application/json'])
            ->assertStatus(422);
        $this->assertSame([], Storage::disk('s3')->allFiles());
    }

    public function test_only_the_admin_changes_publishing_and_location_is_validated(): void
    {
        $this->patchJson('/api/v1/ajustes', ['lat' => 21.1])->assertStatus(422);
        $this->patchJson('/api/v1/ajustes', ['lat' => 95, 'lng' => 10])->assertStatus(422);

        $cobrador = User::factory()->forCommunity($this->community)->create()->assignRole(Roles::COBRADOR);
        $this->actingAs($cobrador, 'api');
        $this->patchJson('/api/v1/ajustes', ['publicar_web' => true])->assertForbidden();
        $this->post('/api/v1/ajustes/foto', ['foto' => UploadedFile::fake()->createWithContent('pozo.png', self::png(800, 400))], ['Accept' => 'application/json'])->assertForbidden();
    }

    public function test_slug_is_unique_and_stays_when_the_name_changes(): void
    {
        $otra = Community::factory()->create(['name' => 'San Isidro', 'publicar_web' => true, 'slug' => 'san-isidro']);
        $this->patchJson('/api/v1/ajustes', ['publicar_web' => true])->assertOk();

        $this->assertSame('san-isidro-2', $this->community->fresh()->slug);
        $this->assertSame('san-isidro', $otra->fresh()->slug);
    }
}
