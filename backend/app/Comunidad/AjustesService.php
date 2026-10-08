<?php

namespace App\Comunidad;

use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Cuota;
use App\Models\Roles;
use App\Models\SyncChange;
use App\Models\User;
use App\Padron\PadronService;
use App\Tenancy\CurrentCommunity;
use Illuminate\Support\Facades\Validator;

/**
 * Ajustes de cobro de la comunidad: multa fija por mes no pagado, día límite y meses que se
 * pueden pagar por adelantado. Todos los usuarios de la comunidad los descargan (entidad
 * "ajustes") junto con los nombres de los cobradores, que se imprimen en los recibos.
 */
class AjustesService
{
    public const ENTITY = 'ajustes';

    public const FIELDS = ['multa_cents', 'multa_dia_limite', 'meses_adelanto'];

    /** Equipo cuya mutación provocó el cambio (lo fija la sincronización). */
    public ?string $originDeviceId = null;

    public function __construct(private readonly CurrentCommunity $context) {}

    public function current(): Community
    {
        $id = $this->context->id() ?? throw new ApiException('community_required', 'Esta acción es solo para usuarios de una comunidad.', 403);

        return $this->context->runAsSystem(fn () => Community::findOrFail($id));
    }

    public function update(User $actor, array $data): Community
    {
        $community = $this->current();
        $data = Validator::make(array_intersect_key($data, array_flip(self::FIELDS)), [
            'multa_cents' => ['sometimes', 'integer', 'min:0', 'max:10000000'],
            'multa_dia_limite' => ['sometimes', 'integer', 'min:1', 'max:28'],
            'meses_adelanto' => ['sometimes', 'integer', 'min:0', 'max:24'],
        ], [
            'multa_dia_limite.max' => 'El día límite debe estar entre 1 y 28.',
            'multa_dia_limite.min' => 'El día límite debe estar entre 1 y 28.',
            'meses_adelanto.max' => 'Se pueden pagar como máximo 24 meses por adelantado.',
        ])->validate();

        $changes = [];
        foreach ($data as $field => $value) {
            if ((int) $community->{$field} !== (int) $value) {
                $changes[$field] = ['from' => (int) $community->{$field}, 'to' => (int) $value];
                $community->{$field} = (int) $value;
            }
        }

        if ($changes !== []) {
            $this->context->runAsSystem(fn () => $community->save());
            AuditLog::record('ajustes.updated', [
                'user_id' => $actor->id,
                'entity' => self::ENTITY,
                'entity_id' => $community->id,
                'data' => ['changes' => $changes],
            ]);
            $this->publish($community);
        }

        return $community;
    }

    public function publish(?Community $community = null): void
    {
        $community ??= $this->current();
        (new SyncChange)->forceFill([
            'community_id' => $community->id,
            'entity' => self::ENTITY,
            'entity_id' => $community->id,
            'op' => 'update',
            'payload' => self::present($community),
            'origin_device_id' => $this->originDeviceId,
            'created_at' => now(),
        ])->save();
    }

    public static function present(Community $community): array
    {
        return [
            'id' => $community->id,
            'name' => $community->name,
            'multa_cents' => (int) $community->multa_cents,
            'multa_dia_limite' => (int) $community->multa_dia_limite,
            'meses_adelanto' => (int) $community->meses_adelanto,
            'cobradores' => self::cobradores($community->id),
            // Montos de la cuota con su fecha, para calcular en el equipo los meses por adelantado.
            'cuotas' => Cuota::withoutGlobalScopes()->where('community_id', $community->id)->orderBy('valid_from')->get()
                ->map(fn ($c) => ['valid_from' => $c->valid_from->format('Y-m-d'), 'amount_cents' => $c->amount_cents])->all(),
            'multa_label' => (int) $community->multa_cents > 0 ? PadronService::money((int) $community->multa_cents) : null,
            'updated_at' => $community->updated_at?->toIso8601String(),
        ];
    }

    /** Nombres de los cobradores activos (para el recibo). */
    public static function cobradores(string $communityId): array
    {
        return User::role(Roles::COBRADOR)->where('community_id', $communityId)->where('is_active', true)
            ->orderBy('name')->pluck('name')->all();
    }
}
