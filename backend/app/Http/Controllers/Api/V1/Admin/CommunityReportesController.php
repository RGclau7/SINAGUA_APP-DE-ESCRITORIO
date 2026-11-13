<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\FamiliaApp\ReportesService;
use App\Http\Controllers\Controller;
use App\Models\Community;
use App\Models\Reporte;
use App\Support\ApiResponse;
use App\Tenancy\CurrentCommunity;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Storage;
use Symfony\Component\HttpFoundation\StreamedResponse;

/**
 * Solo superadministrador: ver (sin contestar) los reportes que las familias de una comunidad
 * mandan desde la app, con su foto y su conversación. Los contesta el comité de la comunidad.
 */
class CommunityReportesController extends Controller
{
    public function __construct(
        private readonly CurrentCommunity $context,
        private readonly ReportesService $reportes,
    ) {}

    /** GET /api/v1/admin/communities/{id}/reportes?estado=pendientes|resueltos */
    public function index(Request $request, string $id): JsonResponse
    {
        $community = Community::findOrFail($id);
        $filtro = $request->query('estado');

        $data = $this->context->runAsSystem(fn () => $this->query($community)
            ->when($filtro === 'pendientes', fn ($q) => $q->where('estado', '!=', 'resuelto'))
            ->when($filtro === 'resueltos', fn ($q) => $q->where('estado', 'resuelto'))
            ->orderByDesc('created_at')->limit(200)->get()
            ->map(fn (Reporte $r) => ReportesService::present($r, true))->all());

        return ApiResponse::ok($data);
    }

    /** GET /api/v1/admin/communities/{id}/reportes/{reporte}/mensajes */
    public function mensajes(string $id, string $reporte): JsonResponse
    {
        $community = Community::findOrFail($id);

        return ApiResponse::ok($this->context->runAsSystem(
            fn () => $this->reportes->mensajes($this->query($community)->findOrFail($reporte))));
    }

    /** GET /api/v1/admin/communities/{id}/reportes/{reporte}/foto */
    public function foto(string $id, string $reporte): StreamedResponse
    {
        $community = Community::findOrFail($id);
        $found = $this->context->runAsSystem(fn () => Reporte::where('community_id', $community->id)->findOrFail($reporte));
        abort_if($found->foto_path === null, 404);

        return Storage::disk(ReportesService::disk())->response($found->foto_path, null, ['Content-Type' => $found->foto_mime]);
    }

    private function query(Community $community)
    {
        return Reporte::query()->with(['familia', 'vivienda', 'respondidoPor'])->conUltimoMensaje()
            ->where('reportes.community_id', $community->id);
    }
}
