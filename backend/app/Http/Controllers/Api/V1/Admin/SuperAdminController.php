<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\Accounts\AccountInvitations;
use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Support\PersonData;
use App\Http\Controllers\Controller;
use App\Models\Roles;
use App\Models\SuperPermisos;
use App\Models\User;
use App\Security\SecurityPin;
use App\Support\ApiResponse;
use App\Tenancy\CurrentCommunity;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Validator;

/**
 * Superadministradores: la lista y el alta de uno nuevo. Solo un superadministrador entra aquí
 * y el alta pide su PIN de seguridad, porque da acceso a todas las comunidades.
 */
class SuperAdminController extends Controller
{
    public function __construct(
        private readonly AccountInvitations $invitations,
        private readonly SecurityPin $pin,
        private readonly CurrentCommunity $context,
    ) {}

    public function index(Request $request): JsonResponse
    {
        $users = $this->context->runAsSystem(fn () => User::role(Roles::SUPERADMIN)->whereNull('community_id')
            ->orderBy('name')->get());

        return ApiResponse::ok($users->map(fn (User $u) => self::present($u, $request->user()))->values()->all());
    }

    public function store(Request $request): JsonResponse
    {
        $input = $request->all();
        if (isset($input['email']) && is_string($input['email'])) {
            $input['email'] = mb_strtolower(trim($input['email']));
        }
        if (array_key_exists('phone', $input)) {
            $input['phone'] = PersonData::normalizePhone($input['phone']);
        }
        $data = Validator::make($input, [
            'name' => ['required', 'string', 'min:3', 'max:160'],
            'email' => ['required', 'email', 'max:190'],
            'phone' => ['required', 'string', 'regex:'.PersonData::PHONE_PATTERN],
            'pin' => ['required', 'string'],
            'permisos' => ['required', 'array', 'min:1'],
            'permisos.*' => ['string', 'in:'.implode(',', SuperPermisos::todos())],
        ], [
            'name.required' => 'Escriba el nombre completo.',
            'name.min' => 'Escriba el nombre completo.',
            'email.required' => 'Escriba el correo.',
            'email.email' => 'El correo no es válido.',
            'pin.required' => 'Escriba su PIN de seguridad.',
            'phone.required' => 'Escriba el teléfono (10 dígitos).',
            'phone.regex' => 'El teléfono debe tener 10 dígitos.',
            'permisos.required' => 'Elija qué permisos le da: todos o solo algunos.',
            'permisos.min' => 'Elija qué permisos le da: todos o solo algunos.',
            'permisos.*.in' => 'Ese permiso no existe.',
        ])->validate();

        $actor = $request->user();
        $permisos = $this->permisosQuePuedeDar($actor, $data['permisos']);
        $this->pin->verify($actor, $data['pin']);
        $user = $this->invitations->inviteSuperAdmin($data['name'], $data['email'], $actor, $permisos, $data['phone']);

        return ApiResponse::ok(self::present($user->fresh(), $actor) + [
            'expires_hours' => (int) config('sinagua.codes.activation_hours'),
        ], 201);
    }

