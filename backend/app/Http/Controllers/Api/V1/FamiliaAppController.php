<?php

namespace App\Http\Controllers\Api\V1;

use App\FamiliaApp\FamiliaAuth;
use App\Http\Controllers\Controller;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;

/**
 * App móvil de las familias.
 */
class FamiliaAppController extends Controller
{
    public function __construct(private readonly FamiliaAuth $auth) {}

    /**
     * POST /api/v1/app/entrar {pin} — la familia entra solo con su PIN.
     */
    public function entrar(Request $request): JsonResponse
    {
        $data = $request->validate([
            'pin' => ['required', 'string', 'max:20'],
        ]);

        [$familia, $token, $session] = $this->auth->login($data['pin'], $request->ip(), $request->userAgent());

        return ApiResponse::ok([
            'token' => $token,
            'token_type' => 'Bearer',
            'expires_at' => $session->expires_at->toIso8601String(),
            'familia' => $this->present($familia),
        ]);
    }

    /**
     * GET /api/v1/app/yo — datos de la familia de la sesión.
     */
    public function yo(Request $request): JsonResponse
    {
        return ApiResponse::ok($this->present($this->session($request)->familia));
    }

    /**
     * POST /api/v1/app/salir — cierra la sesión de este teléfono.
     */
    public function salir(Request $request): JsonResponse
    {
        $this->session($request)->revoke();

        return ApiResponse::ok(['logged_out' => true]);
    }

    private function session(Request $request): FamiliaSession
    {
        return $request->attributes->get(FamiliaSession::class);
    }

    private function present(Familia $familia): array
    {
        $familia->loadMissing(['community', 'vivienda', 'head']);
        $head = $familia->head;

        return [
            'id' => $familia->id,
            'name' => $familia->name,
            'email' => $familia->email,
            'titular' => $head === null ? null : trim(implode(' ', array_filter([
                $head->given_names, $head->paternal_surname, $head->maternal_surname,
            ]))),
            'address' => $familia->vivienda?->label(),
            'community' => [
                'id' => $familia->community->id,
                'name' => $familia->community->name,
            ],
        ];
    }
}
