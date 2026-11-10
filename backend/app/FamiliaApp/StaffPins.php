<?php

namespace App\FamiliaApp;

use App\Mail\StaffPinMail;
use App\Models\AuditLog;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Models\Roles;
use App\Models\User;
use App\Padron\FamilyPins;
use App\Tenancy\CurrentCommunity;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Mail;
use RuntimeException;
use Throwable;

/**
 * PIN de la app móvil para el administrador y el cobrador.
 *
 * - 6 números; ninguna familia ni otro usuario tiene el mismo, así el PIN basta para saber quién es.
 * - Solo se guarda su huella HMAC (users.app_pin_lookup).
 * - Llega por correo al activar la cuenta, o cuando la persona lo pide desde la app.
 * - Con ese PIN, la app solo deja ver y contestar reportes (nada de dinero ni usuarios).
 */
class StaffPins
{
    private const MAX_TRIES = 50;

    public function __construct(private readonly CurrentCommunity $context) {}

    /** ¿Esta persona puede usar la app móvil del personal? */
    public static function eligible(User $user): bool
    {
        return $user->community_id !== null && $user->is_active && $user->activated_at !== null
            && $user->hasAnyRole([Roles::ADMIN, Roles::COBRADOR]);
    }

    /** Genera un PIN nuevo y lo envía a su correo. Cierra las sesiones de la app abiertas con el anterior. */
    public function issue(User $user): void
    {
        if (! self::eligible($user)) {
            return;
        }

        $pin = $this->uniquePin();
        $this->context->runAsSystem(function () use ($user, $pin) {
            User::withoutTimestamps(fn () => $user->forceFill(['app_pin_lookup' => self::lookup($pin), 'app_pin_sent_at' => null])->save());
            FamiliaSession::where('user_id', $user->id)->whereNull('revoked_at')->update(['revoked_at' => now()]);

            AuditLog::record('user.app_pin_issued', [
                'community_id' => $user->community_id,
                'user_id' => $user->id,
                'entity' => 'users',
                'entity_id' => $user->id,
                'data' => ['name' => $user->name],
            ]);
        });

        $userId = $user->id;
        DB::afterCommit(fn () => $this->send($userId, $pin));
    }

    /** Quién es del personal con ese PIN (null si no coincide o ya no puede entrar). */
    public function findByPin(string $pin): ?User
    {
        $user = $this->context->runAsSystem(fn () => User::with('community')->where('app_pin_lookup', self::lookup($pin))->first());

        return $user !== null && self::eligible($user) ? $user : null;
    }

    public static function lookup(string $pin): string
    {
        return hash_hmac('sha256', 'personal-pin:'.$pin, (string) config('app.key'));
    }

    /** ¿Ese PIN ya lo tiene alguna familia o alguien del personal? */
    public function taken(string $pin): bool
    {
        return $this->context->runAsSystem(fn () => Familia::where('pin_lookup', FamilyPins::lookup($pin))->exists()
            || User::where('app_pin_lookup', self::lookup($pin))->exists());
    }

    private function uniquePin(): string
    {
        for ($i = 0; $i < self::MAX_TRIES; $i++) {
            $pin = str_pad((string) random_int(0, 999999), 6, '0', STR_PAD_LEFT);
            if (! $this->taken($pin)) {
                return $pin;
            }
        }

        throw new RuntimeException('No se encontró un PIN libre.');
    }

    private function send(string $userId, string $pin): void
    {
        $user = $this->context->runAsSystem(fn () => User::with('community')->find($userId));
        if ($user === null) {
            return;
        }

        try {
            Mail::to($user->email)->send(new StaffPinMail($user->name, $pin, $user->community?->name ?? 'tu comunidad'));
        } catch (Throwable $e) {
            report($e);

            return;
        }

        $this->context->runAsSystem(fn () => User::whereKey($userId)->where('app_pin_lookup', self::lookup($pin))
            ->toBase()->update(['app_pin_sent_at' => now()]));
    }
}
