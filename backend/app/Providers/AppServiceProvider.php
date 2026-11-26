<?php

namespace App\Providers;

use App\Auth\AccessRules;
use App\Auth\Assignments;
use App\Auth\Jwt\JwtGuard;
use App\Auth\Jwt\JwtService;
use App\Cobradores\DbAssignments;
use App\Cobranza\CobranzaService;
use App\Cuotas\CargoDebts;
use App\Cuotas\CuotasPublisher;
use App\Entregas\EntregasService;
use App\Gastos\GastosService;
use App\Ingresos\IngresosService;
use App\Models\Cargo;
use App\Models\Entrega;
use App\Models\Gasto;
use App\Models\Ingreso;
use App\Models\Pago;
use App\Movements\MovementRegistry;
use App\Movements\MovementVoided;
use App\Padron\Debts;
use App\Padron\PadronPublisher;
use App\Support\Search;
use App\Tenancy\CurrentCommunity;
use Illuminate\Cache\RateLimiting\Limit;
use Illuminate\Database\Eloquent\Builder;
use Illuminate\Database\Events\ConnectionEstablished;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Http\Request;
use Illuminate\Support\Facades\Auth;
use Illuminate\Support\Facades\Event;
use Illuminate\Support\Facades\RateLimiter;
use Illuminate\Support\ServiceProvider;
use Illuminate\Support\Str;

class AppServiceProvider extends ServiceProvider
{
    /**
     * Register any application services.
     */
    public function register(): void
    {
        $this->app->singleton(CurrentCommunity::class);
        $this->app->singleton(JwtService::class);
        // Viviendas asignadas a cada cobrador (M6).
        $this->app->bind(Assignments::class, DbAssignments::class);
        $this->app->singleton(MovementRegistry::class);
        // Adeudo = cargos sin anular; M7 restará los pagos.
        $this->app->bind(Debts::class, CargoDebts::class);
        $this->app->singleton(CuotasPublisher::class);
        $this->app->singleton(CobranzaService::class);
        $this->app->singleton(PadronPublisher::class);
    }

    /**
     * Bootstrap any application services.
     */
    public function boot(): void
    {
        // Búsquedas sin acentos ni mayúsculas (whereSearch): en SQLite hace falta translate().
        Builder::macro('whereSearch', function (string $column, string $text) {
            return Search::where($this, $column, $text);
        });
        Builder::macro('orWhereSearch', function (string $column, string $text) {
            return Search::where($this, $column, $text, true);
        });
        Event::listen(ConnectionEstablished::class,
            fn ($e) => Search::registerSqliteFunctions($e->connection));

        // Guard "jwt": valida el Bearer JWT y su sesión (vida máxima e inactividad de 30 min).
        Auth::viaRequest('jwt', fn (Request $request) => app(JwtGuard::class)($request));

        AccessRules::register();

        // Cargos: se anulan con /movements/cargos/{id}/void y el cambio baja a los equipos.
        $this->app->afterResolving(MovementRegistry::class, function (MovementRegistry $r) {
            $r->register(Cargo::ENTITY, Cargo::class);
            $r->register(Pago::ENTITY, Pago::class);
            $r->register(Ingreso::ENTITY, Ingreso::class);
            $r->register(Gasto::ENTITY, Gasto::class);
            $r->register(Entrega::ENTITY, Entrega::class);
        });
        Event::listen(MovementVoided::class, function (MovementVoided $event) {
            match (true) {
                $event->movement instanceof Cargo => app(CuotasPublisher::class)->publish($event->movement, 'void'),
                // Al anular un pago sus cargos vuelven a quedar por pagar (se calcula al consultar).
                $event->movement instanceof Pago => app(CobranzaService::class)->publish($event->movement, 'void'),
                // Al anular un ingreso baja el saldo de su categoría.
                $event->movement instanceof Ingreso => app(IngresosService::class)->publish($event->movement, 'void'),
                // Al anular un gasto, el dinero vuelve a su fondo.
                $event->movement instanceof Gasto => app(GastosService::class)->publish($event->movement, 'void'),
                // Al anular una entrega, sus recibos vuelven a quedar por entregar.
                $event->movement instanceof Entrega => app(EntregasService::class)->publish($event->movement, 'void'),
                default => null,
            };
        });

        // Columnas de anulación para las tablas de movimientos: $table->voidable();
        Blueprint::macro('voidable', function () {
            /** @var Blueprint $this */
            $this->timestamp('voided_at')->nullable();
            $this->uuid('voided_by')->nullable();
            $this->text('void_reason')->nullable();
        });

        // Freno general por IP para el login (el bloqueo por cuenta está en LoginService).
        // API pública de la página web: suficiente para construir el sitio, no para abusar.
        RateLimiter::for('publico', fn (Request $request) => Limit::perMinute(60)->by('publico:'.$request->ip()));
        RateLimiter::for('login', fn (Request $request) => Limit::perMinute(30)->by($request->ip()));
        // PIN de seguridad, PIN de activación y códigos: además del bloqueo por intentos de cada uno.
        // App móvil: freno general por IP. El bloqueo tras 5 PIN incorrectos de un mismo correo
        // está en App\FamiliaApp\AppLoginLock; este límite es más alto para que se vea ese aviso.
        // Se cuenta por correo + IP: varias familias que entran desde el mismo Wi-Fi (una
        // comunidad con un solo internet, una exposición) no se bloquean entre sí. El tope por IP
        // sola queda alto (30 por minuto, 300 por hora), solo contra alguien que pruebe muchos correos.
        RateLimiter::for('familia-pin', function (Request $request) {
            $correo = Str::lower(trim((string) $request->input('email')));

            return [
                Limit::perMinute(10)->by('familia-pin:m:'.$request->ip().'|'.$correo),
                Limit::perHour(20)->by('familia-pin:h:'.$request->ip().'|'.$correo),
                Limit::perMinute(30)->by('familia-pin:ip:m:'.$request->ip()),
                Limit::perHour(300)->by('familia-pin:ip:h:'.$request->ip()),
            ];
        });
        // Reportes desde la app: que nadie llene la bandeja del comité.
        RateLimiter::for('app-reportes', fn (Request $request) => Limit::perHour(10)->by('app-reportes:'.$request->bearerToken()));
        // Chat de los reportes: conversación normal, pero sin inundar.
        RateLimiter::for('app-mensajes', fn (Request $request) => Limit::perMinute(30)->by('app-mensajes:'.$request->bearerToken()));
        RateLimiter::for('pin', fn (Request $request) => Limit::perMinute(10)->by($request->user()?->id ?: $request->ip()));
    }
}
