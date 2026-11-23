<?php

namespace App\Http\Controllers\Api\V1;

use App\Http\Controllers\Controller;
use App\Support\ApiResponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Storage;
use Symfony\Component\HttpFoundation\Response;

/**
 * Mi perfil: los datos de la cuenta y la foto que la persona subió al activarla. Solo lectura;
 * los datos los corrige quien la dio de alta.
 */
class PerfilController extends Controller
{
    private const MIMES = ['jpg' => 'image/jpeg', 'jpeg' => 'image/jpeg', 'png' => 'image/png', 'webp' => 'image/webp'];

    public function show(Request $request): JsonResponse
    {
        $user = $request->user();

        return ApiResponse::ok([
            'name' => $user->name,
            'given_names' => $user->given_names,
            'paternal_surname' => $user->paternal_surname,
            'maternal_surname' => $user->maternal_surname,
            'email' => $user->email,
            'phone' => $user->phone,
            'address' => $user->address,
            'role' => $user->panel(),
            'community' => $user->community?->name,
            'activated_at' => $user->activated_at?->toIso8601String(),
            'last_login_at' => $user->last_login_at?->toIso8601String(),
            'tiene_foto' => $this->tieneFoto($user->photo_path),
        ]);
    }

    public function foto(Request $request): Response
    {
        $path = $request->user()->photo_path;
        if (! $this->tieneFoto($path)) {
            return ApiResponse::error('not_found', 'Esta cuenta no tiene foto.', 404);
        }

        $ext = strtolower(pathinfo($path, PATHINFO_EXTENSION));

        return Storage::disk(config('sinagua.fotos_disk'))->response($path, null, [
            'Content-Type' => self::MIMES[$ext] ?? 'application/octet-stream',
            'Cache-Control' => 'private, no-store',
            'Content-Security-Policy' => "default-src 'none'",
        ]);
    }

    private function tieneFoto(?string $path): bool
    {
        return $path !== null && Storage::disk(config('sinagua.fotos_disk'))->exists($path);
    }
}
