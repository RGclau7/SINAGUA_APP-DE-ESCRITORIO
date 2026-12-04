<?php

namespace App\Http\Controllers\Api\V1;

use App\FamiliaApp\ReportesService;
use App\Http\Controllers\Controller;
use App\Models\FamiliaSession;
use App\Models\Reporte;
use App\Models\ReporteMensaje;
use App\Models\User;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Storage;
use Illuminate\Validation\Rule;
use Symfony\Component\HttpFoundation\Response;
use Symfony\Component\HttpFoundation\StreamedResponse;

/**
 * App móvil del administrador y el cobrador: bandeja de reportes de las familias.
 * El administrador ve todos; el cobrador, los de sus viviendas asignadas.
 */
class PersonalAppController extends Controller
{
    public function __construct(private readonly ReportesService $reportes) {}

    /** GET /api/v1/app/personal/reportes?estado=pendientes|resueltos */
    public function reportes(Request $request): JsonResponse
    {
        $filtro = $request->query('estado');
        $query = $this->reportes->visiblesPara($this->user($request))
            ->when($filtro === 'pendientes', fn ($q) => $q->where('estado', '!=', 'resuelto'))
            ->when($filtro === 'resueltos', fn ($q) => $q->where('estado', 'resuelto'));

        $reportes = $query->orderByDesc('created_at')->limit(100)->get();
        $lector = ReportesService::lector(null, $this->user($request));
        $this->reportes->contarNoLeidos($reportes, $lector, true);
        $this->reportes->marcarEntregado($reportes, $lector);
        $this->reportes->estadoUltimos($reportes);
        $sinLeer = $this->reportes->visiblesPara($this->user($request))->where('estado', 'recibido')->count();
        $pendientes = $this->reportes->visiblesPara($this->user($request))->where('estado', '!=', 'resuelto')->count();

        return response()->json([
            'data' => $reportes->map(fn (Reporte $r) => ReportesService::present($r, true))->all(),
            'meta' => ['sin_atender' => $sinLeer, 'pendientes' => $pendientes],
        ]);
    }

    /** POST /api/v1/app/personal/reportes/{id}/recibido — al teléfono ya le llegó el aviso del mensaje. */
    public function recibido(Request $request, string $id): JsonResponse
    {
        $user = $this->user($request);
        $reporte = $this->reportes->visiblesPara($user)->findOrFail($id);
        $this->reportes->marcarEntregado([$reporte], ReportesService::lector(null, $user));

        return ApiResponse::ok(['ok' => true]);
    }

    /** GET /api/v1/app/personal/reportes/{id}/foto */
    public function foto(Request $request, string $id): StreamedResponse
    {
        $reporte = $this->reportes->visiblesPara($this->user($request))->findOrFail($id);
        abort_if($reporte->foto_path === null, 404);

        return Storage::disk(ReportesService::disk())->response($reporte->foto_path, null, ['Content-Type' => $reporte->foto_mime]);
    }

    /** POST /api/v1/app/personal/reportes/{id}/responder {estado, respuesta?} */
    public function responder(Request $request, string $id): JsonResponse
    {
        $data = $request->validate([
            'estado' => ['required', Rule::in(Reporte::ESTADOS)],
            'respuesta' => ['nullable', 'string', 'max:2000'],
        ]);

        $user = $this->user($request);
        $reporte = $this->reportes->visiblesPara($user)->findOrFail($id);
        $reporte = $this->reportes->responder($user, $reporte, $data['estado'], $data['respuesta'] ?? null);

        return ApiResponse::ok(ReportesService::present($reporte, true));
    }

    /** GET /api/v1/app/personal/reportes/{id}/mensajes */
    public function mensajes(Request $request, string $id): JsonResponse
    {
        $user = $this->user($request);
        $reporte = $this->reportes->visiblesPara($user)->findOrFail($id);
        $this->reportes->marcarLeido($reporte, ReportesService::lector(null, $user));

        return ApiResponse::ok($this->reportes->mensajes($reporte));
    }

    /** POST /api/v1/app/personal/reportes/{id}/mensajes {texto} */
    public function enviarMensaje(Request $request, string $id): JsonResponse
    {
        $data = $request->validate(['texto' => ['required', 'string', 'max:'.ReportesService::MAX_MENSAJE]]);
        $user = $this->user($request);
        $reporte = $this->reportes->visiblesPara($user)->findOrFail($id);

        $mensaje = $this->reportes->enviarMensaje($reporte, ReporteMensaje::PERSONAL, $user, $data['texto']);
        $this->reportes->marcarLeido($reporte, ReportesService::lector(null, $user));

        return ApiResponse::ok($mensaje, 201);
    }

    /** GET /api/v1/app/personal/foto — la foto que la persona puso al activar su cuenta (para Mi perfil). */
    public function miFoto(Request $request): Response
    {
        $path = $this->user($request)->photo_path;
        $disco = Storage::disk(config('sinagua.fotos_disk'));
        if ($path === null || ! $disco->exists($path)) {
            return ApiResponse::error('not_found', 'Esta cuenta no tiene foto.', 404);
        }
        $mimes = ['jpg' => 'image/jpeg', 'jpeg' => 'image/jpeg', 'png' => 'image/png', 'webp' => 'image/webp'];

        return $disco->response($path, null, [
            'Content-Type' => $mimes[strtolower(pathinfo($path, PATHINFO_EXTENSION))] ?? 'application/octet-stream',
            'Cache-Control' => 'private, no-store',
            'Content-Security-Policy' => "default-src 'none'",
        ]);
    }

    private function user(Request $request): User
    {
        return $request->attributes->get(FamiliaSession::class)->user;
    }
}
