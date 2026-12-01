<?php

namespace App\Models;

/**
 * Permisos de cada superadministrador. Ver la lista de comunidades y su detalle siempre se puede;
 * lo demás se da o se quita por persona al darla de alta o al editarla. Un superadministrador sin
 * lista (null) tiene todos: así quedan los que ya existían y el que se crea desde la consola.
 */
final class SuperPermisos
{
    public const COMUNIDADES_ALTA = 'comunidades.alta';

    public const COMUNIDADES_ADMINISTRADOR = 'comunidades.administrador';

    public const COMUNIDADES_ACTIVAR = 'comunidades.activar';

    public const ESTADISTICAS = 'estadisticas';

    public const SUPERADMINS = 'superadmins';

    public const BITACORA = 'bitacora';

    /** @var array<string, string> permiso => cómo se le explica a la persona */
    public const ETIQUETAS = [
        self::COMUNIDADES_ALTA => 'Dar de alta comunidades',
        self::COMUNIDADES_ADMINISTRADOR => 'Cambiar al administrador de una comunidad e invitar a su gente',
        self::COMUNIDADES_ACTIVAR => 'Activar y desactivar comunidades',
        self::ESTADISTICAS => 'Ver estadísticas y comparar comunidades',
        self::SUPERADMINS => 'Agregar superadministradores y editar sus datos y permisos',
        self::BITACORA => 'Ver la bitácora de superadministradores',
    ];

    /** @return list<string> */
    public static function todos(): array
    {
        return array_keys(self::ETIQUETAS);
    }

    /** @return list<string> los que tiene de verdad esta persona */
    public static function de(User $user): array
    {
        if (! $user->isSuperAdmin()) {
            return [];
        }
        $lista = $user->super_permisos;

        return $lista === null ? self::todos() : array_values(array_intersect(self::todos(), $lista));
    }

    public static function tiene(User $user, string $permiso): bool
    {
        return in_array($permiso, self::de($user), true);
    }
}
