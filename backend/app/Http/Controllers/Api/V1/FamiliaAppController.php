<?php

namespace App\Http\Controllers\Api\V1;

use App\Legal\Legales;

use App\FamiliaApp\CuentaFamilia;
use App\FamiliaApp\FamiliaAuth;
use App\FamiliaApp\ReportesService;
use App\Http\Controllers\Controller;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Models\PushToken;
use App\Models\Reporte;
use App\Models\ReporteMensaje;
use App\Models\Roles;
use App\Models\User;
use App\Support\ApiResponse;
use App\TiempoReal\TiempoReal;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Storage;
use Illuminate\Validation\Rule;
use Symfony\Component\HttpFoundation\StreamedResponse;

/**
 * App móvil: entrada con PIN y lo que ve la familia (cuenta, recibos, finanzas y reportes).
 */
class FamiliaAppController extends Controller
{
    public function __construct(
        private readonly FamiliaAuth $auth,
        private readonly CuentaFamilia $cuenta,
        private readonly ReportesService $reportes,
        private readonly TiempoReal $tiempoReal,
    ) {}

    /**
     * POST /api/v1/app/entrar {email, pin} — entra una familia, un administrador o un cobrador.
     * Tras 5 PIN incorrectos seguidos con el mismo correo, responde 423 durante 15 minutos.
     */
    public function entrar(Request $request): JsonResponse
    {
        $data = $request->validate([
            'email' => ['required', 'email', 'max:190'],
            'pin' => ['required', 'string', 'max:20'],
        ]);

        [$session, $token] = $this->auth->login($data['email'], $data['pin'], $request->ip(), $request->userAgent());

        return ApiResponse::ok([
            'token' => $token,
            'token_type' => 'Bearer',
            'expires_at' => $session->expires_at->toIso8601String(),
            ...$this->quien($session),
        ]);
    }

    /** POST /api/v1/app/pedir-pin {email} — "¿No encuentras tu PIN?": llega uno nuevo a ese correo. */
    public function pedirPin(Request $request): JsonResponse
    {
        $data = $request->validate(['email' => ['required', 'email', 'max:190']]);
        $this->auth->pedirPin($data['email']);

        return ApiResponse::ok([
            'sent' => true,
            'message' => 'Si ese correo está registrado en SINAGUA, en unos minutos te llegará un PIN nuevo. El anterior deja de servir.',
        ]);
    }

    /** GET /api/v1/app/yo — quién tiene la sesión. */
    public function yo(Request $request): JsonResponse
    {
        return ApiResponse::ok($this->quien($this->session($request)));
    }

    /** POST /api/v1/app/salir — cierra la sesión de este teléfono. */
    public function salir(Request $request): JsonResponse
    {
        $this->session($request)->revoke();

        return ApiResponse::ok(['logged_out' => true]);
    }

    /** GET /api/v1/app/cuenta — estado de cuenta de la familia y sus últimos recibos. */
    public function cuenta(Request $request): JsonResponse
    {
        return ApiResponse::ok($this->cuenta->cuenta($this->familia($request)));
    }

    /** GET /api/v1/app/recibos — todos los recibos pagados de la familia. */
    public function recibos(Request $request): JsonResponse
    {
        return ApiResponse::ok($this->cuenta->recibos($this->familia($request)));
    }

    /** GET /api/v1/app/finanzas — dinero de la comunidad (transparencia). */
    public function finanzas(): JsonResponse
    {
        return ApiResponse::ok($this->cuenta->finanzas());
    }

    /** GET /api/v1/app/reportes — reportes de la familia, el más reciente primero. */
    public function reportes(Request $request): JsonResponse
    {
        $familia = $this->familia($request);
        $reportes = Reporte::with('respondidoPor')->conUltimoMensaje()->where('familia_id', $familia->id)
            ->orderByDesc('created_at')->limit(50)->get();
        $this->reportes->contarNoLeidos($reportes, ReportesService::lector($familia, null), false);
        $this->reportes->marcarEntregado($reportes, ReportesService::lector($familia, null));
        $this->reportes->estadoUltimos($reportes);

        return ApiResponse::ok($reportes->map(fn (Reporte $r) => ReportesService::present($r))->all());
    }

