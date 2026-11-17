<?php

namespace App\Http\Controllers\Api\V1;

use App\Http\Controllers\Controller;
use App\Legal\Legales;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Validation\Rule;

/** Aceptar el aviso de privacidad (y el acuerdo del comité, si es administrador) desde el escritorio. */
class LegalController extends Controller
{
    public function __construct(private readonly Legales $legales) {}

    /** POST /api/v1/legal/aceptar {documentos: ["aviso_privacidad", "acuerdo_encargo"]} */
    public function aceptar(Request $request): JsonResponse
    {
        $data = $request->validate([
            'documentos' => ['required', 'array', 'min:1', 'max:2'],
            'documentos.*' => ['string', Rule::in([Legales::AVISO, Legales::ACUERDO])],
        ], ['documentos.required' => 'Marca las casillas para aceptar.']);

        $pendientes = $this->legales->aceptarUsuario(
            $request->user(), array_values(array_unique($data['documentos'])), 'escritorio', $request->ip(), $request->userAgent());

        return ApiResponse::ok(['legal_pendiente' => $pendientes]);
    }
}
