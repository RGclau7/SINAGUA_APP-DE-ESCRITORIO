<?php

use Illuminate\Support\Facades\Route;

Route::get('/', function () {
    return view('welcome');
});

// Documentación de la API (contrato en docs/api/openapi.yaml).
Route::view('/docs', 'docs.swagger')->name('docs.swagger');
Route::view('/docs/redoc', 'docs.redoc')->name('docs.redoc');
Route::get('/docs/openapi.yaml', fn () => response()->file(base_path('docs/api/openapi.yaml'), [
    'Content-Type' => 'application/yaml; charset=UTF-8',
]))->name('docs.spec');
