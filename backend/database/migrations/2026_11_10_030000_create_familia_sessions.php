<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    /**
     * Sesiones de la app móvil de las familias (entran solo con su PIN).
     *
     * El token que recibe el teléfono nunca se guarda: solo su huella SHA-256 (token_hash).
     * Se puede cerrar antes de que venza (salir, familia dada de baja o PIN nuevo).
     */
    public function up(): void
    {
        Schema::create('familia_sessions', function (Blueprint $table) {
            $table->uuid('id')->primary();
            $table->foreignUuid('familia_id')->constrained('familias')->cascadeOnDelete();
            $table->string('token_hash', 64)->unique();
            $table->string('ip', 45)->nullable();
            $table->string('user_agent', 255)->nullable();
            $table->timestamp('last_used_at')->nullable();
            $table->timestamp('expires_at')->index();
            $table->timestamp('revoked_at')->nullable();
            $table->timestamps();

            $table->index(['familia_id', 'revoked_at']);
        });
    }

    public function down(): void
    {
        Schema::dropIfExists('familia_sessions');
    }
};
