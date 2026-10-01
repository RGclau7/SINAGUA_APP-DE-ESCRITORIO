<?php

use App\Http\Controllers\Api\V1\Admin\CommunityController;
use App\Http\Controllers\Api\V1\AuthController;
use App\Http\Controllers\Api\V1\DeviceController;
use App\Http\Controllers\Api\V1\HealthController;
use App\Http\Controllers\Api\V1\SyncController;
use Illuminate\Support\Facades\Route;

// Todas las rutas de este archivo cuelgan de /api/v1 (ver bootstrap/app.php).

Route::get('/health', HealthController::class)->name('health');

Route::post('/auth/login', [AuthController::class, 'login'])->middleware('throttle:login')->name('auth.login');

Route::middleware(['auth:sanctum', 'active'])->group(function () {
    Route::get('/auth/me', [AuthController::class, 'me'])->name('auth.me');
    Route::post('/auth/logout', [AuthController::class, 'logout'])->name('auth.logout');

    // Datos de una comunidad: la comunidad sale siempre del usuario autenticado.
    Route::middleware('community')->group(function () {
        Route::post('/devices', [DeviceController::class, 'store'])->name('devices.store');

        Route::post('/sync/push', [SyncController::class, 'push'])->name('sync.push');
        Route::get('/sync/pull', [SyncController::class, 'pull'])->name('sync.pull');
    });

    // Superadministrador: gestiona comunidades, sin acceso a sus movimientos.
    Route::middleware('superadmin')->prefix('admin')->name('admin.')->group(function () {
        Route::get('/communities', [CommunityController::class, 'index'])->name('communities.index');
        Route::post('/communities', [CommunityController::class, 'store'])->name('communities.store');
    });
});
