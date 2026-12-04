<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;

/** Token de Expo Push de un teléfono, ligado a su sesión de la app (ver App\Avisos\AvisosApp). */
class PushToken extends Model
{
    use HasUuids;

    protected $fillable = ['familia_session_id', 'token'];

    public function session(): BelongsTo
    {
        return $this->belongsTo(FamiliaSession::class, 'familia_session_id');
    }
}
