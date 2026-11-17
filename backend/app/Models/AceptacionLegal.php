<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;

/** Constancia de aceptación de un documento legal (ver App\Legal\Legales). */
class AceptacionLegal extends Model
{
    use HasUuids;

    public const UPDATED_AT = null;

    protected $table = 'aceptaciones_legales';

    protected $fillable = ['community_id', 'user_id', 'familia_id', 'documento', 'version', 'medio', 'ip', 'user_agent'];
}
