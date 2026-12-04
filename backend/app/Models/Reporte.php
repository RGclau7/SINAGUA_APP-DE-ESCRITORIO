<?php

namespace App\Models;

use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Builder;
use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;
use Illuminate\Database\Eloquent\Relations\HasMany;

/**
 * Queja, falla o sugerencia que una familia manda desde la app móvil; la contesta el
 * administrador o el cobrador de esa vivienda.
 */
class Reporte extends Model
{
    use BelongsToCommunity, HasUuids;

    public const TIPOS = ['fuga' => 'Fuga de agua', 'presion' => 'Falta de presión', 'atencion' => 'Mala atención', 'sugerencia' => 'Sugerencia', 'otro' => 'Otra cosa'];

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

    /**
     * Agrega el último mensaje de la conversación (ultimo_texto, ultimo_autor, ultimo_at) para la
     * lista de reportes. Con subconsultas: PostgreSQL no tiene MAX() para uuid (latestOfMany falla).
     */
    public function scopeConUltimoMensaje(Builder $query): void
    {
        $ultimo = fn (string $columna) => ReporteMensaje::query()->select($columna)
            ->whereColumn('reporte_mensajes.reporte_id', 'reportes.id')
            ->orderByDesc('created_at')->orderByDesc('id')->limit(1);

        $query->addSelect([
            'ultimo_texto' => $ultimo('texto'),
            'ultimo_autor' => $ultimo('autor'),
            'ultimo_at' => $ultimo('created_at'),
            'ultimo_user' => $ultimo('user_id'),
        ]);
    }

    /** Canal privado de tiempo real donde llegan los mensajes de este reporte. */
    public function canal(): string
    {
        return 'private-reporte.'.$this->id;
    }
}
