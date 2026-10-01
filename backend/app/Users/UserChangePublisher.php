<?php

namespace App\Users;

use App\Models\SyncChange;
use App\Models\User;

/**
 * Publica en el feed de sincronización los cambios de usuarios hechos fuera de /sync/push
 * (API REST, alta de comunidad), para que los equipos de la comunidad los descarguen.
 */
class UserChangePublisher
{
    public const ENTITY = 'usuarios';

    public function publish(User $user, string $op): void
    {
        (new SyncChange)->forceFill([
            'community_id' => $user->community_id,
            'entity' => self::ENTITY,
            'entity_id' => $user->id,
            'op' => $op,
            'payload' => UserService::present($user->fresh()),
            'created_at' => now(),
        ])->save();
    }
}
