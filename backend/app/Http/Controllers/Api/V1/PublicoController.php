<?php

namespace App\Http\Controllers\Api\V1;

use App\Http\Controllers\Controller;
use App\Publico\PaginaWeb;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Support\Facades\Storage;
use Symfony\Component\HttpFoundation\Response;

/**
 * API pública de solo lectura para la página web: sin sesión, con límite de peticiones y solo
 * con totales de las comunidades que decidieron publicar.
 */
class PublicoController extends Controller
{
    public function __construct(private readonly PaginaWeb $web) {}

    public function comunidades(): JsonResponse
    {
        return ApiResponse::ok($this->web->comunidades())
            ->header('Cache-Control', 'public, max-age=300');
    }

    public function foto(string $slug): Response
    {
        $community = $this->web->fotoDe($slug);
        if ($community === null || ! Storage::disk(PaginaWeb::disk())->exists($community->foto_path)) {
            return ApiResponse::error('not_found', 'Esta comunidad no tiene foto publicada.', 404);
        }

        return Storage::disk(PaginaWeb::disk())->response($community->foto_path, null, [
            'Content-Type' => $community->foto_mime,
            'Cache-Control' => 'public, max-age=86400',
            'Content-Security-Policy' => "default-src 'none'",
            'Cross-Origin-Resource-Policy' => 'cross-origin',
        ]);
    }
}
