<?php

namespace App\Http\Middleware;

use App\FamiliaApp\FamiliaAuth;
use App\Models\FamiliaSession;
use App\Tenancy\CurrentCommunity;
use Closure;
use Illuminate\Auth\AuthenticationException;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

/**
 * Rutas de la app móvil de las familias: exige el token que dio /app/entrar y fija la
 * comunidad de esa familia para el resto de la petición.
 */
class EnsureFamiliaSession
{
    public function __construct(
        private readonly FamiliaAuth $auth,
        private readonly CurrentCommunity $context,
    ) {}

    public function handle(Request $request, Closure $next): Response
    {
        $session = $this->auth->sessionForToken($request->bearerToken());
        if ($session === null) {
            throw new AuthenticationException;
        }

        $request->attributes->set(FamiliaSession::class, $session);

        $previous = $this->context->id();
        $this->context->set($session->familia->community_id);

        try {
            return $next($request);
        } finally {
            $this->context->set($previous);
        }
    }
}
