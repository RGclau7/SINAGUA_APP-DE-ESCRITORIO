<?php

namespace App\Models;

use Illuminate\Database\Eloquent\Concerns\HasUuids;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\BelongsTo;
use Illuminate\Support\Carbon;

/**
 * Sesión de la app móvil: de una familia (familia_id) o de un administrador o cobrador
 * (user_id). Ver App\FamiliaApp\FamiliaAuth.
 *
 * @property string $id
 * @property string $familia_id
 * @property Carbon|null $last_used_at
 * @property Carbon $expires_at
 * @property Carbon|null $revoked_at
 */
class FamiliaSession extends Model
{
    use HasUuids;

    /** Cada cuántos segundos, como máximo, se guarda last_used_at. */
    public const TOUCH_EVERY_SECONDS = 60;

    protected $fillable = ['familia_id', 'user_id', 'token_hash', 'ip', 'user_agent', 'last_used_at', 'expires_at'];

    protected $hidden = ['token_hash'];

    protected function casts(): array
    {
        return [
            'last_used_at' => 'datetime',
            'expires_at' => 'datetime',
            'revoked_at' => 'datetime',
        ];
    }

    public function familia(): BelongsTo
    {
        return $this->belongsTo(Familia::class);
    }

    public function user(): BelongsTo
    {
        return $this->belongsTo(User::class);
    }

    public function isUsable(): bool
    {
        return $this->revoked_at === null && $this->expires_at->isFuture();
    }

    public function revoke(): void
    {
        if ($this->revoked_at === null) {
            $this->forceFill(['revoked_at' => now()])->save();
        }
    }
}