    /** POST /api/v1/app/reportes (multipart) {tipo, descripcion, ubicacion, latitud?, longitud?, foto?} */
    public function crearReporte(Request $request): JsonResponse
    {
        $data = $request->validate([
            'tipo' => ['required', Rule::in(array_keys(Reporte::TIPOS))],
            'descripcion' => ['required', 'string', 'min:5', 'max:2000'],
            'ubicacion' => ['required', 'string', 'max:255'],
            'latitud' => ['nullable', 'numeric', 'between:-90,90'],
            'longitud' => ['nullable', 'numeric', 'between:-180,180'],
            'foto' => ['nullable', 'file', 'max:'.ReportesService::MAX_FOTO_KB],
        ], [
            'foto.max' => 'La foto pesa demasiado: máximo 8 MB.',
            'foto.uploaded' => 'No se pudo subir la foto. Intenta con otra o con menos calidad.',
        ]);

        $reporte = $this->reportes->crear($this->familia($request), $data, $request->file('foto'));

        return ApiResponse::ok([
            ...ReportesService::present($reporte->fresh('respondidoPor')),
            // false: el reporte se envió, pero la foto no se pudo guardar (el teléfono lo avisa).
            'foto_guardada' => ! $request->hasFile('foto') || $reporte->foto_path !== null,
        ], 201);
    }

    /** GET /api/v1/app/reportes/{id}/foto — foto de un reporte de la propia familia. */
    public function fotoReporte(Request $request, string $id): StreamedResponse
    {
        $reporte = Reporte::where('familia_id', $this->familia($request)->id)->findOrFail($id);
        abort_if($reporte->foto_path === null, 404);

        return Storage::disk(ReportesService::disk())->response($reporte->foto_path, null, ['Content-Type' => $reporte->foto_mime]);
    }

    /** GET /api/v1/app/reportes/{id}/mensajes — conversación de un reporte de la familia. */
    public function mensajes(Request $request, string $id): JsonResponse
    {
        $reporte = $this->reporteDeLaFamilia($request, $id);
        $this->reportes->marcarLeido($reporte, ReportesService::lector($this->familia($request), null));

        return ApiResponse::ok($this->reportes->mensajes($reporte));
    }

    /** POST /api/v1/app/reportes/{id}/recibido — al teléfono ya le llegó el aviso del mensaje. */
    public function recibido(Request $request, string $id): JsonResponse
    {
        $reporte = $this->reporteDeLaFamilia($request, $id);
        $this->reportes->marcarEntregado([$reporte], ReportesService::lector($this->familia($request), null));

        return ApiResponse::ok(['ok' => true]);
    }

    /** POST /api/v1/app/reportes/{id}/mensajes {texto} */
    public function enviarMensaje(Request $request, string $id): JsonResponse
    {
        $data = $request->validate(['texto' => ['required', 'string', 'max:'.ReportesService::MAX_MENSAJE]]);
        $reporte = $this->reporteDeLaFamilia($request, $id);
        $mensaje = $this->reportes->enviarMensaje($reporte, ReporteMensaje::FAMILIA, null, $data['texto']);
        $this->reportes->marcarLeido($reporte, ReportesService::lector($this->familia($request), null));

        return ApiResponse::ok($mensaje, 201);
    }

    /**
     * POST /api/v1/app/tiempo-real/auth {socket_id, channel_name} — firma para entrar a un canal en vivo:
     * - private-reporte.{id}: el chat de un reporte de la familia o que esa persona del personal puede ver.
     * - private-familia.{id}: avisos de la propia familia (mensajes del comité en cualquier pantalla).
     * - private-personal.{comunidad}: avisos para el personal de esa comunidad (reportes y mensajes nuevos).
     */
    public function autorizarCanal(Request $request): JsonResponse
    {
        $data = $request->validate([
            'socket_id' => ['required', 'string', 'regex:/^\d+\.\d+$/'],
            'channel_name' => ['required', 'string', 'regex:/^private-(reporte|familia|personal)\.[0-9a-f-]{36}$/'],
        ]);
        [$clase, $id] = explode('.', substr($data['channel_name'], strlen('private-')), 2);
        $session = $this->session($request);
        $familia = $session->familia;
        $user = $session->user;

        $puede = match ($clase) {
            'reporte' => $familia !== null
                ? Reporte::where('familia_id', $familia->id)->whereKey($id)->exists()
                : $this->reportes->visiblesPara($user)->whereKey($id)->exists(),
            'familia' => $familia !== null && $familia->id === $id,
            'personal' => $familia === null && $user !== null && $user->community_id === $id,
        };
        abort_unless($puede, 403);

        // El protocolo de Pusher espera {auth} tal cual, sin el sobre {data}.
        return response()->json(['auth' => $this->tiempoReal->firmar($data['socket_id'], $data['channel_name'])]);
    }

