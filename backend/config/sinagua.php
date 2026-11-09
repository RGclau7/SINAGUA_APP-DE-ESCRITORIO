<?php

return [

    'auth' => [
        // Intentos fallidos antes de bloquear la cuenta (RNF de seguridad).
        'max_attempts' => (int) env('AUTH_MAX_ATTEMPTS', 5),

        // Minutos de bloqueo tras agotar los intentos (decisión del 1 de octubre).
        'lockout_minutes' => (int) env('AUTH_LOCKOUT_MINUTES', 15),

        // Minutos sin usar el token antes de que expire por inactividad (decisión del 1 de octubre).
        'idle_minutes' => (int) env('AUTH_IDLE_MINUTES', 30),

        // Vida máxima de un token aunque se use continuamente.
        'token_lifetime_hours' => (int) env('AUTH_TOKEN_LIFETIME_HOURS', 12),
    ],

    // PIN de seguridad del superadministrador (se pide antes de cambiar administradores).
    'pin' => [
        'max_attempts' => (int) env('SECURITY_PIN_MAX_ATTEMPTS', 5),
        'lockout_minutes' => (int) env('SECURITY_PIN_LOCKOUT_MINUTES', 15),
    ],

    // JWT de la API (HS256). Sin JWT_SECRET, la llave se deriva de APP_KEY.
    'jwt' => [
        'secret' => env('JWT_SECRET', ''),
        'issuer' => env('JWT_ISSUER', env('APP_URL', 'http://localhost')),
        'audience' => env('JWT_AUDIENCE', 'sinagua-api'),
        // Tolerancia de reloj entre servidor y equipos al revisar exp/nbf/iat.
        'leeway_seconds' => (int) env('JWT_LEEWAY_SECONDS', 30),
    ],

    // Disco donde se guardan las fotos y PDF de los comprobantes de gasto (MinIO en desarrollo).
    'comprobantes_disk' => env('SINAGUA_COMPROBANTES_DISK', 's3'),

];
