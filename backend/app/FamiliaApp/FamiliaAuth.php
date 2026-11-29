<?php

namespace App\FamiliaApp;

use App\Accounts\AccountInvitations;
use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Models\Familia;
use App\Models\FamiliaSession;
use App\Models\OneTimeCode;
use App\Models\User;
use App\Padron\FamilyPins;
use App\Padron\PadronService;
use App\Tenancy\CurrentCommunity;
use Illuminate\Support\Facades\Hash;
use Illuminate\Support\Str;

/**
 * Entrada a la app móvil con el correo y un PIN de 6 números.
 *
 * - Familias: el correo que dieron al registrarse y el PIN que les llegó ahí (FamilyPins).
 * - Administrador y cobrador: su correo y su PIN de la app (StaffPins); con él solo ven y contestan reportes.
 * Ningún PIN se repite entre familias y personal, así el PIN dice quién es y el correo lo confirma.
 *
 * Tras 5 PIN incorrectos seguidos con el mismo correo, ese correo queda bloqueado 15 minutos
 * (AppLoginLock). Además, la ruta tiene un freno general por IP (throttle:familia-pin).
 *
 * El teléfono recibe un token opaco; en la base solo queda su huella SHA-256.
 */
class FamiliaAuth
{
    public const FAMILIA = 'familia';

    public const PERSONAL = 'personal';

    public function __construct(
        private readonly CurrentCommunity $context,
        private readonly StaffPins $staffPins,
        private readonly FamilyPins $familyPins,
        private readonly AppLoginLock $lock,
        private readonly AccountInvitations $invitations,
    ) {}

