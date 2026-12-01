<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\Audit\AuditLabels;
use App\Http\Controllers\Controller;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use App\Tenancy\CurrentCommunity;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;

/**
 * Bitácora de superadministradores (solo lectura): lo que hicieron los superadministradores
 * (altas de comunidades, cambios de administrador, altas de otros superadministradores, sus
 * entradas, su PIN…) y los registros del sistema. No muestra lo que pasa dentro de cada comunidad:
 * los cobros, gastos o movimientos del padrón quedan en la bitácora de esa comunidad.
 */
class SuperBitacoraController extends Controller
{
    public const PER_PAGE = 30;

    public function index(Request $request, CurrentCommunity $context): JsonResponse
    {
        $data = $request->validate([
            'user_id' => ['nullable', 'uuid'],
            'page' => ['nullable', 'integer', 'min:1'],
        ]);

        return $context->runAsSystem(function () use ($data) {
            $supers = User::role(Roles::SUPERADMIN)->whereNull('community_id')->pluck('name', 'id');

            $page = AuditLog::query()
                ->where(fn ($q) => $q->whereNull('community_id')->orWhereIn('user_id', $supers->keys()))
                ->when($data['user_id'] ?? null, fn ($q, $id) => $q->where('user_id', $id))
                ->orderByDesc('id')
                ->paginate(self::PER_PAGE);

            $communities = Community::query()->whereIn('id', collect($page->items())->pluck('community_id')->filter()->unique())->pluck('name', 'id');
            $names = User::query()->whereIn('id', collect($page->items())->pluck('user_id')->filter()->unique())->pluck('name', 'id');

            return response()->json([
                'data' => collect($page->items())->map(fn (AuditLog $l) => [
                    'id' => $l->id,
                    'created_at' => $l->created_at?->toIso8601String(),
                    'action' => $l->action,
                    'label' => AuditLabels::label($l->action),
                    'user_id' => $l->user_id,
                    'user_name' => $l->user_id ? ($names[$l->user_id] ?? null) : null,
                    'community_name' => $l->community_id ? ($communities[$l->community_id] ?? null) : null,
                    'detail' => self::detail($l->data ?? []),
                ])->all(),
                'meta' => [
                    'page' => $page->currentPage(),
                    'last_page' => $page->lastPage(),
                    'total' => $page->total(),
                ],
            ]);
        });
    }

    /** Un resumen corto y legible de los datos del registro (sin secretos: ya vienen limpios). */
    private static function detail(array $d): ?string
    {
        $partes = [];
        if (isset($d['name']) && is_string($d['name'])) {
            $partes[] = $d['name'].(isset($d['email']) && is_string($d['email']) ? " ({$d['email']})" : '');
        } elseif (isset($d['email']) && is_string($d['email'])) {
            $partes[] = $d['email'];
        }
        if (isset($d['role']) && is_string($d['role'])) {
            $partes[] = 'como '.$d['role'];
        }
        if (isset($d['motivo']) && is_string($d['motivo']) && $d['motivo'] !== '') {
            $partes[] = 'motivo: '.$d['motivo'];
        }
        if (isset($d['after']) && is_array($d['after'])) {
            $campos = ['name' => 'nombre', 'email' => 'correo', 'phone' => 'teléfono', 'super_permisos' => 'permisos'];
            $cambios = array_map(fn ($k) => $campos[$k] ?? $k, array_keys($d['after']));
            $partes[] = 'cambió: '.implode(', ', $cambios);
        }

        return $partes === [] ? null : implode(' · ', $partes);
    }
}
