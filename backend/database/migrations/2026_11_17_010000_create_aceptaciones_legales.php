<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    /**
     * Constancia de quién aceptó qué documento (aviso de privacidad o acuerdo del comité),
     * qué versión y cuándo. Solo se agregan filas: nunca se editan ni se borran.
     */
    public function up(): void
    {
        Schema::create('aceptaciones_legales', function (Blueprint $table) {
            $table->uuid('id')->primary();
            $table->foreignUuid('community_id')->nullable()->constrained('communities')->nullOnDelete();
            $table->foreignUuid('user_id')->nullable()->constrained('users')->cascadeOnDelete();
            $table->foreignUuid('familia_id')->nullable()->constrained('familias')->cascadeOnDelete();
            $table->string('documento', 40);
            $table->string('version', 20);
            $table->string('medio', 20); // escritorio, movil, web
            $table->string('ip', 45)->nullable();
            $table->string('user_agent', 255)->nullable();
            $table->timestamp('created_at')->useCurrent();

            $table->index(['user_id', 'documento', 'version']);
            $table->index(['familia_id', 'documento', 'version']);
        });
    }

    public function down(): void
    {
        Schema::dropIfExists('aceptaciones_legales');
    }
};
