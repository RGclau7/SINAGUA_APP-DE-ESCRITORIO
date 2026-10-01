<?php

namespace App\Auth;

use App\Models\User;

class NoAssignments implements Assignments
{
    public function isAssigned(User $cobrador, string $viviendaId): bool
    {
        return false;
    }

    public function countAssigned(User $cobrador): int
    {
        return 0;
    }
}
