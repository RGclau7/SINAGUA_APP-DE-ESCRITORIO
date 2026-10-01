<?php

namespace App\Http\Controllers\Api\V1\Admin;

use App\Http\Controllers\Controller;
use App\Models\AuditLog;
use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use App\Support\ApiResponse;
use App\Tenancy\CurrentCommunity;
use App\Users\UserChangePublisher;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\DB;
use Illuminate\Validation\Rules\Password;
use Spatie\Permission\Models\Role;

/**
 * Solo superadministrador: alta de comunidades y de su primer administrador.
 * No expone movimientos de ninguna comunidad.
 */
class CommunityController extends Controller
{
    public function __construct(
        private readonly CurrentCommunity $context,
        private readonly UserChangePublisher $publisher,
    ) {}

    public function index(): JsonResponse
    {
        return ApiResponse::ok(
            Community::query()->orderBy('name')->get()->map(fn (Community $c) => $this->present($c))->all()
        );
    }

    public function store(Request $request): JsonResponse
    {
        $data = $request->validate([
            'name' => ['required', 'string', 'max:160', 'unique:communities,name'],
            'admin.name' => ['required', 'string', 'max:160'],
            'admin.email' => ['required', 'email', 'max:190', 'unique:users,email'],
            'admin.password' => ['required', Password::min(10)],
        ]);

        [$community, $admin] = DB::transaction(fn () => $this->context->runAsSystem(function () use ($data, $request) {
            $community = Community::create(['name' => $data['name']]);

            $admin = new User([
                'name' => $data['admin']['name'],
                'email' => $data['admin']['email'],
                'password' => $data['admin']['password'],
            ]);
            $admin->community_id = $community->id;
            $admin->save();
            $admin->assignRole(Role::findOrCreate(Roles::ADMIN, 'web'));

            AuditLog::record('community.created', [
                'community_id' => $community->id,
                'user_id' => $request->user()->id,
                'entity' => 'communities',
                'entity_id' => $community->id,
                'data' => ['name' => $community->name, 'admin_id' => $admin->id, 'admin_email' => $admin->email],
            ]);

            // Para que los equipos de la comunidad lo reciban en su primera sincronización.
            $this->publisher->publish($admin, 'create');

            return [$community, $admin];
        }));

        return ApiResponse::ok([
            ...$this->present($community),
            'admin' => ['id' => $admin->id, 'name' => $admin->name, 'email' => $admin->email],
        ], 201);
    }

    private function present(Community $community): array
    {
        return [
            'id' => $community->id,
            'name' => $community->name,
            'is_active' => $community->is_active,
        ];
    }
}
