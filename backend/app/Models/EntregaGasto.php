<?php

namespace App\Models;

use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;
use LogicException;

/**
 * Un gasto del cobrador descontado en una entrega. No se modifica ni se borra: si la entrega está mal,
 * se anula la entrega.
 */
class EntregaGasto extends Model
{
    use BelongsToCommunity, HasUuids;

    protected $table = 'entrega_gastos';

    protected static function booted(): void
    {
        static::updating(fn () => throw new LogicException('El detalle de una entrega no se modifica.'));
        static::deleting(fn () => throw new LogicException('El detalle de una entrega no se borra.'));
    }

    public function gasto(): BelongsTo
    {
        return $this->belongsTo(Gasto::class);
    }
}
