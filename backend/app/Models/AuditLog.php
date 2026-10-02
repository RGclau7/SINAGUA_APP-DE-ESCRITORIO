<?php

namespace App\Models;

use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Attributes\Fillable;
use Illuminate\Database\Eloquent\Model;
use LogicException;

#[Fillable(['user_id', 'device_id', 'action', 'entity', 'entity_id', 'data', 'created_at'])]
class AuditLog extends Model
{
    use BelongsToCommunity;

    public const UPDATED_AT = null;

    protected function casts(): array
    {
        return [
            'data' => 'array',
            'created_at' => 'datetime',
        ];
    }

    public function communityIsOptional(): bool
    {
        return true;
    }

    protected static function booted(): void
    {
        static::updating(fn () => throw new LogicException('La bitácora es inmutable.'));
        static::deleting(fn () => throw new LogicException('La bitácora es inmutable.'));
    }

    /**
     * La comunidad se toma del contexto actual. Solo en modo sistema (superadministrador)
     * puede indicarse community_id explícitamente.
     */
    public static function record(string $action, array $attributes = []): self
    {
        $log = (new static)->forceFill(['action' => $action, 'created_at' => now(), ...$attributes]);
        $log->save();

        return $log;
    }
}
