<?php

namespace App\Models;

use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Attributes\Fillable;
use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;
use Illuminate\Database\Eloquent\Relations\HasMany;

/**
 * Familia que vive en una vivienda; a ella se le cobra la cuota (M5).
 * head_id es el titular: el habitante que responde por la cuota.
 * email es el correo de la familia: ahí le llega su PIN para la app móvil (ver FamilyPins).
 */
#[Fillable(['name'])]
class Familia extends Model
{
    use BelongsToCommunity, HasUuids;

    protected $attributes = ['is_active' => true];

    /** La huella del PIN nunca sale del servidor. */
    protected $hidden = ['pin_lookup'];

    protected function casts(): array
    {
        return [
            'is_active' => 'boolean',
            'deactivated_at' => 'datetime',
            'pin_sent_at' => 'datetime',
            'cuota_especial_cents' => 'integer',
        ];
    }

    public function vivienda(): BelongsTo
    {
        return $this->belongsTo(Vivienda::class);
    }

    public function head(): BelongsTo
    {
        return $this->belongsTo(Habitante::class, 'head_id');
    }

    public function habitantes(): HasMany
    {
        return $this->hasMany(Habitante::class);
    }
}
