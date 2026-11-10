<?php

namespace App\Models;

use App\Tenancy\BelongsToCommunity;
use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;

/**
 * Un mensaje de la conversación de un reporte: lo escribe la familia o alguien del comité.
 */
class ReporteMensaje extends Model
{
    use BelongsToCommunity, HasUuids;

    public const FAMILIA = 'familia';

    public const PERSONAL = 'personal';

    public const UPDATED_AT = null;

    protected $table = 'reporte_mensajes';

    protected $fillable = ['community_id', 'reporte_id', 'autor', 'user_id', 'texto'];

    public function reporte(): BelongsTo
    {
        return $this->belongsTo(Reporte::class);
    }

    public function user(): BelongsTo
    {
        return $this->belongsTo(User::class);
    }
}
