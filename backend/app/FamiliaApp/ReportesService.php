<?php

namespace App\FamiliaApp;

use App\Exceptions\ApiException;
use App\Mail\NuevoReporteMail;
use App\Models\AuditLog;
use App\Models\Familia;
use App\Models\Reporte;
use App\Models\ReporteMensaje;
use App\Models\Roles;
use App\Models\User;
use App\Avisos\AvisosApp;
use App\TiempoReal\TiempoReal;
use Illuminate\Database\Eloquent\Builder;
use Illuminate\Http\UploadedFile;
use Illuminate\Support\Carbon;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Mail;
use Illuminate\Support\Facades\Storage;
use RuntimeException;
use Throwable;

/**
 * Reportes de las familias (quejas, fallas y sugerencias) y su respuesta.
 *
 * - La familia los manda desde la app con foto y ubicación opcionales.
 * - Les llega un correo a los administradores de la comunidad y al cobrador asignado a la
 *   vivienda; los ven y contestan desde la app (vista del personal).
 * - El administrador ve todos; el cobrador, los de sus viviendas asignadas.
 * - Cada reporte tiene su conversación en vivo (tipo chat) entre la familia y el comité.
 */
class ReportesService
{
    public const MAX_FOTO_KB = 8 * 1024;

    public const MAX_HISTORIAL = 500;

    public const MAX_MENSAJE = 2000;

    public function __construct(private readonly TiempoReal $tiempoReal, private readonly AvisosApp $avisos) {}

    private const FOTO_MIMES = [
        'image/jpeg' => 'jpg', 'image/jpg' => 'jpg', 'image/pjpeg' => 'jpg', 'image/png' => 'png',
        'image/heic' => 'heic', 'image/heif' => 'heic', 'image/heic-sequence' => 'heic', 'image/heif-sequence' => 'heic',
        'image/webp' => 'webp',
    ];

    private const FOTO_EXTENSIONES = ['jpg' => 'image/jpeg', 'jpeg' => 'image/jpeg', 'png' => 'image/png', 'heic' => 'image/heic', 'heif' => 'image/heic', 'webp' => 'image/webp'];

    public function crear(Familia $familia, array $data, ?UploadedFile $foto): Reporte
    {
        // La foto se revisa antes de guardar nada, para no dejar un reporte a medias.
        [$mime, $ext] = $foto === null ? [null, null] : self::tipoDeFoto($foto);

        $reporte = DB::transaction(function () use ($familia, $data) {
            $reporte = new Reporte;
            $reporte->forceFill([
                'community_id' => $familia->community_id,
                'familia_id' => $familia->id,
                'vivienda_id' => $familia->vivienda_id,
                'tipo' => $data['tipo'],
                'descripcion' => trim($data['descripcion']),
                'ubicacion' => trim($data['ubicacion']),
                'latitud' => $data['latitud'] ?? null,
                'longitud' => $data['longitud'] ?? null,
                'estado' => 'recibido',
            ])->save();

            AuditLog::record('reporte.created', [
                'community_id' => $familia->community_id,
                'entity' => 'reportes',
                'entity_id' => $reporte->id,
                'data' => ['familia' => $familia->name, 'tipo' => Reporte::TIPOS[$reporte->tipo]],
            ]);

            return $reporte;
        });

        if ($foto !== null) {
            try {
                $this->guardarFoto($reporte, $foto, $mime, $ext);
            } catch (Throwable $e) {
                // Si el almacenamiento de fotos falla, el reporte igual llega al comité (sin foto):
                // antes se quedaba guardado a medias, sin aviso, y la familia lo volvía a mandar.
                report($e);
            }
        }

        $reporteId = $reporte->id;
        DB::afterCommit(fn () => $this->avisar($reporteId));

        return $reporte;
    }

    /** Reportes que ve esta persona del personal: todos los de su comunidad (administrador o cobrador). */
    public function visiblesPara(User $user): Builder
    {
        return Reporte::query()->with(['familia', 'vivienda', 'respondidoPor'])->conUltimoMensaje()
            ->where('community_id', $user->community_id);
    }

    public function responder(User $user, Reporte $reporte, string $estado, ?string $respuesta): Reporte
    {
        $respuesta = $respuesta === null ? null : trim($respuesta);
        if ($respuesta !== null && $respuesta !== '') {
            $this->guardarMensaje($reporte, ReporteMensaje::PERSONAL, $user, $respuesta);
        }
        $reporte->forceFill([
            'estado' => $estado,
            'respuesta' => $respuesta === '' ? $reporte->respuesta : ($respuesta ?? $reporte->respuesta),
            'respondido_por' => $user->id,
            'respondido_at' => now(),
        ])->save();

        AuditLog::record('reporte.answered', [
            'community_id' => $reporte->community_id,
            'user_id' => $user->id,
            'entity' => 'reportes',
            'entity_id' => $reporte->id,
            'data' => ['estado' => $estado],
        ]);

        $reporte = Reporte::with(['familia', 'vivienda', 'respondidoPor'])->conUltimoMensaje()->findOrFail($reporte->id);
        $this->avisarEstado($reporte);

        return $reporte;
    }

