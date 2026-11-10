<?php

namespace App\Models;

use App\Movements\Voidable;
use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;
use Illuminate\Database\Eloquent\Relations\HasMany;

/**
 * Dinero que un cobrador entrega al encargado (M10): los recibos que incluye, lo que se
 * esperaba y lo que se contó. Movimiento: solo se anula con motivo.
 */
class Entrega extends Model
{
    use BelongsToCommunity, HasUuids, Voidable;

    public const ENTITY = 'entregas';

    protected function casts(): array
    {
        return [
            'expected_cents' => 'integer',
            'gastos_cents' => 'integer',
            'received_cents' => 'integer',
            'received_at' => 'datetime',
            'voided_at' => 'datetime',
        ];
    }

    public function movementEntity(): string
    {
        return self::ENTITY;
    }

    /** Lo que debía entregar en efectivo: lo cobrado menos sus gastos, nunca menos de cero. */
    public function cashExpectedCents(): int
    {
        return max(0, $this->expected_cents);
    }

    /** Lo contado menos lo que debía entregar (negativo = faltó dinero). */
    public function differenceCents(): int
    {
        return $this->received_cents - $this->cashExpectedCents();
    }

    public function detalles(): HasMany
    {
        return $this->hasMany(EntregaPago::class);
    }

    public function gastos(): HasMany
    {
        return $this->hasMany(EntregaGasto::class);
    }

    public function cobrador(): BelongsTo
    {
        return $this->belongsTo(User::class, 'cobrador_id');
    }

    public function receptor(): BelongsTo
    {
        return $this->belongsTo(User::class, 'received_by');
    }
}
