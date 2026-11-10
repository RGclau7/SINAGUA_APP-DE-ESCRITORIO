<?php

namespace App\FamiliaApp;

use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Models\User;
use App\Padron\FamilyPins;
use App\Padron\PadronService;
use App\Tenancy\CurrentCommunity;
use Illuminate\Support\Str;

/**
 * Entrada a la app móvil solo con un PIN de 6 números.
 *
 * - Familias: el PIN que les llegó por correo al registrarlas en el escritorio (FamilyPins).
 * - Administrador y cobrador: su PIN de la app (StaffPins); con él solo ven y contestan reportes.
 * Ningún PIN se repite entre familias y personal, así el PIN basta para saber quién es.
 *
 * El teléfono recibe un token opaco; en la base solo queda su huella SHA-256.
 * El límite de intentos lo pone la ruta (throttle:familia-pin).
 */
class FamiliaAuth
{
    public const FAMILIA = 'familia';

    public const PERSONAL = 'personal';

    public function __construct(
        private readonly CurrentCommunity $context,
        private readonly StaffPins $staffPins,
        private readonly FamilyPins $familyPins,
    ) {}

    /** @return array{0: FamiliaSession, 1: string} la sesión y el token para el teléfono */
    public function login(string $pin, ?string $ip, ?string $userAgent): array
    {
        $pin = (string) preg_replace('/\D/', '', $pin);
        if (strlen($pin) !== 6) {
            throw new ApiException('invalid_pin', 'El PIN no es correcto.', 401);
        }

        $familia = $this->findFamilia($pin);
        $user = $familia === null ? $this->staffPins->findByPin($pin) : null;
        if ($familia === null && $user === null) {
            throw new ApiException('invalid_pin', 'El PIN no es correcto.', 401);
        }

        $community = $familia?->community ?? $user->community;
        if (! $community?->is_active) {
            throw new ApiException('community_inactive', 'Tu comunidad está desactivada por ahora. Habla con el comité del agua.', 403);
        }

        $token = Str::random(64);
        $session = $this->context->runAsSystem(function () use ($familia, $user, $token, $ip, $userAgent) {
            $session = FamiliaSession::create([
                'familia_id' => $familia?->id,
                'user_id' => $user?->id,
                'token_hash' => self::hash($token),
                'ip' => $ip,
                'user_agent' => $userAgent === null ? null : Str::limit($userAgent, 250, ''),
                'expires_at' => now()->addDays((int) config('sinagua.familia_app.session_days', 30)),
            ]);

            AuditLog::record($familia !== null ? 'familia.app_login' : 'user.app_login', $familia !== null ? [
                'community_id' => $familia->community_id,
                'entity' => PadronService::FAMILIAS,
                'entity_id' => $familia->id,
                'data' => ['name' => $familia->name],
            ] : [
                'community_id' => $user->community_id,
                'user_id' => $user->id,
                'entity' => 'users',
                'entity_id' => $user->id,
                'data' => ['name' => $user->name],
            ]);

            return $session;
        });

        $session->setRelation('familia', $familia);
        $session->setRelation('user', $user);

        return [$session, $token];
    }

    /** La sesión vigente de ese token (null si no existe, venció, se cerró o la persona ya no puede entrar). */
    public function sessionForToken(?string $token): ?FamiliaSession
    {
        if ($token === null || $token === '') {
            return null;
        }

        return $this->context->runAsSystem(function () use ($token) {
            $session = FamiliaSession::with(['familia.community', 'familia.vivienda', 'familia.head', 'user.community'])
                ->where('token_hash', self::hash($token))->first();
            if ($session === null || ! $session->isUsable()) {
                return null;
            }

            $ok = $session->familia !== null
                ? $session->familia->is_active && $session->familia->community?->is_active
                : $session->user !== null && StaffPins::eligible($session->user) && $session->user->community?->is_active;
            if (! $ok) {
                $session->revoke();

                return null;
            }

            if ($session->last_used_at === null || $session->last_used_at->diffInSeconds(now()) >= FamiliaSession::TOUCH_EVERY_SECONDS) {
                $session->forceFill(['last_used_at' => now()])->save();
            }

            return $session;
        });
    }

    /**
     * "¿No encuentras tu PIN?": le llega uno nuevo a quien tenga ese correo (administrador,
     * cobrador o familia activa). Siempre responde igual, para no revelar qué correos existen.
     */
    public function pedirPin(string $email): void
    {
        $email = mb_strtolower(trim($email));
        $this->context->runAsSystem(function () use ($email) {
            $user = User::where('email', $email)->first();
            if ($user !== null && StaffPins::eligible($user)) {
                $this->staffPins->issue($user);
            }

            Familia::with('community')->whereRaw('lower(email) = ?', [$email])->where('is_active', true)->get()
                ->filter(fn (Familia $f) => (bool) $f->community?->is_active)
                ->each(fn (Familia $f) => $this->familyPins->issue(null, $f, true));
        });
    }

    private function findFamilia(string $pin): ?Familia
    {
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
