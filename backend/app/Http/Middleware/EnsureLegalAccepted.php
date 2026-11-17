<?php

namespace App\Http\Middleware;

use App\Exceptions\ApiException;
use App\Legal\Legales;
use App\Models\FamiliaSession;
use Closure;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

/**
 * Hasta que la persona acepte el aviso de privacidad (y el administrador, el acuerdo del comité),
 * la API no entrega ni recibe datos. Lo exige el servidor, no solo las apps.
 * Va después de auth:api o de app, para saber quién es.
 */
class EnsureLegalAccepted
{
    public function __construct(private readonly Legales $legales) {}

    public function handle(Request $request, Closure $next): Response
    {
        if (! config('legal.exigir')) {
            return $next($request);
        }

        $session = $request->attributes->get(FamiliaSession::class);
        $pendientes = match (true) {
            $session instanceof FamiliaSession && $session->familia !== null => $this->legales->pendientesFamilia($session->familia),
            // En el teléfono el personal solo acepta el aviso (el acuerdo se acepta en el escritorio).
            $session instanceof FamiliaSession => array_values(array_intersect($this->legales->pendientesUsuario($session->user), [Legales::AVISO])),
            $request->user() !== null => $this->legales->pendientesUsuario($request->user()),
            default => [],
        };

        if ($pendientes !== []) {
            throw new ApiException('legal_pendiente', 'Para continuar, acepta el aviso de privacidad.', 403, ['legal_pendiente' => $pendientes]);
        }

        return $next($request);
    }
}
