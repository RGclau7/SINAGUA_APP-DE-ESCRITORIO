<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\Estadisticas\EstadisticasComunidad;
use App\Http\Controllers\Controller;
use App\Models\Community;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;

/**
 * Solo superadministrador: estadísticas de dinero, familias y reportes de una comunidad y la
 * comparación entre comunidades. Son totales; no se ve ni se cambia ningún movimiento.
 */
class EstadisticasController extends Controller
{
    public function __construct(private readonly EstadisticasComunidad $estadisticas) {}

    /** GET /api/v1/admin/communities/{id}/estadisticas?meses=3|6|12 */
    public function show(Request $request, string $id): JsonResponse
    {
        $community = Community::findOrFail($id);

        return ApiResponse::ok($this->estadisticas->detalle($community, $this->meses($request, 6)));
    }

    /** GET /api/v1/admin/estadisticas?meses=3|6|12 */
    public function index(Request $request): JsonResponse
    {
        return ApiResponse::ok($this->estadisticas->comparar($this->meses($request, 12)));
    }

    private function meses(Request $request, int $default): int
    {
        $meses = (int) $request->query('meses', (string) $default);

        return in_array($meses, EstadisticasComunidad::MESES, true) ? $meses : $default;
    }
}
