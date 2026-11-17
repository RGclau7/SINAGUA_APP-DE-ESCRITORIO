<?php

namespace App\Http\Controllers\Api\V1;

use App\Comunidad\AjustesService;
use App\Http\Controllers\Controller;
use App\Publico\PaginaWeb;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;

/**
 * Ajustes de cobro de la comunidad: los ve cualquier usuario de la comunidad; los cambia el administrador.
 */
class AjustesController extends Controller
{
    public function __construct(private readonly AjustesService $ajustes, private readonly PaginaWeb $web) {}

    public function show(): JsonResponse
    {
        return ApiResponse::ok(AjustesService::present($this->ajustes->current()));
    }

    public function update(Request $request): JsonResponse
    {
        return ApiResponse::ok(AjustesService::present($this->ajustes->update($request->user(), $request->all())));
    }

    /** Foto de portada de la comunidad en la página web (JPG, PNG o WebP, hasta 2 MB). */
    public function subirFoto(Request $request): JsonResponse
    {
        $request->validate(['foto' => ['required', 'file']], ['foto.required' => 'Elija una foto.', 'foto.file' => 'Elija una foto.']);

        return ApiResponse::ok(AjustesService::present($this->web->guardarFoto($request->user(), $this->ajustes->current(), $request->file('foto'))));
    }

    /** Quitar la foto: la página web vuelve a mostrar el color con las iniciales. */
    public function quitarFoto(Request $request): JsonResponse
    {
        return ApiResponse::ok(AjustesService::present($this->web->quitarFoto($request->user(), $this->ajustes->current())));
    }
}
