<?php

namespace Database\Seeders;

use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use App\Tenancy\CurrentCommunity;
use App\Users\UserChangePublisher;
use Illuminate\Database\Seeder;
use RuntimeException;

/**
 * Datos de prueba para revisar la app (ver PRUEBAS.md). Solo en entorno local:
 *   php artisan db:seed --class=DemoSeeder
 */
class DemoSeeder extends Seeder
{
    /** Contraseña de prueba de todas las cuentas de demostración. */
    public const PASSWORD = 'prueba12345';

    public function run(): void
    {
        if (! app()->environment('local', 'testing')) {
            throw new RuntimeException('DemoSeeder solo se usa en entorno local.');
        }

        $this->call(RoleSeeder::class);

        app(CurrentCommunity::class)->runAsSystem(function () {
            $this->user('superadmin@sinagua.test', 'Superadministrador', Roles::SUPERADMIN, null);

            $sanIsidro = Community::firstOrCreate(['name' => 'San Isidro (prueba)']);
            $this->user('admin@sanisidro.test', 'Administradora San Isidro', Roles::ADMIN, $sanIsidro);
            $this->user('cobrador@sanisidro.test', 'Cobrador San Isidro', Roles::COBRADOR, $sanIsidro);

            $canada = Community::firstOrCreate(['name' => 'La Cañada (prueba)']);
            $this->user('admin@lacanada.test', 'Administrador La Cañada', Roles::ADMIN, $canada);
        });
    }

    private function user(string $email, string $name, string $role, ?Community $community): void
    {
        $user = User::firstOrNew(['email' => $email]);
        // Volver a correr el seeder reactiva las cuentas y quita bloqueos de intentos fallidos.
        $user->fill(['name' => $name, 'password' => self::PASSWORD, 'is_active' => true]);
        $user->forceFill(['failed_login_attempts' => 0, 'locked_until' => null]);
        $user->community_id = $community?->id;
        $user->save();
        $user->syncRoles([$role]);

        // Para que los equipos de la comunidad lo vean en la pantalla de usuarios.
        if ($community !== null) {
            app(UserChangePublisher::class)->publish($user, 'create');
        }
    }
}
