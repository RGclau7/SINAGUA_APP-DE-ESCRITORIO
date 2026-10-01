<?php

namespace App\Http\Middleware;

use App\Exceptions\ApiException;
use Closure;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

/**
 * RBAC por ruta: `->middleware('perm:usuarios.gestionar')`. Va después de `community`,
 * así el permiso siempre se ejerce dentro de la comunidad del usuario.
 */
class EnsurePermission
{
    public function handle(Request $request, Closure $next, string $permission): Response
    {
        if (! $request->user()?->can($permission)) {
            throw new ApiException('forbidden', 'No tiene permiso para esta acción.', 403);
        }

        return $next($request);
    }
}
