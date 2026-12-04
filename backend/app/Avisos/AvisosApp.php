<?php

namespace App\Avisos;

use App\Models\PushToken;
use App\Models\Reporte;
use App\Models\ReporteMensaje;
use App\Models\Roles;
use App\Models\User;
use App\TiempoReal\TiempoReal;

use function Illuminate\Support\defer;

/**
 * Avisos de la app móvil "como WhatsApp", para quien NO tiene abierto ese chat:
 * - En vivo, con la app abierta en cualquier pantalla: evento "aviso" en el canal de la familia
 *   (private-familia.{id}) o del personal de la comunidad (private-personal.{comunidad}).
 * - Notificación del teléfono (app en segundo plano o cerrada): Expo Push.
 *
 * Los destinatarios se buscan durante la petición (con el contexto de la comunidad) y la
 * notificación se manda al terminar la respuesta, para no hacer esperar a quien escribe.
 */
class AvisosApp
{
    public function __construct(private readonly TiempoReal $tiempoReal, private readonly ExpoPush $push) {}

    public static function canalFamilia(string $familiaId): string
    {
        return 'private-familia.'.$familiaId;
    }

    public static function canalPersonal(string $communityId): string
    {
        return 'private-personal.'.$communityId;
    }

    /** Mensaje nuevo en un reporte: avisa al otro lado de la conversación. */
    public function mensajeNuevo(Reporte $reporte, array $mensaje, ?User $autor): void
    {
        $tipo = Reporte::TIPOS[$reporte->tipo] ?? $reporte->tipo;
        $datos = [
            'clase' => 'mensaje',
            'reporte_id' => $reporte->id,
            'tipo' => $reporte->tipo,
            'familia' => $reporte->familia?->name,
            'nombre' => $mensaje['nombre'] ?? null,
            'texto' => $mensaje['texto'],
        ];

        if ($mensaje['autor'] === ReporteMensaje::PERSONAL) {
            $this->tiempoReal->publicar(self::canalFamilia($reporte->familia_id), 'aviso', $datos);
            $this->notificar(
                $this->tokensFamilia($reporte->familia_id),
                $tipo.' · '.($autor?->name ?? 'Comité del agua'),
                $mensaje['texto'],
                $datos,
            );
        } else {
            $this->tiempoReal->publicar(self::canalPersonal($reporte->community_id), 'aviso', $datos);
            $this->notificar(
                $this->tokensPersonal($reporte->community_id),
                ($reporte->familia?->name ?? 'Familia').' · '.$tipo,
                $mensaje['texto'],
                $datos,
            );
        }
    }

    /** Reporte nuevo de una familia: avisa a todo el personal de la comunidad. */
    public function reporteNuevo(Reporte $reporte): void
    {
        $tipo = Reporte::TIPOS[$reporte->tipo] ?? $reporte->tipo;
        $datos = [
            'clase' => 'reporte',
            'reporte_id' => $reporte->id,
            'tipo' => $reporte->tipo,
            'familia' => $reporte->familia?->name,
            'nombre' => $reporte->familia?->name,
            'texto' => $reporte->descripcion,
        ];
        $this->tiempoReal->publicar(self::canalPersonal($reporte->community_id), 'aviso', $datos);
        $this->notificar(
            $this->tokensPersonal($reporte->community_id),
            'Reporte nuevo: '.$tipo,
            ($reporte->familia?->name ?? 'Familia').': '.$reporte->descripcion,
            $datos,
        );
    }

    /** @return list<string> */
    private function tokensFamilia(string $familiaId): array
    {
        return $this->tokensVigentes(fn ($q) => $q->where('familia_id', $familiaId));
    }

    /** @return list<string> */
    private function tokensPersonal(string $communityId): array
    {
        $personal = User::where('community_id', $communityId)->where('is_active', true)
            ->role([Roles::ADMIN, Roles::COBRADOR])->pluck('id');
        if ($personal->isEmpty()) {
            return [];
        }

        return $this->tokensVigentes(fn ($q) => $q->whereIn('user_id', $personal));
    }

    /** @return list<string> */
    private function tokensVigentes(callable $quien): array
    {
        return PushToken::query()
            ->whereHas('session', function ($q) use ($quien) {
                $q->whereNull('revoked_at')->where('expires_at', '>', now());
                $quien($q);
            })
            ->pluck('token')->all();
    }

    private function notificar(array $tokens, string $titulo, string $cuerpo, array $datos): void
    {
        if ($tokens === [] || ! $this->push->activo()) {
            return;
        }
        $push = $this->push;
        defer(fn () => $push->enviar($tokens, $titulo, $cuerpo, $datos));
    }
}
