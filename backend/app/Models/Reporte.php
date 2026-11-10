<?php

namespace App\Models;

use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;
use Illuminate\Database\Eloquent\Relations\HasMany;
use Illuminate\Database\Eloquent\Relations\HasOne;

/**
 * Queja, falla o sugerencia que una familia manda desde la app móvil; la contesta el
 * administrador o el cobrador de esa vivienda.
 */
class Reporte extends Model
{
    use BelongsToCommunity, HasUuids;

    public const TIPOS = ['fuga' => 'Fuga de agua', 'presion' => 'Falta de presión', 'atencion' => 'Mala atención', 'sugerencia' => 'Sugerencia'];

    public const ESTADOS = ['recibido', 'en_revision', 'resuelto'];

    protected $hidden = ['foto_path'];

    protected function casts(): array
    {
        return [
            'latitud' => 'float',
            'longitud' => 'float',
            'respondido_at' => 'datetime',
        ];
    }

    public function familia(): BelongsTo
    {
        return $this->belongsTo(Familia::class);
    }

    public function vivienda(): BelongsTo
    {
        return $this->belongsTo(Vivienda::class);
    }

    public function respondidoPor(): BelongsTo
    {
        return $this->belongsTo(User::class, 'respondido_por');
    }

    public function mensajes(): HasMany
    {
        return $this->hasMany(ReporteMensaje::class)->orderBy('created_at');
    }

    public function ultimoMensaje(): HasOne
    {
        return $this->hasOne(ReporteMensaje::class)->latestOfMany('created_at');
    }

    /** Canal privado de tiempo real donde llegan los mensajes de este reporte. */
    public function canal(): string
    {
        return 'private-reporte.'.$this->id;
    }
}
