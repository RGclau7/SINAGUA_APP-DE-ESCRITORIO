<?php

namespace App\Http\Middleware;

use App\Exceptions\ApiException;
use App\Models\SuperPermisos;
use Closure;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

/** Permiso de un superadministrador por ruta: `->middleware('superperm:comunidades.alta')`. */
class EnsureSuperPermission
{
    public function handle(Request $request, Closure $next, string $permiso): Response
    {
        $user = $request->user();
        if ($user === null || ! SuperPermisos::tiene($user, $permiso)) {
            throw new ApiException('forbidden', 'Su cuenta no tiene permiso para esto: '.mb_strtolower(SuperPermisos::ETIQUETAS[$permiso] ?? $permiso).'. Pídaselo a otro superadministrador.', 403);
        }

        return $next($request);
    }
}