    /**
     * Conversación del reporte, del mensaje más viejo al más nuevo. Si es muy larga, llegan los
     * últimos MAX_HISTORIAL (antes llegaban los primeros y los nuevos ya no se veían).
     */
    public function mensajes(Reporte $reporte): array
    {
        return ReporteMensaje::with(['user', 'reporte.familia'])->where('reporte_id', $reporte->id)
            ->orderByDesc('created_at')->orderByDesc('id')->limit(self::MAX_HISTORIAL)->get()
            ->reverse()->values()
            ->map(fn (ReporteMensaje $m) => self::presentMensaje($m))->all();
    }

    /**
     * Mensaje nuevo en la conversación; llega en vivo a quien la tenga abierta.
     * La primera vez que contesta el comité, el reporte pasa a "en revisión".
     */
    public function enviarMensaje(Reporte $reporte, string $autor, ?User $user, string $texto): array
    {
        $mensaje = $this->guardarMensaje($reporte, $autor, $user, trim($texto));

        if ($autor === ReporteMensaje::PERSONAL && $reporte->estado === 'recibido') {
            $reporte->forceFill(['estado' => 'en_revision', 'respondido_por' => $user?->id, 'respondido_at' => now()])->save();
            $this->avisarEstado($reporte->fresh(['respondidoPor']));
        }

        return $mensaje;
    }

    public static function presentMensaje(ReporteMensaje $m): array
    {
        return [
            'id' => $m->id,
            'reporte_id' => $m->reporte_id,
            'autor' => $m->autor,
            'user_id' => $m->user_id,
            'nombre' => $m->autor === ReporteMensaje::PERSONAL ? $m->user?->name : $m->reporte?->familia?->name,
            'texto' => $m->texto,
            'created_at' => $m->created_at?->toIso8601String(),
        ];
    }

    private function guardarMensaje(Reporte $reporte, string $autor, ?User $user, string $texto): array
    {
        $mensaje = ReporteMensaje::create([
            'community_id' => $reporte->community_id,
            'reporte_id' => $reporte->id,
            'autor' => $autor,
            'user_id' => $autor === ReporteMensaje::PERSONAL ? $user?->id : null,
            'texto' => $texto,
        ]);
        $mensaje->setRelation('user', $user);
        $mensaje->setRelation('reporte', $reporte->loadMissing('familia'));

        $datos = self::presentMensaje($mensaje);
        $this->tiempoReal->publicar($reporte->canal(), 'mensaje', $datos);
        // A quien no tiene abierto este chat: aviso en la app y notificación del teléfono.
        $this->avisos->mensajeNuevo($reporte, $datos, $user);

        return $datos;
    }

    private function avisarEstado(Reporte $reporte): void
    {
        $this->tiempoReal->publicar($reporte->canal(), 'estado', [
            'reporte_id' => $reporte->id,
            'estado' => $reporte->estado,
            'respondido_por' => $reporte->respondidoPor?->name,
        ]);
    }

    /** Quién lee: la familia (todos sus teléfonos comparten la cuenta) o cada persona del comité. */
    public static function lector(?Familia $familia, ?User $user): string
    {
        return $familia !== null ? 'familia:'.$familia->id : 'user:'.$user?->id;
    }

    /** Marca la conversación como leída hasta ahora por ese lector. */
    public function marcarLeido(Reporte $reporte, string $lector): void
    {
        DB::table('reporte_lecturas')->updateOrInsert(
            ['reporte_id' => $reporte->id, 'lector' => $lector],
            ['community_id' => $reporte->community_id, 'leido_at' => now()],
        );
    }

    /**
     * Pone en cada reporte cuántos mensajes del otro lado no ha leído ese lector (no_leidos).
     * Para el personal, un reporte nuevo que nadie de ellos ha abierto cuenta como 1.
     *
     * @param  iterable<Reporte>  $reportes
     */
    public function contarNoLeidos(iterable $reportes, string $lector, bool $paraPersonal): void
    {
        $reportes = collect($reportes);
        if ($reportes->isEmpty()) {
            return;
        }
        $ids = $reportes->pluck('id')->all();
        $autorOtro = $paraPersonal ? ReporteMensaje::FAMILIA : ReporteMensaje::PERSONAL;

        $leidos = DB::table('reporte_lecturas')->whereIn('reporte_id', $ids)->where('lector', $lector)->pluck('leido_at', 'reporte_id');
        $conteo = DB::table('reporte_mensajes as m')
            ->leftJoin('reporte_lecturas as l', fn ($j) => $j->on('l.reporte_id', '=', 'm.reporte_id')->where('l.lector', '=', $lector))
            ->whereIn('m.reporte_id', $ids)
            ->where('m.autor', $autorOtro)
            ->where(fn ($q) => $q->whereNull('l.leido_at')->orWhereColumn('m.created_at', '>', 'l.leido_at'))
            ->groupBy('m.reporte_id')
            ->selectRaw('m.reporte_id, count(*) as n')
            ->pluck('n', 'reporte_id');

        foreach ($reportes as $r) {
            $n = (int) ($conteo[$r->id] ?? 0);
            if ($paraPersonal && $n === 0 && ! isset($leidos[$r->id])) {
                $n = 1;
            }
            $r->setAttribute('no_leidos', $n);
        }
    }

