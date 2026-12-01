<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\Accounts\AccountInvitations;
use App\Exceptions\ApiException;
use App\Models\AuditLog;
use App\Support\PersonData;
use App\Http\Controllers\Controller;
use App\Models\Roles;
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
            ->orderBy('name')->get(['id', 'name', 'email', 'phone', 'is_active', 'activated_at', 'created_at']));

        return ApiResponse::ok($users->map(fn (User $u) => [
            'id' => $u->id,
            'name' => $u->name,
            'email' => $u->email,
            'phone' => $u->phone,
            'status' => ! $u->is_active ? 'inactive' : ($u->activated_at === null ? 'pending' : 'active'),
            'is_me' => $u->id === $request->user()->id,
        ])->values()->all());
    }

    public function store(Request $request): JsonResponse
    {
        $input = $request->all();
        if (isset($input['email']) && is_string($input['email'])) {
            $input['email'] = mb_strtolower(trim($input['email']));
        }
        $data = Validator::make($input, [
            'name' => ['required', 'string', 'min:3', 'max:160'],
            'email' => ['required', 'email', 'max:190'],
            'pin' => ['required', 'string'],
        ], [
            'name.required' => 'Escriba el nombre completo.',
            'name.min' => 'Escriba el nombre completo.',
            'email.required' => 'Escriba el correo.',
            'email.email' => 'El correo no es válido.',
            'pin.required' => 'Escriba su PIN de seguridad.',
        ])->validate();

        $this->pin->verify($request->user(), $data['pin']);
        $user = $this->invitations->inviteSuperAdmin($data['name'], $data['email'], $request->user());

        return ApiResponse::ok([
            'id' => $user->id,
            'name' => $user->name,
            'email' => $user->email,
            'phone' => null,
            'status' => 'pending',
            'is_me' => false,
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
        ], [
            'name.required' => 'Escriba el nombre completo.',
            'name.min' => 'Escriba el nombre completo.',
            'email.required' => 'Escriba el correo.',
            'email.email' => 'El correo no es válido.',
            'email.unique' => 'Ese correo ya está registrado.',
            'phone.regex' => 'El teléfono debe tener 10 dígitos.',
            'pin.required' => 'Escriba su PIN de seguridad.',
        ])->validate();

        $actor = $request->user();
        $this->pin->verify($actor, $data['pin']);

        $before = ['name' => $target->name, 'email' => $target->email, 'phone' => $target->phone];
        $after = [
            'name' => preg_replace('/\s+/u', ' ', trim($data['name'])),
            'email' => $data['email'],
            'phone' => ($data['phone'] ?? '') === '' ? null : $data['phone'],
        ];
        $changes = array_filter(array_keys($after), fn ($k) => $before[$k] !== $after[$k]);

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

        $target->refresh();

        return ApiResponse::ok([
            'id' => $target->id,
            'name' => $target->name,
            'email' => $target->email,
            'phone' => $target->phone,
            'status' => ! $target->is_active ? 'inactive' : ($target->activated_at === null ? 'pending' : 'active'),
            'is_me' => $target->id === $actor->id,
        ]);
    }
}