    /**
     * POST /api/v1/app/push-token {token} — este teléfono quiere notificaciones (Expo Push).
     * Queda ligado a la sesión: al salir o con PIN nuevo deja de recibirlas.
     */
    public function registrarPush(Request $request): JsonResponse
    {
        $data = $request->validate([
            'token' => ['required', 'string', 'max:255', 'regex:/^(ExponentPushToken|ExpoPushToken)\[[A-Za-z0-9_\-]+\]$/'],
        ]);
        PushToken::updateOrCreate(['token' => $data['token']], ['familia_session_id' => $this->session($request)->id]);

        return ApiResponse::ok(['registrado' => true]);
    }

    /** DELETE /api/v1/app/push-token — la persona apagó las notificaciones en Ajustes de la app. */
    public function quitarPush(Request $request): JsonResponse
    {
        PushToken::where('familia_session_id', $this->session($request)->id)->delete();

        return ApiResponse::ok(['registrado' => false]);
    }

    private function reporteDeLaFamilia(Request $request, string $id): Reporte
    {
        return Reporte::with('familia')->where('familia_id', $this->familia($request)->id)->findOrFail($id);
    }

    private function session(Request $request): FamiliaSession
    {
        return $request->attributes->get(FamiliaSession::class);
    }

    private function familia(Request $request): Familia
    {
        return $this->session($request)->familia;
    }

    /** {tipo: familia, familia: {...}} o {tipo: personal, usuario: {...}}, más cómo conectarse al chat en vivo. */
    private function quien(FamiliaSession $session): array
    {
        return ($session->familia !== null
            ? ['tipo' => FamiliaAuth::FAMILIA, 'familia' => self::presentFamilia($session->familia)]
            : ['tipo' => FamiliaAuth::PERSONAL, 'usuario' => self::presentUsuario($session->user)])
            + ['tiempo_real' => $this->tiempoReal->conexion(), 'legal_pendiente' => $this->avisoPendiente($session)];
    }

    /** En el teléfono solo se pide el aviso de privacidad (el acuerdo del comité se acepta en el escritorio). */
    private function avisoPendiente(FamiliaSession $session): array
    {
        $legales = app(Legales::class);
        $pendientes = $session->familia !== null
            ? $legales->pendientesFamilia($session->familia)
            : $legales->pendientesUsuario($session->user);

        return array_values(array_intersect($pendientes, [Legales::AVISO]));
    }

    /** POST /api/v1/app/legal/aceptar {aviso_privacidad: true} — acepta el aviso de privacidad desde el teléfono. */
    public function aceptarAviso(Request $request): JsonResponse
    {
        $request->validate(['aviso_privacidad' => ['accepted']], ['aviso_privacidad.accepted' => 'Para continuar, acepta el aviso de privacidad.']);
        $session = $this->session($request);
        $legales = app(Legales::class);
        if ($session->familia !== null) {
            $legales->aceptarFamilia($session->familia, 'movil', $request->ip(), $request->userAgent());
        } else {
            $legales->aceptarUsuario($session->user, [Legales::AVISO], 'movil', $request->ip(), $request->userAgent());
        }

        return ApiResponse::ok(['legal_pendiente' => $this->avisoPendiente($session)]);
    }

    public static function presentFamilia(Familia $familia): array
    {
        $head = $familia->head;

        return [
            'id' => $familia->id,
            'name' => $familia->name,
            'email' => $familia->email,
            'titular' => $head === null ? null : trim(implode(' ', array_filter([
                $head->given_names, $head->paternal_surname, $head->maternal_surname,
            ]))),
            'address' => $familia->vivienda?->label(),
            'community' => ['id' => $familia->community->id, 'name' => $familia->community->name],
        ];
    }

    public static function presentUsuario(User $user): array
    {
        return [
            'id' => $user->id,
            'name' => $user->name,
            'email' => $user->email,
            'rol' => $user->hasRole(Roles::ADMIN) ? Roles::ADMIN : Roles::COBRADOR,
            'community' => ['id' => $user->community->id, 'name' => $user->community->name],
        ];
    }
}
