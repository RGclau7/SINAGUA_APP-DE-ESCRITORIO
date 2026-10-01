<?php

use App\Http\Controllers\Api\V1\Admin\CommunityController;
use App\Http\Controllers\Api\V1\DeviceController;
use App\Http\Controllers\Api\V1\HealthController;
use App\Http\Controllers\Api\V1\SyncController;
use Illuminate\Support\Facades\Route;

// Todas las rutas de este archivo cuelgan de /api/v1 (ver bootstrap/app.php).

Route::get('/health', HealthController::class)->name('health');

// Datos de una comunidad: la comunidad sale siempre del usuario autenticado.
Route::middleware(['auth:sanctum', 'community'])->group(function () {
    Route::post('/devices', [DeviceController::class, 'store'])->name('devices.store');

    Route::post('/sync/push', [SyncController::class, 'push'])->name('sync.push');
    Route::get('/sync/pull', [SyncController::class, 'pull'])->name('sync.pull');
});

// Superadministrador: gestiona comunidades, sin acceso a sus movimientos.
Route::middleware(['auth:sanctum', 'superadmin'])->prefix('admin')->name('admin.')->group(function () {
    Route::get('/communities', [CommunityController::class, 'index'])->name('communities.index');
    Route::post('/communities', [CommunityController::class, 'store'])->name('communities.store');
});
