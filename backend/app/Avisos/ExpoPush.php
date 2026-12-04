<?php

namespace App\Avisos;

use App\Models\PushToken;
use Illuminate\Support\Facades\Http;
use Throwable;

/**
 * Envía notificaciones al teléfono con el servicio gratuito de Expo (que las pasa a Firebase en
 * Android y a Apple en iPhone). Si falla, no pasa nada grave: el mensaje ya está guardado y la
 * persona lo ve al abrir la app.
 */
class ExpoPush
{
    public const URL = 'https://exp.host/--/api/v2/push/send';

    public function activo(): bool
    {
        return (bool) config('sinagua.push.enabled');
    }

    /**
     * @param  list<string>  $tokens
     * @param  array<string, mixed>  $datos  lo que recibe la app al tocar la notificación
     */
    public function enviar(array $tokens, string $titulo, string $cuerpo, array $datos = []): void
    {
        if (! $this->activo() || $tokens === []) {
            return;
        }

        foreach (array_chunk(array_values(array_unique($tokens)), 100) as $grupo) {
            $mensajes = array_map(fn (string $t) => [
                'to' => $t,
                'title' => $titulo,
                'body' => mb_strimwidth($cuerpo, 0, 180, '…'),
                'data' => $datos,
                'sound' => 'default',
                'priority' => 'high',
                'channelId' => 'mensajes',
            ], $grupo);

            try {
                $respuesta = Http::timeout(5)->acceptJson()->post(self::URL, $mensajes)->throw()->json('data', []);
            } catch (Throwable $e) {
                report($e);

                continue;
            }

            // Teléfonos que ya no existen (app borrada o permiso quitado): se olvidan.
            $muertos = [];
            foreach ($respuesta as $i => $r) {
                if (($r['details']['error'] ?? null) === 'DeviceNotRegistered' && isset($grupo[$i])) {
                    $muertos[] = $grupo[$i];
                }
            }
            if ($muertos !== []) {
                PushToken::whereIn('token', $muertos)->delete();
            }
        }
    }
}
