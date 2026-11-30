<?php

use App\Http\Controllers\ActivarCuentaController;
use App\Http\Controllers\AvisosController;
use App\Http\Middleware\PaginaSegura;
use Illuminate\Support\Facades\Route;

Route::get('/', function () {
    return view('welcome');
});

// Documentación de la API (contrato en docs/api/openapi.yaml).
Route::view('/docs', 'docs.swagger')->name('docs.swagger');
Route::get('/docs/openapi.yaml', fn () => response()->file(base_path('docs/api/openapi.yaml'), [
    'Content-Type' => 'application/yaml; charset=UTF-8',
]))->name('docs.spec');

// Activación de cuenta con el PIN del correo (enlace del correo; misma lógica que la app).
Route::get('/activar', [ActivarCuentaController::class, 'show'])->middleware(PaginaSegura::class)->name('activar.show');
Route::post('/activar', [ActivarCuentaController::class, 'store'])->middleware(['throttle:pin', PaginaSegura::class])->name('activar.store');

// Avisos de privacidad (públicos, sin sesión): el de la plataforma, el de cada comunidad y el
// acuerdo que acepta el comité. Los enlazan el escritorio, la app móvil y la página web.
Route::middleware(['throttle:60,1', PaginaSegura::class])->group(function () {
    Route::get('/privacidad', [AvisosController::class, 'plataforma'])->name('privacidad');
    Route::get('/privacidad/comunidad/{community}', [AvisosController::class, 'comunidad'])->whereUuid('community')->name('privacidad.comunidad');
    Route::get('/acuerdo-comite', [AvisosController::class, 'acuerdo'])->name('acuerdo');
    // Cómo pedir el borrado de una cuenta (Google Play pide esta página pública).
    Route::get('/eliminar-cuenta', [AvisosController::class, 'eliminarCuenta'])->name('eliminar-cuenta');
});
