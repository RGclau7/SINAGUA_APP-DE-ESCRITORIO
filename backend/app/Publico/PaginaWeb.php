<?php

namespace App\Publico;

use App\Comunidad\AjustesService;
use App\Estadisticas\EstadisticasComunidad;
use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\User;
use App\Tenancy\CurrentCommunity;
use Illuminate\Http\UploadedFile;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Storage;
use Illuminate\Support\Str;

/**
 * Página web pública de SINAGUA: qué comunidades publican sus totales, su foto de portada y los
 * datos que la página descarga. Solo totales: nada de nombres, adeudos, domicilios ni teléfonos.
 */
class PaginaWeb
{
    public const CACHE = 'publico.comunidades';

    /** Formatos de foto aceptados (por su contenido, no por la extensión). */
    public const FOTO_MIMES = ['image/jpeg' => 'jpg', 'image/png' => 'png', 'image/webp' => 'webp'];

    public const FOTO_MAX_KB = 2048;

    public function __construct(
        private readonly CurrentCommunity $context,
        private readonly EstadisticasComunidad $estadisticas,
    ) {}

    public static function disk(): string
    {
        return config('sinagua.fotos_disk', 's3');
    }

    /** Dirección pública única a partir del nombre ("San Isidro" → "san-isidro", "san-isidro-2"…). */
    public static function slugPara(Community $community): string
    {
        $base = Str::limit(Str::slug($community->name) ?: 'comunidad', 80, '');
        $slug = $base;
        for ($n = 2; Community::where('slug', $slug)->where('id', '!=', $community->id)->exists(); $n++) {
            $slug = "{$base}-{$n}";
        }

        return $slug;
    }

    public static function urlComunidad(string $slug): ?string
    {
        $web = rtrim((string) config('sinagua.web_url'), '/');

        return $web === '' ? null : "{$web}/comunidad/{$slug}";
    }

    public static function olvidarCache(): void
    {
        Cache::forget(self::CACHE);
    }

    /** Comunidades activas que decidieron publicar, con sus totales (se guarda 5 minutos). */
    public function comunidades(): array
    {
        return Cache::remember(self::CACHE, now()->addMinutes(5), fn () => [
            'actualizado' => now()->toIso8601String(),
            'comunidades' => $this->context->runAsSystem(fn () => Community::query()
                ->where('is_active', true)->where('publicar_web', true)->whereNotNull('slug')
                ->orderBy('name')->get())
                ->map(fn (Community $c) => [
                    'slug' => $c->slug,
                    'nombre' => $c->name,
                    'municipio' => (string) $c->municipality,
                    'estado' => (string) $c->state,
                    'lat' => $c->lat === null ? null : (float) $c->lat,
                    'lng' => $c->lng === null ? null : (float) $c->lng,
                    'foto' => $c->foto_path === null ? null : [
                        'url' => route('publico.comunidades.foto', ['slug' => $c->slug, 'v' => $c->foto_version], false),
                        'tipo' => self::FOTO_MIMES[$c->foto_mime] ?? 'jpg',
                        'version' => $c->foto_version,
                    ],
                    ...$this->estadisticas->publico($c),
                ])->values()->all(),
        ]);
    }

    /** La comunidad publicada con ese slug y su foto, o null. */
    public function fotoDe(string $slug): ?Community
    {
        return $this->context->runAsSystem(fn () => Community::query()
            ->where('slug', $slug)->where('is_active', true)->where('publicar_web', true)
            ->whereNotNull('foto_path')->first());
    }

    /** Foto de portada que sube el administrador desde el escritorio (JPG, PNG o WebP, hasta 2 MB). */
    public function guardarFoto(User $actor, Community $community, UploadedFile $foto): Community
    {
        $mensaje = 'Elija una foto JPG, PNG o WebP de hasta 2 MB y al menos 400 × 200 píxeles.';
        $mime = (string) $foto->getMimeType();
        $ext = self::FOTO_MIMES[$mime] ?? null;
        $medidas = $ext === null ? false : @getimagesize($foto->getRealPath());
        if ($ext === null || $foto->getSize() > self::FOTO_MAX_KB * 1024 || $medidas === false
            || ($medidas['mime'] ?? '') !== $mime || $medidas[0] < 400 || $medidas[1] < 200 || $medidas[0] > 8000 || $medidas[1] > 8000) {
            throw new ApiException('validation_error', $mensaje, 422, ['foto' => [$mensaje]]);
        }

        $version = Str::lower(Str::random(10));
        $path = "{$community->id}/publico/portada-{$version}.{$ext}";
        if (! Storage::disk(self::disk())->putFileAs(dirname($path), $foto, basename($path))) {
            throw new ApiException('storage_error', 'No se pudo guardar la foto. Intente de nuevo en unos minutos.', 503);
        }
        $anterior = $community->foto_path;
        $community->forceFill(['foto_path' => $path, 'foto_mime' => $mime, 'foto_version' => $version]);
        $this->context->runAsSystem(fn () => $community->save());
        if ($anterior !== null && $anterior !== $path) {
            Storage::disk(self::disk())->delete($anterior);
        }

        $this->registrar($actor, $community, 'ajustes.foto_subida', ['tipo' => $ext, 'ancho' => $medidas[0], 'alto' => $medidas[1]]);

        return $community;
    }

    public function quitarFoto(User $actor, Community $community): Community
    {
        if ($community->foto_path === null) {
            return $community;
        }
        Storage::disk(self::disk())->delete($community->foto_path);
        $community->forceFill(['foto_path' => null, 'foto_mime' => null, 'foto_version' => null]);
        $this->context->runAsSystem(fn () => $community->save());
        $this->registrar($actor, $community, 'ajustes.foto_quitada', []);

        return $community;
    }

    private function registrar(User $actor, Community $community, string $accion, array $data): void
    {
        AuditLog::record($accion, [
            'user_id' => $actor->id,
            'entity' => AjustesService::ENTITY,
            'entity_id' => $community->id,
            'data' => $data,
        ]);
        app(AjustesService::class)->publish($community);
        self::olvidarCache();
    }
}
