<?php

use App\Http\Controllers\Api\V1\DeviceController;
use App\Http\Controllers\Api\V1\HealthController;
use App\Http\Controllers\Api\V1\SyncController;
use Illuminate\Support\Facades\Route;

// Todas las rutas de este archivo cuelgan de /api/v1 (ver bootstrap/app.php).

Route::get('/health', HealthController::class)->name('health');

Route::middleware('auth:sanctum')->group(function () {
    Route::post('/devices', [DeviceController::class, 'store'])->name('devices.store');

    Route::post('/sync/push', [SyncController::class, 'push'])->name('sync.push');
    Route::get('/sync/pull', [SyncController::class, 'pull'])->name('sync.pull');
});
