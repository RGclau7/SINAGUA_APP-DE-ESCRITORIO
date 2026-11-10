<?php

namespace App\Http\Middleware;

use App\FamiliaApp\FamiliaAuth;
use App\Models\FamiliaSession;
use App\Tenancy\CurrentCommunity;
use Closure;
use Illuminate\Auth\Access\AuthorizationException;
use Illuminate\Auth\AuthenticationException;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

/**
 * Rutas de la app móvil: exige el token que dio /app/entrar y fija la comunidad de quien entró.
 * Con un parámetro limita la ruta a familias (app:familia) o al personal (app:personal).
 */
class EnsureAppSession
{
    public function __construct(
        private readonly FamiliaAuth $auth,
        private readonly CurrentCommunity $context,
    ) {}

    public function handle(Request $request, Closure $next, ?string $tipo = null): Response
    {
        $session = $this->auth->sessionForToken($request->bearerToken());
        if ($session === null) {
            throw new AuthenticationException;
        }

        $esFamilia = $session->familia_id !== null;
        if ($tipo === FamiliaAuth::FAMILIA && ! $esFamilia || $tipo === FamiliaAuth::PERSONAL && $esFamilia) {
            throw new AuthorizationException;
        }

        $request->attributes->set(FamiliaSession::class, $session);

        $previous = $this->context->id();
        $this->context->set($esFamilia ? $session->familia->community_id : $session->user->community_id);

        try {
            return $next($request);
        } finally {
            $this->context->set($previous);
        }
    }
}