    public static function present(Reporte $r, bool $paraPersonal = false): array
    {
        $data = [
            'id' => $r->id,
            'tipo' => $r->tipo,
            'tipo_texto' => Reporte::TIPOS[$r->tipo] ?? $r->tipo,
            'descripcion' => $r->descripcion,
            'ubicacion' => $r->ubicacion,
            'latitud' => $r->latitud,
            'longitud' => $r->longitud,
            'tiene_foto' => $r->foto_path !== null,
            'no_leidos' => (int) ($r->getAttribute('no_leidos') ?? 0),
            'estado' => $r->estado,
            'respuesta' => $r->respuesta,
            'respondido_por' => $r->respondidoPor?->name,
            'respondido_at' => $r->respondido_at?->toIso8601String(),
            'created_at' => $r->created_at?->toIso8601String(),
            'ultimo_mensaje' => $r->getAttribute('ultimo_texto') === null ? null : [
                'autor' => $r->getAttribute('ultimo_autor'),
                'texto' => $r->getAttribute('ultimo_texto'),
                'created_at' => Carbon::parse($r->getAttribute('ultimo_at'))->toIso8601String(),
            ],
        ];
        if ($paraPersonal) {
            $data['familia'] = $r->familia?->name;
            $data['domicilio'] = $r->vivienda?->label();
        }

        return $data;
    }

    public static function disk(): string
    {
        return config('sinagua.comprobantes_disk', 's3');
    }

    /** @return array{0: string, 1: string} mime y extensión con que se guarda la foto */
    private static function tipoDeFoto(UploadedFile $foto): array
    {
        $mime = (string) $foto->getMimeType();
        // Algunos teléfonos mandan fotos que el servidor no reconoce por su contenido (por ejemplo
        // HEIC en servidores sin soporte): entonces se usa la extensión del archivo.
        if (! isset(self::FOTO_MIMES[$mime]) && ($mime === 'application/octet-stream' || str_starts_with($mime, 'image/'))) {
            $mime = self::FOTO_EXTENSIONES[strtolower($foto->getClientOriginalExtension())] ?? $mime;
        }
        $mensaje = 'Esa foto no se puede usar. Toma la foto con la cámara de la app o elige otra (JPG, PNG o HEIC).';
        $ext = self::FOTO_MIMES[$mime] ?? throw new ApiException('validation_error', $mensaje, 422, ['foto' => [$mensaje]]);

        return [$mime, $ext];
    }

    private function guardarFoto(Reporte $reporte, UploadedFile $foto, string $mime, string $ext): void
    {
        $path = "{$reporte->community_id}/reportes/{$reporte->id}.{$ext}";
        if (! Storage::disk(self::disk())->putFileAs(dirname($path), $foto, basename($path))) {
            throw new RuntimeException('No se pudo guardar la foto del reporte en el disco «'.self::disk().'». Revisa AWS_* (R2) en el servidor.');
        }
        $reporte->forceFill(['foto_path' => $path, 'foto_mime' => $mime])->save();
    }

    /** Aviso en la app y correo a los administradores y cobradores de la comunidad. */
    private function avisar(string $reporteId): void
    {
        $reporte = Reporte::with(['familia', 'vivienda'])->find($reporteId);
        if ($reporte === null) {
            return;
        }

        // En la app (personal con la app abierta o notificación del teléfono), antes que el correo.
        $this->avisos->reporteNuevo($reporte);

        // A todo el personal de la comunidad: cualquier cobrador o administrador puede hacerse cargo.
        $destinatarios = User::where('community_id', $reporte->community_id)
            ->where('is_active', true)
            ->role([Roles::ADMIN, Roles::COBRADOR])
            ->get();

        foreach ($destinatarios as $user) {
            try {
                Mail::to($user->email)->send(new NuevoReporteMail(
                    $user->name,
                    Reporte::TIPOS[$reporte->tipo] ?? $reporte->tipo,
                    $reporte->familia?->name ?? '',
                    $reporte->ubicacion,
                    $reporte->descripcion,
                ));
            } catch (Throwable $e) {
                // Si el servidor de correo no responde, no se espera otra vez por cada destinatario.
                report($e);

                return;
            }
        }
    }
}
