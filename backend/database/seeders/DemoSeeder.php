<?php

namespace Database\Seeders;

use App\Models\Community;
use App\Models\Roles;
use App\Models\User;
use App\Support\PersonData;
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
            $this->user('superadmin@sinagua.test', ['Comité', 'Superadministrador', null, '4151000000', 'Oficina del comité'], Roles::SUPERADMIN, null);

            $sanIsidro = Community::updateOrCreate(['name' => 'San Isidro (prueba)'], [
                'state' => 'Guanajuato', 'municipality' => 'San Miguel de Allende',
                'locality' => 'San Isidro, camino al pozo s/n', 'contact_phone' => '4151234567',
            ]);
            $this->user('admin@sanisidro.test', ['Ana María', 'López', 'Hernández', '4151112233', 'Calle del Pozo 12, San Isidro'], Roles::ADMIN, $sanIsidro);
            $this->user('cobrador@sanisidro.test', ['José', 'Martínez', 'Ruiz', '4152223344', 'Callejón Real 4, San Isidro'], Roles::COBRADOR, $sanIsidro);

            $canada = Community::updateOrCreate(['name' => 'La Cañada (prueba)'], [
                'state' => 'Guanajuato', 'municipality' => 'San Miguel de Allende',
                'locality' => 'La Cañada de la Virgen, km 3', 'contact_phone' => '4157654321',
            ]);
            $this->user('admin@lacanada.test', ['Pedro', 'García', null, '4153334455', 'Av. Principal 8, La Cañada'], Roles::ADMIN, $canada);
        });
    }

    /**
     * @param  array{0: string, 1: string, 2: ?string, 3: string, 4: string}  $person  nombre(s), apellidos, teléfono, dirección
     */
    private function user(string $email, array $person, string $role, ?Community $community): void
    {
        [$given, $paternal, $maternal, $phone, $address] = $person;
        $user = User::firstOrNew(['email' => $email]);
        // Volver a correr el seeder reactiva las cuentas y quita bloqueos de intentos fallidos.
        $user->fill([
            'name' => PersonData::fullName($given, $paternal, $maternal),
            'given_names' => $given, 'paternal_surname' => $paternal, 'maternal_surname' => $maternal,
            'phone' => $phone, 'address' => $address,
            'password' => self::PASSWORD, 'is_active' => true,
        ]);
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
