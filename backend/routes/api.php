<?php

use App\Http\Controllers\Api\V1\ActivationController;
use App\Http\Controllers\Api\V1\Admin\CommunityController;
use App\Http\Controllers\Api\V1\Admin\SuperAdminController;
use App\Http\Controllers\Api\V1\Admin\EstadisticasController;
use App\Http\Controllers\Api\V1\AjustesController;
use App\Http\Controllers\Api\V1\AuditLogController;
use App\Http\Controllers\Api\V1\AuthController;
use App\Http\Controllers\Api\V1\AutorizacionesController;
use App\Http\Controllers\Api\V1\CobradoresController;
use App\Http\Controllers\Api\V1\CobranzaController;
use App\Http\Controllers\Api\V1\CuotasController;
use App\Http\Controllers\Api\V1\DeviceController;
use App\Http\Controllers\Api\V1\EntregasController;
use App\Http\Controllers\Api\V1\FamiliaAppController;
use App\Http\Controllers\Api\V1\GastosController;
use App\Http\Controllers\Api\V1\HealthController;
use App\Http\Controllers\Api\V1\LegalController;
use App\Http\Controllers\Api\V1\IngresosController;
use App\Http\Controllers\Api\V1\MovementController;
use App\Http\Controllers\Api\V1\PerfilController;
use App\Http\Controllers\Api\V1\PadronController;
use App\Http\Controllers\Api\V1\PersonalAppController;
use App\Http\Controllers\Api\V1\PublicoController;
use App\Http\Controllers\Api\V1\RoleController;
use App\Http\Controllers\Api\V1\SyncController;
use App\Http\Controllers\Api\V1\UserController;
use App\Models\Permissions;
use Illuminate\Support\Facades\Route;

// Todas las rutas de este archivo cuelgan de /api/v1 (ver bootstrap/app.php).

Route::get('/health', HealthController::class)->name('health');

// Página web pública: solo totales de las comunidades que decidieron publicar. Sin sesión.
Route::middleware('throttle:publico')->prefix('publico')->name('publico.')->group(function () {
    Route::get('/comunidades', [PublicoController::class, 'comunidades'])->name('comunidades');
    Route::get('/comunidades/{slug}/foto', [PublicoController::class, 'foto'])->where('slug', '[a-z0-9-]{1,90}')->name('comunidades.foto');
});

Route::post('/auth/login', [AuthController::class, 'login'])->middleware('throttle:login')->name('auth.login');

