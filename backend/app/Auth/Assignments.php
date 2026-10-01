<?php

namespace App\Auth;

use App\Models\User;

/**
 * Viviendas asignadas a un cobrador. La implementación real llega en M6 (asignaciones con
 * vigencia); mientras tanto ningún cobrador tiene viviendas asignadas.
 */
interface Assignments
{
    public function isAssigned(User $cobrador, string $viviendaId): bool;

    public function countAssigned(User $cobrador): int;
}
