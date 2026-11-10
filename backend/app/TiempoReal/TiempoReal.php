<?php

namespace App\TiempoReal;

use Illuminate\Support\Facades\Http;
use Throwable;

/**
 * Mensajes en vivo para la app móvil (chat de los reportes).
 *
 * Usa el protocolo de Pusher, que habla el servicio "tiempo-real" del docker compose
 * (docker/tiempo-real/server.mjs; también serviría Soketi, Reverb o Pusher):
 * - El servidor publica un evento con una petición HTTP firmada (publicar()).
 * - El teléfono se conecta por WebSocket y se suscribe a canales privados; para entrar a uno
 *   pide una firma a la API (firmar()), que antes revisa que sea su reporte.
 *
 * Si el servidor de WebSocket no responde, el mensaje igual queda guardado: la app lo ve al
 * volver a cargar la conversación.
 */
class TiempoReal
{
    public function activo(): bool
    {
        return (bool) config('sinagua.tiempo_real.enabled') && $this->secreto() !== '';
    }

    /** Datos públicos que necesita el teléfono para conectarse. */
    public function conexion(): array
    {
        return [
            'activo' => $this->activo(),
            'key' => (string) config('sinagua.tiempo_real.key'),
            'path' => (string) config('sinagua.tiempo_real.public_path'),
        ];
    }

    public function publicar(string $canal, string $evento, array $datos): void
    {
        if (! $this->activo()) {
            return;
        }

        $appId = (string) config('sinagua.tiempo_real.app_id');
        $ruta = "/apps/{$appId}/events";
        $cuerpo = json_encode(['name' => $evento, 'channels' => [$canal], 'data' => json_encode($datos)], JSON_UNESCAPED_UNICODE);
        $query = [
            'auth_key' => (string) config('sinagua.tiempo_real.key'),
            'auth_timestamp' => (string) time(),
            'auth_version' => '1.0',
            'body_md5' => md5($cuerpo),
        ];
        ksort($query);
        $firma = hash_hmac('sha256', "POST\n{$ruta}\n".http_build_query($query), $this->secreto());
        $url = rtrim((string) config('sinagua.tiempo_real.server_url'), '/').$ruta.'?'.http_build_query($query).'&auth_signature='.$firma;

        try {
            Http::timeout(3)->withBody($cuerpo, 'application/json')->post($url)->throw();
        } catch (Throwable $e) {
            report($e);
        }
    }

    /** Firma para que ese socket entre a un canal privado ("key:firma"). */
    public function firmar(string $socketId, string $canal): string
    {
        return config('sinagua.tiempo_real.key').':'.hash_hmac('sha256', "{$socketId}:{$canal}", $this->secreto());
    }

    private function secreto(): string
    {
        return (string) config('sinagua.tiempo_real.secret');
    }
}