// Primer acceso de una cuenta dada de alta por correo (PIN + contraseña + foto).
// App móvil: familias, administradores y cobradores entran solo con su PIN de 6 números.
Route::middleware('throttle:familia-pin')->group(function () {
    Route::post('/app/entrar', [FamiliaAppController::class, 'entrar'])->name('app.entrar');
    Route::post('/app/pedir-pin', [FamiliaAppController::class, 'pedirPin'])->name('app.pedir-pin');
});
Route::middleware('app')->group(function () {
    Route::get('/app/yo', [FamiliaAppController::class, 'yo'])->name('app.yo');
    Route::post('/app/salir', [FamiliaAppController::class, 'salir'])->name('app.salir');
    Route::post('/app/legal/aceptar', [FamiliaAppController::class, 'aceptarAviso'])->name('app.legal.aceptar');
    Route::get('/app/finanzas', [FamiliaAppController::class, 'finanzas'])->middleware('legal')->name('app.finanzas');
    Route::post('/app/tiempo-real/auth', [FamiliaAppController::class, 'autorizarCanal'])->middleware('legal')->name('app.tiempo-real.auth');
    Route::post('/app/push-token', [FamiliaAppController::class, 'registrarPush'])->middleware('throttle:app-mensajes')->name('app.push-token');
    Route::delete('/app/push-token', [FamiliaAppController::class, 'quitarPush'])->name('app.push-token.destroy');
});
Route::middleware(['app:familia', 'legal'])->group(function () {
    Route::get('/app/cuenta', [FamiliaAppController::class, 'cuenta'])->name('app.cuenta');
    Route::get('/app/recibos', [FamiliaAppController::class, 'recibos'])->name('app.recibos');
    Route::get('/app/reportes', [FamiliaAppController::class, 'reportes'])->name('app.reportes');
    Route::post('/app/reportes', [FamiliaAppController::class, 'crearReporte'])->middleware('throttle:app-reportes')->name('app.reportes.store');
    Route::get('/app/reportes/{id}/foto', [FamiliaAppController::class, 'fotoReporte'])->whereUuid('id')->name('app.reportes.foto');
    Route::get('/app/reportes/{id}/mensajes', [FamiliaAppController::class, 'mensajes'])->whereUuid('id')->name('app.reportes.mensajes');
    Route::post('/app/reportes/{id}/recibido', [FamiliaAppController::class, 'recibido'])->whereUuid('id')->name('app.reportes.recibido');
    Route::post('/app/reportes/{id}/mensajes', [FamiliaAppController::class, 'enviarMensaje'])->whereUuid('id')->middleware('throttle:app-mensajes')->name('app.reportes.mensajes.store');
});
Route::middleware(['app:personal', 'legal'])->prefix('app/personal')->name('app.personal.')->group(function () {
    Route::get('/foto', [PersonalAppController::class, 'miFoto'])->name('foto');
    Route::get('/reportes', [PersonalAppController::class, 'reportes'])->name('reportes');
    Route::get('/reportes/{id}/foto', [PersonalAppController::class, 'foto'])->whereUuid('id')->name('reportes.foto');
    Route::post('/reportes/{id}/responder', [PersonalAppController::class, 'responder'])->whereUuid('id')->name('reportes.responder');
    Route::get('/reportes/{id}/mensajes', [PersonalAppController::class, 'mensajes'])->whereUuid('id')->name('reportes.mensajes');
    Route::post('/reportes/{id}/recibido', [PersonalAppController::class, 'recibido'])->whereUuid('id')->name('reportes.recibido');
    Route::post('/reportes/{id}/mensajes', [PersonalAppController::class, 'enviarMensaje'])->whereUuid('id')->middleware('throttle:app-mensajes')->name('reportes.mensajes.store');
});
Route::post('/activation', ActivationController::class)->middleware('throttle:pin')->name('activation');

