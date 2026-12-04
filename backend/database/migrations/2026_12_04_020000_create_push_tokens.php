<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

/**
 * Teléfonos que reciben notificaciones de la app móvil (Expo Push). Cada token va ligado a la
 * sesión del teléfono: al salir, al vencer la sesión o con PIN nuevo, deja de recibir avisos.
 */
return new class extends Migration
{
    public function up(): void
    {
        Schema::create('push_tokens', function (Blueprint $table) {
            $table->uuid('id')->primary();
            $table->foreignUuid('familia_session_id')->constrained('familia_sessions')->cascadeOnDelete();
            $table->string('token', 255)->unique();
            $table->timestamps();
        });
    }

    public function down(): void
    {
        Schema::dropIfExists('push_tokens');
    }
};