    /** @return array{0: FamiliaSession, 1: string} la sesión y el token para el teléfono */
    public function login(string $email, string $pin, ?string $ip, ?string $userAgent): array
    {
        $email = (string) FamilyPins::normalizeEmail($email);
        $this->lock->ensureNotLocked($email);

        $pin = (string) preg_replace('/\D/', '', $pin);
        $familia = null;
        $user = null;
        if (strlen($pin) === 6) {
            $familia = $this->findFamilia($pin);
            if ($familia !== null && FamilyPins::normalizeEmail($familia->email) !== $email) {
                $familia = null;
            }
            if ($familia === null) {
                $user = $this->staffPins->findByPin($pin);
                if ($user !== null && FamilyPins::normalizeEmail($user->email) !== $email) {
                    $user = null;
                }
            }
        }

        if ($familia === null && $user === null) {
            $this->ensureActivated($email);
            $this->wrongCodeHint($email, $pin);
            $this->failed($email, $ip);
        }

        $this->lock->clear($email);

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
            $user = User::with('community')->where('email', $email)->first();
            if ($user !== null && StaffPins::eligible($user)) {
                $this->staffPins->issue($user);
            } elseif ($user !== null) {
                $this->resendActivation($user);
            }

            Familia::with('community')->whereRaw('lower(email) = ?', [$email])->where('is_active', true)->get()
                ->filter(fn (Familia $f) => (bool) $f->community?->is_active)
                ->each(fn (Familia $f) => $this->familyPins->issue(null, $f, true));
        });
    }

    /**
     * Administrador o cobrador dado de alta que todavía no activa su cuenta: aún no tiene PIN de la
     * app, así que se le dice que primero la active (lo puede hacer desde la misma app).
     * No cuenta como intento fallido: con esa cuenta no hay ningún PIN de la app que adivinar.
     */
    private function ensureActivated(string $email): void
    {
        $pendiente = $this->context->runAsSystem(function () use ($email) {
            $user = User::with('community')->where('email', $email)->first();

            return $user !== null && self::pendingStaff($user);
        });

        if ($pendiente) {
            throw new ApiException('account_not_activated',
                'Primero tienes que activar tu cuenta. Toca «Activar mi cuenta» y usa el PIN del correo «SINAGUA: activa tu cuenta».',
                403);
        }
    }

    /** ¿Es alguien del personal (administrador o cobrador) dado de alta que aún no activa su cuenta? */
    public static function pendingStaff(User $user): bool
    {
        return $user->activated_at === null && $user->invited_at !== null && $user->is_active
            && $user->community_id !== null && (bool) $user->community?->is_active
            && $user->hasAnyRole(AccountInvitations::ROLES);
    }

    /**
     * Error común: el administrador o cobrador escribe en la app el PIN de «activa tu cuenta» o el
     * código de «entrar en un equipo nuevo» (los dos son del escritorio y también tienen 6 números).
     * Si el PIN coincide con uno de esos códigos de ese mismo correo, se le dice cuál correo buscar.
     * No cuenta como intento fallido: quien lo escribe ya tiene ese código, así que no revela nada.
     */
    private function wrongCodeHint(string $email, string $pin): void
    {
        if (strlen($pin) !== 6) {
            return;
        }

        $message = $this->context->runAsSystem(function () use ($email, $pin) {
            $user = User::where('email', $email)->first();
            if ($user === null) {
                return null;
            }

            foreach ([OneTimeCode::ACTIVATION, OneTimeCode::LOGIN] as $purpose) {
                $code = OneTimeCode::where('user_id', $user->id)->where('purpose', $purpose)
                    ->where('created_at', '>=', now()->subDays(30))
                    ->orderByDesc('created_at')->orderByDesc('id')->first();
                if ($code === null || ! Hash::check($pin, $code->code_hash)) {
                    continue;
                }

                return StaffPins::eligible($user)
                    ? 'Ese código es del programa de la computadora, no de la app. El PIN de la app llega en el correo '
                        .'«SINAGUA: tu PIN para la app del celular». Si no lo encuentras, toca «¿No encuentras tu PIN?».'
                    : 'Ese código es del programa de la computadora. Tu cuenta no entra a la app del celular.';
            }

            return null;
        });

        if ($message !== null) {
            throw new ApiException('desktop_code', $message, 401);
        }
    }

    /**
     * Administrador o cobrador que todavía no activa su cuenta: aún no tiene PIN de la app (llega al
     * activarla), así que se le reenvía el PIN para activar, que dice que el de la app llega después.
     * Como mucho uno cada 2 minutos, para no llenarle el correo.
     */
    private function resendActivation(User $user): void
    {
        $role = $user->getRoleNames()->first(fn (string $r) => in_array($r, AccountInvitations::ROLES, true));
        if ($role === null || ! self::pendingStaff($user)) {
            return;
        }

        $reciente = OneTimeCode::where('user_id', $user->id)->where('purpose', OneTimeCode::ACTIVATION)
            ->where('created_at', '>', now()->subMinutes(2))->exists();
        if ($reciente) {
            return;
        }

        try {
            $this->invitations->enviarPin($user, $role, $user->community->name);
        } catch (\Throwable $e) {
            report($e);
        }
    }

    /** PIN o correo incorrecto: cuenta el fallo y, al quinto, bloquea el correo y lo anota en la bitácora. */
    private function failed(string $email, ?string $ip): never
    {
        try {
            $left = $this->lock->fail($email);
        } catch (ApiException $locked) {
            $this->auditLocked($email, $ip);

            throw $locked;
        }

        $message = $left === 1
            ? 'Correo o PIN incorrecto. Te queda 1 intento antes de que se bloquee la entrada.'
            : "Correo o PIN incorrecto. Te quedan {$left} intentos.";

        throw new ApiException('invalid_pin', $message, 401, ['remaining_attempts' => $left]);
    }

    /** Si el correo es de una familia o de alguien del personal, el comité ve el bloqueo en la bitácora. */
    private function auditLocked(string $email, ?string $ip): void
    {
        $data = ['ip' => $ip, 'minutes' => $this->lock->lockoutMinutes()];
        $this->context->runAsSystem(function () use ($email, $data) {
            Familia::whereRaw('lower(email) = ?', [$email])->where('is_active', true)->get()
                ->each(fn (Familia $f) => AuditLog::record('familia.app_locked', [
                    'community_id' => $f->community_id,
                    'entity' => PadronService::FAMILIAS,
                    'entity_id' => $f->id,
                    'data' => ['name' => $f->name, ...$data],
                ]));

            User::whereRaw('lower(email) = ?', [$email])->whereNotNull('community_id')->get()
                ->each(fn (User $u) => AuditLog::record('user.app_locked', [
                    'community_id' => $u->community_id,
                    'user_id' => $u->id,
                    'entity' => 'users',
                    'entity_id' => $u->id,
                    'data' => ['name' => $u->name, ...$data],
                ]));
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