// auth:api = middleware JWT (App\Auth\Jwt\JwtGuard); active = el usuario sigue activo.
Route::middleware(['auth:api', 'active'])->group(function () {
    Route::get('/auth/me', [AuthController::class, 'me'])->name('auth.me');
    Route::get('/perfil', [PerfilController::class, 'show'])->name('perfil.show');
    Route::get('/perfil/foto', [PerfilController::class, 'foto'])->name('perfil.foto');
    Route::post('/auth/refresh', [AuthController::class, 'refresh'])->name('auth.refresh');
    Route::post('/auth/logout', [AuthController::class, 'logout'])->name('auth.logout');
    Route::post('/legal/aceptar', [LegalController::class, 'aceptar'])->name('legal.aceptar');

    // Datos de una comunidad: la comunidad sale siempre del usuario autenticado. Antes, el aviso
    // de privacidad (y el acuerdo del comité) deben estar aceptados.
    Route::middleware(['legal', 'community'])->group(function () {
        Route::post('/devices', [DeviceController::class, 'store'])->name('devices.store');

        Route::post('/sync/push', [SyncController::class, 'push'])->name('sync.push');
        Route::get('/sync/pull', [SyncController::class, 'pull'])->name('sync.pull');

        // Bitácora (M3): solo lectura, para quien tiene bitacora.consultar.
        Route::middleware('perm:'.Permissions::BITACORA_CONSULTAR)->group(function () {
            Route::get('/audit-logs', [AuditLogController::class, 'index'])->name('audit-logs.index');
            Route::get('/audit-logs/verify', [AuditLogController::class, 'verify'])->name('audit-logs.verify');
            // Verificación en segundo plano (cola + worker): 202 al pedirla, luego se consulta.
            Route::post('/audit-logs/verify-async', [AuditLogController::class, 'verifyAsync'])->name('audit-logs.verify-async');
            Route::get('/audit-logs/verify-async', [AuditLogController::class, 'verifyStatus'])->name('audit-logs.verify-status');
        });

        // Anulación de movimientos (M3): solo quien tiene movimientos.anular.
        Route::post('/movements/{entity}/{id}/void', [MovementController::class, 'void'])
            ->middleware('perm:'.Permissions::MOVIMIENTOS_ANULAR)->whereUuid('id')->name('movements.void');

        // Padrón (M4): viviendas, familias y habitantes. Registrar y corregir: padron.gestionar
        // o padron.registrar (cobrador); dar de baja y reactivar: solo padron.gestionar.
        Route::middleware('perm:'.Permissions::PADRON_GESTIONAR)->prefix('padron')->name('padron.')->group(function () {
            $entity = 'viviendas|familias|habitantes';
            Route::post('/{entity}/{id}/deactivate', [PadronController::class, 'deactivate'])->where('entity', $entity)->whereUuid('id')->name('deactivate');
            Route::post('/{entity}/{id}/activate', [PadronController::class, 'activate'])->where('entity', $entity)->whereUuid('id')->name('activate');
        });
        Route::middleware('perm:'.Permissions::PADRON_GESTIONAR.','.Permissions::PADRON_REGISTRAR)->prefix('padron')->name('padron.')->group(function () {
            $entity = 'viviendas|familias|habitantes';
            Route::post('/registro', [PadronController::class, 'register'])->name('register');
            Route::post('/familias/{id}/pin', [PadronController::class, 'resendPin'])->whereUuid('id')->middleware('throttle:pin')->name('familias.pin');
            Route::get('/{entity}', [PadronController::class, 'index'])->where('entity', $entity)->name('index');
            Route::post('/{entity}', [PadronController::class, 'store'])->where('entity', $entity)->name('store');
            Route::get('/{entity}/{id}', [PadronController::class, 'show'])->where('entity', $entity)->whereUuid('id')->name('show');
            Route::patch('/{entity}/{id}', [PadronController::class, 'update'])->where('entity', $entity)->whereUuid('id')->name('update');
        });

        // Ajustes de cobro: los ve toda la comunidad; los cambia el administrador.
        Route::get('/ajustes', [AjustesController::class, 'show'])->name('ajustes.show');
        Route::patch('/ajustes', [AjustesController::class, 'update'])->middleware('perm:'.Permissions::PADRON_GESTIONAR)->name('ajustes.update');
        Route::get('/ajustes/foto', [AjustesController::class, 'verFoto'])->name('ajustes.foto.show');
        Route::post('/ajustes/foto', [AjustesController::class, 'subirFoto'])->middleware('perm:'.Permissions::PADRON_GESTIONAR)->name('ajustes.foto');
        Route::delete('/ajustes/foto', [AjustesController::class, 'quitarFoto'])->middleware('perm:'.Permissions::PADRON_GESTIONAR)->name('ajustes.foto.destroy');

        // Cuotas y cargos (M5): quien gestiona padrón y cuotas (administrador).
        Route::middleware('perm:'.Permissions::PADRON_GESTIONAR)->group(function () {
            Route::get('/cuotas', [CuotasController::class, 'index'])->name('cuotas.index');
            Route::post('/cuotas', [CuotasController::class, 'store'])->name('cuotas.store');
            Route::patch('/cuotas/{id}', [CuotasController::class, 'update'])->whereUuid('id')->name('cuotas.update');
            Route::get('/periodos', [CuotasController::class, 'periodos'])->name('periodos.index');
            Route::post('/periodos/generar', [CuotasController::class, 'generate'])->name('periodos.generate');
            Route::get('/periodos/{id}/cargos', [CuotasController::class, 'cargos'])->whereUuid('id')->name('periodos.cargos');
            Route::get('/familias/{id}/cargos', [CuotasController::class, 'familia'])->whereUuid('id')->name('familias.cargos');
            Route::get('/multas', [CuotasController::class, 'multas'])->name('multas.index');
            Route::post('/multas', [CuotasController::class, 'storeMulta'])->name('multas.store');
        });

        // Cobradores y asignación de viviendas (M6): quien gestiona usuarios y cobradores.
        Route::middleware('perm:'.Permissions::USUARIOS_GESTIONAR)->group(function () {
            Route::get('/cobradores', [CobradoresController::class, 'index'])->name('cobradores.index');
            Route::get('/asignaciones', [CobradoresController::class, 'asignaciones'])->name('asignaciones.index');
            Route::post('/asignaciones', [CobradoresController::class, 'store'])->name('asignaciones.store');
            Route::post('/asignaciones/reasignar', [CobradoresController::class, 'reassign'])->name('asignaciones.reassign');
            Route::post('/asignaciones/{id}/end', [CobradoresController::class, 'end'])->whereUuid('id')->name('asignaciones.end');
        });
        // El cobrador consulta sus viviendas asignadas.
        Route::get('/mis-viviendas', [CobradoresController::class, 'mine'])
            ->middleware('perm:'.Permissions::PADRON_CONSULTAR_ASIGNADAS)->name('mis-viviendas');

        // Cobranza (M7): administrador (todas las viviendas) y cobrador (las asignadas).
        Route::middleware('perm:'.Permissions::COBROS_REGISTRAR.','.Permissions::COBROS_REGISTRAR_ASIGNADAS)->group(function () {
            Route::get('/cobranza/buscar', [CobranzaController::class, 'buscar'])->name('cobranza.buscar');
            Route::get('/cobranza/familias/{id}', [CobranzaController::class, 'estado'])->whereUuid('id')->name('cobranza.estado');
            Route::get('/pagos', [CobranzaController::class, 'index'])->name('pagos.index');
            Route::post('/pagos', [CobranzaController::class, 'store'])->name('pagos.store');
        });

        // Ingresos extras (M8) y gastos (M9): categorías (fondos), lo que entra y lo que sale.
        Route::middleware('perm:'.Permissions::INGRESOS_GASTOS_REGISTRAR)->group(function () {
            Route::get('/ingresos/categorias', [IngresosController::class, 'categorias'])->name('ingresos.categorias.index');
            // Los fondos (categorías) los crea y cambia solo el administrador.
            Route::post('/ingresos/categorias', [IngresosController::class, 'storeCategoria'])->middleware('perm:'.Permissions::PADRON_GESTIONAR)->name('ingresos.categorias.store');
            Route::patch('/ingresos/categorias/{id}', [IngresosController::class, 'updateCategoria'])->middleware('perm:'.Permissions::PADRON_GESTIONAR)->whereUuid('id')->name('ingresos.categorias.update');

            // El cobrador canjea el código del administrador para un gasto que pasa el tope.
            Route::post('/autorizaciones/canjear', [AutorizacionesController::class, 'redeem'])->middleware('throttle:pin')->name('autorizaciones.redeem');
            Route::get('/ingresos', [IngresosController::class, 'index'])->name('ingresos.index');
            Route::post('/ingresos', [IngresosController::class, 'store'])->name('ingresos.store');

            // Gastos (M9): cada uno sale de un fondo; el comprobante se sube aparte.
            Route::get('/fondos', [GastosController::class, 'fondos'])->name('fondos.index');
            Route::get('/gastos', [GastosController::class, 'index'])->name('gastos.index');
            Route::post('/gastos', [GastosController::class, 'store'])->name('gastos.store');
            Route::post('/gastos/{id}/comprobante', [GastosController::class, 'uploadComprobante'])->whereUuid('id')->name('gastos.comprobante.store');
            Route::get('/gastos/{id}/comprobante', [GastosController::class, 'downloadComprobante'])->whereUuid('id')->name('gastos.comprobante.show');
        });

        // Autorizaciones de gastos del cobrador (Fase 3): las genera el administrador.
        Route::middleware('perm:'.Permissions::EGRESOS_AUTORIZAR)->group(function () {
            Route::get('/autorizaciones', [AutorizacionesController::class, 'index'])->name('autorizaciones.index');
            Route::post('/autorizaciones', [AutorizacionesController::class, 'store'])->name('autorizaciones.store');
        });

        // Entregas y cortes (M10): cada quien ve su corte; quien confirma dinero, todos.
        Route::middleware('perm:'.Permissions::DINERO_CONFIRMAR.','.Permissions::CORTES_GENERAR_PROPIO)->group(function () {
            Route::get('/cortes', [EntregasController::class, 'cortes'])->name('cortes.index');
            Route::get('/cortes/{cobradorId}', [EntregasController::class, 'corte'])->whereUuid('cobradorId')->name('cortes.show');
            Route::get('/entregas', [EntregasController::class, 'index'])->name('entregas.index');
        });
        Route::post('/entregas', [EntregasController::class, 'store'])->middleware('perm:'.Permissions::DINERO_CONFIRMAR)->name('entregas.store');

        // Usuarios y permisos (M2): solo quien tiene usuarios.gestionar (administrador).
        Route::middleware('perm:'.Permissions::USUARIOS_GESTIONAR)->group(function () {
            Route::get('/roles', [RoleController::class, 'index'])->name('roles.index');
            Route::get('/users', [UserController::class, 'index'])->name('users.index');
            Route::post('/users', [UserController::class, 'store'])->name('users.store');
            Route::get('/users/{id}', [UserController::class, 'show'])->whereUuid('id')->name('users.show');
            Route::patch('/users/{id}', [UserController::class, 'update'])->whereUuid('id')->name('users.update');
            Route::post('/users/{id}/activate', [UserController::class, 'activate'])->whereUuid('id')->name('users.activate');
            Route::post('/users/{id}/deactivate', [UserController::class, 'deactivate'])->whereUuid('id')->name('users.deactivate');
        });
    });

    // Superadministrador: gestiona comunidades, sin acceso a sus movimientos.
    Route::middleware('superadmin')->prefix('admin')->name('admin.')->group(function () {
        Route::get('/communities', [CommunityController::class, 'index'])->name('communities.index');
        Route::post('/communities', [CommunityController::class, 'store'])->middleware('superperm:comunidades.alta')->name('communities.store');
        Route::get('/communities/{id}', [CommunityController::class, 'show'])->whereUuid('id')->name('communities.show');
        Route::get('/communities/{id}/estadisticas', [EstadisticasController::class, 'show'])->whereUuid('id')->middleware('superperm:estadisticas')->name('communities.estadisticas');
        Route::get('/estadisticas', [EstadisticasController::class, 'index'])->middleware('superperm:estadisticas')->name('estadisticas');
        Route::get('/communities/{id}/users', [CommunityController::class, 'users'])->whereUuid('id')->name('communities.users');
        Route::post('/communities/{id}/invitations', [CommunityController::class, 'invite'])->whereUuid('id')->middleware('superperm:comunidades.administrador')->name('communities.invitations');
        Route::post('/communities/{id}/admin', [CommunityController::class, 'changeAdmin'])->whereUuid('id')->middleware(['superperm:comunidades.administrador', 'throttle:pin'])->name('communities.admin');
        Route::post('/communities/{id}/activate', [CommunityController::class, 'activate'])->whereUuid('id')->middleware(['superperm:comunidades.activar', 'throttle:pin'])->name('communities.activate');
        Route::post('/communities/{id}/deactivate', [CommunityController::class, 'deactivate'])->whereUuid('id')->middleware(['superperm:comunidades.activar', 'throttle:pin'])->name('communities.deactivate');
        Route::get('/superadmins', [SuperAdminController::class, 'index'])->name('superadmins.index');
        Route::post('/superadmins', [SuperAdminController::class, 'store'])->middleware(['superperm:superadmins', 'throttle:pin'])->name('superadmins.store');
        Route::patch('/superadmins/{id}', [SuperAdminController::class, 'update'])->whereUuid('id')->middleware('throttle:pin')->name('superadmins.update');
        Route::get('/bitacora', [\App\Http\Controllers\Api\V1\Admin\SuperBitacoraController::class, 'index'])->middleware('superperm:bitacora')->name('bitacora');
        Route::get('/security-pin', [CommunityController::class, 'pinStatus'])->name('security-pin.show');
        Route::put('/security-pin', [CommunityController::class, 'setPin'])->middleware('throttle:pin')->name('security-pin.update');
    });
});
