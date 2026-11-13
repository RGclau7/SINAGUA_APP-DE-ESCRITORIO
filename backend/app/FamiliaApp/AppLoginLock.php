<?php

namespace App\FamiliaApp;

use App\Exceptions\ApiException;
use Illuminate\Support\Facades\Cache;

/**
 * Bloqueo de la entrada a la app móvil por correo.
 *
 * - Tras 5 PIN incorrectos seguidos con el mismo correo, ese correo no puede entrar durante
 *   15 minutos (sinagua.familia_app.max_attempts y lockout_minutes), aunque luego escriba el PIN bueno.
 * - Entrar bien borra el conteo.
 * - Se cuenta igual si el correo existe o no, para no revelar qué correos están registrados.
 * - Vive en la caché (base de datos por defecto): no hace falta otra tabla.
 */
class AppLoginLock
{
    /** Los fallos viejos se olvidan si pasa este tiempo sin otro intento. */
    private const FORGET_AFTER_SECONDS = 3600;

    public function maxAttempts(): int
    {
        return max(1, (int) config('sinagua.familia_app.max_attempts', 5));
    }

    public function lockoutMinutes(): int
    {
        return max(1, (int) config('sinagua.familia_app.lockout_minutes', 15));
    }

    /** Lanza el error de bloqueo si ese correo está bloqueado ahora. */
    public function ensureNotLocked(string $email): void
    {
        $until = (int) Cache::get($this->lockKey($email), 0);
        if ($until > now()->getTimestamp()) {
            throw $this->locked($until - now()->getTimestamp());
        }
    }

    /**
     * Anota un PIN incorrecto. Devuelve los intentos que le quedan; si ya no le queda
     * ninguno, bloquea el correo y lanza el error de bloqueo.
     */
    public function fail(string $email): int
    {
        $key = $this->attemptsKey($email);
        Cache::add($key, 0, self::FORGET_AFTER_SECONDS);
        $attempts = (int) Cache::increment($key);
        // increment no renueva la vigencia: se vuelve a guardar para que cuente desde el último fallo.
        Cache::put($key, $attempts, self::FORGET_AFTER_SECONDS);

        $left = $this->maxAttempts() - $attempts;
        if ($left > 0) {
            return $left;
        }

        $seconds = $this->lockoutMinutes() * 60;
        Cache::put($this->lockKey($email), now()->getTimestamp() + $seconds, $seconds);
        Cache::forget($key);

        throw $this->locked($seconds, true);
    }

    /** Entró bien: se olvidan los fallos. */
    public function clear(string $email): void
    {
        Cache::forget($this->attemptsKey($email));
        Cache::forget($this->lockKey($email));
    }

    public function locked(int $seconds, bool $justNow = false): ApiException
    {
        $minutes = max(1, (int) ceil($seconds / 60));
        $max = $this->maxAttempts();
        $message = $justNow
            ? "Escribiste mal el PIN {$max} veces. Por seguridad, la entrada con este correo quedó bloqueada {$minutes} min."
            : "La entrada con este correo está bloqueada por seguridad. Intenta de nuevo en {$minutes} min.";

        return new ApiException('app_login_locked', $message.' Si no recuerdas tu PIN, pide uno nuevo en «¿No encuentras tu PIN?».', 423, [
            'retry_after_seconds' => $seconds,
            'max_attempts' => $max,
        ]);
    }

    private function attemptsKey(string $email): string
    {
        return 'app-login:fallos:'.sha1($email);
    }

    private function lockKey(string $email): string
    {
        return 'app-login:bloqueo:'.sha1($email);
    }
}
