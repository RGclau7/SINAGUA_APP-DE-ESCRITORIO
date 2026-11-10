<?php

namespace App\FamiliaApp;

use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Padron\FamilyPins;
use App\Padron\PadronService;
use App\Tenancy\CurrentCommunity;
use Illuminate\Support\Str;

/**
 * Entrada de las familias a la app móvil: solo con el PIN de 6 números que les llegó por
 * correo al registrarlas en el escritorio (ver FamilyPins). Cada PIN es único entre todas
 * las comunidades, así el PIN basta para saber qué familia es.
 *
 * El teléfono recibe un token opaco; en la base solo queda su huella SHA-256.
 * El límite de intentos lo pone la ruta (throttle:familia-pin).
 */
class FamiliaAuth
{
    public function __construct(private readonly CurrentCommunity $context) {}

    /** @return array{0: Familia, 1: string, 2: FamiliaSession} */
    public function login(string $pin, ?string $ip, ?string $userAgent): array
    {
        $familia = $this->findByPin($pin);
        if ($familia === null) {
            throw new ApiException('invalid_pin', 'El PIN no es correcto.', 401);
        }
        if (! $familia->community?->is_active) {
            throw new ApiException('community_inactive', 'Tu comunidad está desactivada por ahora. Habla con el comité del agua.', 403);
        }

        $token = Str::random(64);
        $session = $this->context->runAsSystem(function () use ($familia, $token, $ip, $userAgent) {
            $session = FamiliaSession::create([
                'familia_id' => $familia->id,
                'token_hash' => self::hash($token),
                'ip' => $ip,
                'user_agent' => $userAgent === null ? null : Str::limit($userAgent, 250, ''),
                'expires_at' => now()->addDays((int) config('sinagua.familia_app.session_days', 30)),
            ]);

            AuditLog::record('familia.app_login', [
                'community_id' => $familia->community_id,
                'entity' => PadronService::FAMILIAS,
                'entity_id' => $familia->id,
                'data' => ['name' => $familia->name],
            ]);

            return $session;
        });

        return [$familia, $token, $session];
    }

    /** La sesión vigente de ese token (null si no existe, venció, se cerró o la familia ya no puede entrar). */
    public function sessionForToken(?string $token): ?FamiliaSession
    {
        if ($token === null || $token === '') {
            return null;
        }

        return $this->context->runAsSystem(function () use ($token) {
            $session = FamiliaSession::with(['familia.community', 'familia.vivienda', 'familia.head'])->where('token_hash', self::hash($token))->first();
            if ($session === null || ! $session->isUsable()) {
                return null;
            }

            $familia = $session->familia;
            if ($familia === null || ! $familia->is_active || ! $familia->community?->is_active) {
                $session->revoke();

                return null;
            }

            if ($session->last_used_at === null || $session->last_used_at->diffInSeconds(now()) >= FamiliaSession::TOUCH_EVERY_SECONDS) {
                $session->forceFill(['last_used_at' => now()])->save();
            }

            return $session;
        });
    }

    private function findByPin(string $pin): ?Familia
    {
        $pin = preg_replace('/\D/', '', $pin);
        if (strlen($pin) !== 6) {
            return null;
        }

        $familia = $this->context->runAsSystem(
            fn () => Familia::with(['community', 'vivienda', 'head'])->where('pin_lookup', FamilyPins::lookup($pin))->first()
        );

        return $familia !== null && $familia->is_active ? $familia : null;
    }

    private static function hash(string $token): string
    {
        return hash('sha256', $token);
    }
}
