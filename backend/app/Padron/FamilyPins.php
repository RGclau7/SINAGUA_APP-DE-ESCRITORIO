<?php

namespace App\Padron;

use App\FamiliaApp\StaffPins;
use App\Mail\FamilyPinMail;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Models\User;
use App\Tenancy\CurrentCommunity;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Mail;
use RuntimeException;
use Throwable;

/**
 * PIN de cada familia para entrar en la app móvil (ver App\FamiliaApp\FamiliaAuth).
 *
 * - Son 6 números y ninguna otra familia, de ninguna comunidad, tiene el mismo.
 * - Nunca se guarda el PIN: solo su huella HMAC (pin_lookup), que es única.
 * - Se envía por correo cuando la familia queda registrada (o cambia de correo, o el
 *   administrador lo pide de nuevo). Un PIN nuevo reemplaza al anterior.
 * - El correo sale cuando la operación ya quedó guardada; si el envío falla, la familia queda
 *   registrada igual, sin pin_sent_at, y el administrador puede reenviarlo.
 */
class FamilyPins
{
    private const MAX_TRIES = 50;

    public function __construct(
        private readonly CurrentCommunity $context,
        private readonly PadronPublisher $publisher,
    ) {}

    /**
     * Genera un PIN nuevo para la familia y lo envía a su correo. Sin $actor, lo pidió la
     * propia familia desde la app ("¿No encuentras tu PIN?").
     */
    public function issue(?User $actor, Familia $familia, bool $resend = false): void
    {
        if (blank($familia->email)) {
            return;
        }

        $pin = $this->uniquePin();
        $familia->forceFill(['pin_lookup' => self::lookup($pin), 'pin_sent_at' => null])->save();
        // Con un PIN nuevo, los teléfonos que entraron con el anterior tienen que volver a entrar.
        FamiliaSession::where('familia_id', $familia->id)->whereNull('revoked_at')->update(['revoked_at' => now()]);

        AuditLog::record($resend ? 'familia.pin_resent' : 'familia.pin_issued', [
            'community_id' => $familia->community_id,
            'user_id' => $actor?->id,
            'entity' => PadronService::FAMILIAS,
            'entity_id' => $familia->id,
            'data' => ['name' => $familia->name, 'email' => $familia->email],
        ]);

        $familiaId = $familia->id;
        $email = $familia->email;
        $name = $familia->name;
        $communityId = $familia->community_id;
        DB::afterCommit(fn () => $this->send($familiaId, $email, $name, $communityId, $pin));
    }

    /**
     * La familia que entra en la app móvil con su correo y PIN (null si no coinciden o está de baja).
     * Para la app móvil; el límite de intentos lo pone la ruta que la use.
     */
    public function authenticate(string $email, string $pin): ?Familia
    {
        $pin = preg_replace('/\D/', '', $pin);
        if (strlen($pin) !== 6) {
            return null;
        }

        $familia = $this->context->runAsSystem(fn () => Familia::where('pin_lookup', self::lookup($pin))->first());

        return $familia !== null && $familia->is_active && hash_equals((string) $familia->email, self::normalizeEmail($email))
            ? $familia : null;
    }

    public static function lookup(string $pin): string
    {
        return hash_hmac('sha256', 'familia-pin:'.$pin, (string) config('app.key'));
    }

    public static function normalizeEmail(?string $email): ?string
    {
        $email = mb_strtolower(trim((string) $email));

        return $email === '' ? null : $email;
    }

    private function uniquePin(): string
    {
        for ($i = 0; $i < self::MAX_TRIES; $i++) {
            $pin = str_pad((string) random_int(0, 999999), 6, '0', STR_PAD_LEFT);
            // Tampoco puede coincidir con el PIN de la app de un administrador o cobrador.
            $taken = $this->context->runAsSystem(fn () => Familia::where('pin_lookup', self::lookup($pin))->exists()
                || User::where('app_pin_lookup', StaffPins::lookup($pin))->exists());
            if (! $taken) {
                return $pin;
            }
        }

        throw new RuntimeException('No se encontró un PIN libre para la familia.');
    }

    private function send(string $familiaId, string $email, string $name, string $communityId, string $pin): void
    {
        try {
            $community = $this->context->runAsSystem(fn () => Community::find($communityId));
            Mail::to($email)->send(new FamilyPinMail($name, $pin, $community?->name ?? 'tu comunidad', $email));
        } catch (Throwable $e) {
            report($e);

            return;
        }

        // Sin tocar updated_at: no es una edición del registro y no debe causar conflictos.
        $familia = $this->context->runAsSystem(function () use ($familiaId, $pin) {
            $query = Familia::whereKey($familiaId)->where('pin_lookup', self::lookup($pin));
            $query->toBase()->update(['pin_sent_at' => now()]);

            return $query->first();
        });
        if ($familia !== null) {
            $this->publisher->publish($familia, 'update');
        }
    }
}
