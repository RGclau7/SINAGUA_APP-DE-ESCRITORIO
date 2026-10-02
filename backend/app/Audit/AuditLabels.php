<?php

namespace App\Audit;

/**
 * Textos en español de cada acción de la bitácora y su tipo para filtrar (CDU24).
 */
final class AuditLabels
{
    /** acción => [texto, tipo] */
    private const ACTIONS = [
        'auth.login' => ['Inició sesión', 'acceso'],
        'auth.logout' => ['Cerró sesión', 'acceso'],
        'auth.failed' => ['Intento de acceso fallido', 'acceso'],
        'auth.locked' => ['Cuenta bloqueada por intentos fallidos', 'acceso'],
        'auth.rejected_inactive' => ['Intento de acceso de cuenta desactivada', 'acceso'],
        'user.created' => ['Registró un usuario', 'usuarios'],
        'user.updated' => ['Modificó un usuario', 'usuarios'],
        'user.activated' => ['Activó un usuario', 'usuarios'],
        'user.deactivated' => ['Desactivó un usuario', 'usuarios'],
        'device.registered' => ['Registró un equipo', 'equipos'],
        'community.created' => ['Registró la comunidad', 'comunidad'],
        'sync.accepted' => ['Sincronizó un cambio', 'sincronización'],
        'sync.rejected' => ['El servidor rechazó un cambio', 'sincronización'],
        'movement.voided' => ['Anuló un movimiento', 'anulaciones'],
    ];

    public const CATEGORIES = ['acceso', 'usuarios', 'equipos', 'comunidad', 'sincronización', 'anulaciones'];

    public static function label(string $action): string
    {
        return self::ACTIONS[$action][0] ?? $action;
    }

    public static function category(string $action): string
    {
        return self::ACTIONS[$action][1] ?? 'otros';
    }

    /** @return list<string> acciones de un tipo */
    public static function actionsIn(string $category): array
    {
        return array_keys(array_filter(self::ACTIONS, fn ($a) => $a[1] === $category));
    }
}