    /**
     * Corrige el nombre, el correo o el teléfono de un superadministrador (el propio o el de otro).
     * Pide el PIN de seguridad. Si a una cuenta pendiente le cambian el correo, le llega un PIN
     * nuevo al correo nuevo para activarla.
     */
    public function update(Request $request, string $id): JsonResponse
    {
        $target = $this->context->runAsSystem(fn () => User::role(Roles::SUPERADMIN)->whereNull('community_id')->find($id))
            ?? throw new ApiException('not_found', 'Ese superadministrador no existe.', 404);
        $actor = $request->user();
        $esYo = $target->id === $actor->id;
        // Sus propios datos los corrige cualquiera; los de otra persona, solo quien tiene ese permiso.
        if (! $esYo && ! SuperPermisos::tiene($actor, SuperPermisos::SUPERADMINS)) {
            throw new ApiException('forbidden', 'Su cuenta no tiene permiso para editar a otros superadministradores. Pídaselo a otro superadministrador.', 403);
        }

        $input = $request->all();
        if (isset($input['email']) && is_string($input['email'])) {
            $input['email'] = mb_strtolower(trim($input['email']));
        }
        if (array_key_exists('phone', $input)) {
            $input['phone'] = PersonData::normalizePhone($input['phone']);
        }
        $data = Validator::make($input, [
            'name' => ['required', 'string', 'min:3', 'max:160'],
            'email' => ['required', 'email', 'max:190', 'unique:users,email,'.$target->id],
            'phone' => ['nullable', 'string', 'regex:'.PersonData::PHONE_PATTERN],
            'pin' => ['required', 'string'],
            'permisos' => ['sometimes', 'array'],
            'permisos.*' => ['string', 'in:'.implode(',', SuperPermisos::todos())],
        ], [
            'permisos.*.in' => 'Ese permiso no existe.',
            'name.required' => 'Escriba el nombre completo.',
            'name.min' => 'Escriba el nombre completo.',
            'email.required' => 'Escriba el correo.',
            'email.email' => 'El correo no es válido.',
            'email.unique' => 'Ese correo ya está registrado.',
            'phone.regex' => 'El teléfono debe tener 10 dígitos.',
            'pin.required' => 'Escriba su PIN de seguridad.',
        ])->validate();

        $permisos = null;
        if (array_key_exists('permisos', $data)) {
            $nuevos = array_values(array_intersect(SuperPermisos::todos(), $data['permisos']));
            if ($esYo) {
                if ($nuevos !== SuperPermisos::de($actor)) {
                    throw new ApiException('validation_error', 'No puede cambiar sus propios permisos; los cambia otro superadministrador.', 422, ['permisos' => ['No puede cambiar sus propios permisos.']]);
                }
            } else {
                $permisos = $this->permisosQuePuedeDar($actor, $nuevos, SuperPermisos::de($target));
            }
        }
        $this->pin->verify($actor, $data['pin']);

        $before = ['name' => $target->name, 'email' => $target->email, 'phone' => $target->phone];
        $after = [
            'name' => preg_replace('/\s+/u', ' ', trim($data['name'])),
            'email' => $data['email'],
            'phone' => ($data['phone'] ?? '') === '' ? null : $data['phone'],
        ];
        if ($permisos !== null) {
            $before['super_permisos'] = SuperPermisos::de($target);
            $after['super_permisos'] = $permisos;
        }
        $changes = array_values(array_filter(array_keys($after), fn ($k) => $before[$k] !== $after[$k]));

        if ($changes !== []) {
            DB::transaction(fn () => $this->context->runAsSystem(function () use ($target, $before, $after, $changes, $actor) {
                $target->forceFill($after);
                if ($before['name'] !== $after['name']) {
                    $target->given_names = $after['name'];
                    $target->paternal_surname = null;
                    $target->maternal_surname = null;
                }
                $target->save();

                AuditLog::record('user.updated', [
                    'community_id' => null,
                    'user_id' => $actor->id,
                    'entity' => 'users',
                    'entity_id' => $target->id,
                    'data' => [
                        'before' => array_intersect_key($before, array_flip($changes)),
                        'after' => array_intersect_key($after, array_flip($changes)),
                    ],
                ]);
            }));

            if (in_array('email', $changes, true) && $target->activated_at === null) {
                $this->invitations->enviarPin($target, Roles::SUPERADMIN, 'SINAGUA');
            }
        }

        return ApiResponse::ok(self::present($target->refresh(), $actor));
    }

    /**
     * Solo se dan permisos que uno mismo tiene. Los que la persona ya tenía y uno no tiene se le
     * respetan (no se le quitan por accidente).
     *
     * @param  list<string>  $pedidos
     * @param  list<string>  $yaTenia
     * @return list<string>
     */
    private function permisosQuePuedeDar(User $actor, array $pedidos, array $yaTenia = []): array
    {
        $mios = SuperPermisos::de($actor);
        $ajenos = array_diff(array_intersect(SuperPermisos::todos(), $pedidos), $mios, $yaTenia);
        if ($ajenos !== []) {
            throw new ApiException('validation_error', 'Solo puede dar permisos que usted tiene.', 422, ['permisos' => ['Solo puede dar permisos que usted tiene.']]);
        }
        $respetados = array_diff($yaTenia, $mios);

        return array_values(array_intersect(SuperPermisos::todos(), array_merge($pedidos, $respetados)));
    }

    private static function present(User $u, User $actor): array
    {
        return [
            'id' => $u->id,
            'name' => $u->name,
            'email' => $u->email,
            'phone' => $u->phone,
            'status' => ! $u->is_active ? 'inactive' : ($u->activated_at === null ? 'pending' : 'active'),
            'is_me' => $u->id === $actor->id,
            'permisos' => SuperPermisos::de($u),
        ];
    }
}
