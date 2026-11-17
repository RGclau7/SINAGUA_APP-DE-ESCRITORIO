<?php

namespace App\Legal;

use App\Models\AceptacionLegal;
use App\Models\Familia;
use App\Models\Roles;
use App\Models\User;
use App\Tenancy\CurrentCommunity;

/**
 * Qué documentos legales le faltan aceptar a cada quien, y el registro de su aceptación.
 *
 * - Aviso de privacidad: todas las personas con cuenta y todas las familias.
 * - Acuerdo de uso y encargo de datos: el administrador de cada comunidad (a nombre del comité).
 * - El superadministrador no acepta nada: es quien opera SINAGUA y emite los avisos.
 *
 * Se pide una sola vez por cuenta (la primera vez que entra). La versión aceptada queda
 * guardada como constancia, pero un texto nuevo no se vuelve a pedir.
 */
class Legales
{
    public const AVISO = 'aviso_privacidad';

    public const ACUERDO = 'acuerdo_encargo';

    public const MEDIOS = ['escritorio', 'movil', 'web'];

    public function __construct(private readonly CurrentCommunity $context) {}

    public static function version(string $documento): string
    {
        return (string) config("legal.versiones.{$documento}");
    }

    /** @return list<string> */
    public function requeridosUsuario(User $user): array
    {
        if ($user->isSuperAdmin()) {
            return [];
        }

        return $user->hasRole(Roles::ADMIN) ? [self::AVISO, self::ACUERDO] : [self::AVISO];
    }

    /** @return list<string> */
    public function pendientesUsuario(User $user): array
    {
        return $this->pendientes($this->requeridosUsuario($user), 'user_id', $user->id);
    }

    /** @return list<string> */
    public function pendientesFamilia(Familia $familia): array
    {
        return $this->pendientes([self::AVISO], 'familia_id', $familia->id);
    }

    /**
     * Registra la aceptación de los documentos que la persona debe aceptar. Lo que no le toca
     * se ignora (nadie puede "aceptar" el acuerdo del comité si no es administrador).
     *
     * @param  list<string>  $documentos
     * @return list<string> los que siguen pendientes
     */
    public function aceptarUsuario(User $user, array $documentos, string $medio, ?string $ip, ?string $agente): array
    {
        $validos = array_values(array_intersect($this->pendientesUsuario($user), $documentos));
        foreach ($validos as $doc) {
            $this->guardar(['user_id' => $user->id, 'community_id' => $user->community_id], $doc, $medio, $ip, $agente);
        }

        return $this->pendientesUsuario($user);
    }

    /** @return list<string> los que siguen pendientes */
    public function aceptarFamilia(Familia $familia, string $medio, ?string $ip, ?string $agente): array
    {
        if ($this->pendientesFamilia($familia) !== []) {
            $this->guardar(['familia_id' => $familia->id, 'community_id' => $familia->community_id], self::AVISO, $medio, $ip, $agente);
        }

        return $this->pendientesFamilia($familia);
    }

    /** @param  list<string>  $requeridos */
    private function pendientes(array $requeridos, string $columna, string $id): array
    {
        if ($requeridos === []) {
            return [];
        }
        $aceptados = $this->context->runAsSystem(fn () => AceptacionLegal::query()
            ->where($columna, $id)
            ->whereIn('documento', $requeridos)
            ->distinct()
            ->pluck('documento')
            ->all());

        return array_values(array_diff($requeridos, $aceptados));
    }

    private function guardar(array $quien, string $documento, string $medio, ?string $ip, ?string $agente): void
    {
        $this->context->runAsSystem(fn () => AceptacionLegal::create($quien + [
            'documento' => $documento,
            'version' => self::version($documento),
            'medio' => in_array($medio, self::MEDIOS, true) ? $medio : 'web',
            'ip' => $ip,
            'user_agent' => $agente === null ? null : mb_substr($agente, 0, 255),
        ]));
    }
}
