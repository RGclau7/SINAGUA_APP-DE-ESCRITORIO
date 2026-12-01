<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\Accounts\AccountInvitations;
use App\Http\Controllers\Controller;
use App\Models\Roles;
use App\Models\User;
use App\Security\SecurityPin;
use App\Support\ApiResponse;
use App\Tenancy\CurrentCommunity;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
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
            ->orderBy('name')->get(['id', 'name', 'email', 'is_active', 'activated_at', 'created_at']));

        return ApiResponse::ok($users->map(fn (User $u) => [
            'id' => $u->id,
            'name' => $u->name,
            'email' => $u->email,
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
            'status' => 'pending',
            'is_me' => false,
            'expires_hours' => (int) config('sinagua.codes.activation_hours'),
        ], 201);
    }
}
