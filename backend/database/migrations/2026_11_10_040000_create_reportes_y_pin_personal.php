<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    /**
     * App móvil, segunda parte:
     *
     * - users.app_pin_lookup: huella HMAC del PIN de la app del administrador o cobrador (nunca
     *   el PIN). Ningún PIN se repite entre familias y personal: un mismo PIN identifica a uno solo.
     * - familia_sessions sirve también para el personal: lleva familia_id o user_id.
     * - reportes: quejas, fallas y sugerencias que mandan las familias desde la app; el
     *   administrador o el cobrador las contestan desde su vista en la app.
     * - reporte_mensajes: la conversación en vivo (tipo chat) de cada reporte entre la familia
     *   y el comité.
     */
    public function up(): void
    {
        Schema::table('users', function (Blueprint $table) {
            $table->string('app_pin_lookup', 64)->nullable()->unique();
            $table->timestamp('app_pin_sent_at')->nullable();
        });

        Schema::table('familia_sessions', function (Blueprint $table) {
            $table->uuid('familia_id')->nullable()->change();
            $table->foreignUuid('user_id')->nullable()->constrained('users')->cascadeOnDelete();
        });

        Schema::create('reportes', function (Blueprint $table) {
            $table->uuid('id')->primary();
            $table->foreignUuid('community_id')->constrained('communities');
            $table->foreignUuid('familia_id')->constrained('familias');
            $table->foreignUuid('vivienda_id')->nullable()->constrained('viviendas');
            $table->string('tipo', 20);                    // fuga, presion, atencion, sugerencia
            $table->text('descripcion');
            $table->string('ubicacion', 255);
            $table->decimal('latitud', 10, 7)->nullable();
            $table->decimal('longitud', 10, 7)->nullable();
            $table->string('foto_path')->nullable();
            $table->string('foto_mime', 60)->nullable();
            $table->string('estado', 20)->default('recibido'); // recibido, en_revision, resuelto
            $table->text('respuesta')->nullable();
            $table->foreignUuid('respondido_por')->nullable()->constrained('users');
            $table->timestamp('respondido_at')->nullable();
            $table->timestamps();

            $table->index(['community_id', 'estado', 'created_at']);
            $table->index(['community_id', 'familia_id']);
        });

        Schema::create('reporte_mensajes', function (Blueprint $table) {
            $table->uuid('id')->primary();
            $table->foreignUuid('community_id')->constrained('communities');
            $table->foreignUuid('reporte_id')->constrained('reportes')->cascadeOnDelete();
            $table->string('autor', 10);                   // familia, personal
            $table->foreignUuid('user_id')->nullable()->constrained('users');
            $table->text('texto');
            $table->timestamp('created_at')->nullable();

            $table->index(['reporte_id', 'created_at']);
        });

        if (DB::getDriverName() === 'pgsql') {
            foreach (['reportes', 'reporte_mensajes'] as $tabla) {
                DB::statement("ALTER TABLE {$tabla} ENABLE ROW LEVEL SECURITY");
                DB::statement("ALTER TABLE {$tabla} FORCE ROW LEVEL SECURITY");
                DB::statement("CREATE POLICY {$tabla}_community ON {$tabla} USING (app_can_access(community_id)) WITH CHECK (app_can_access(community_id))");
            }
        }
    }

    public function down(): void
    {
        if (DB::getDriverName() === 'pgsql') {
            DB::statement('DROP POLICY IF EXISTS reporte_mensajes_community ON reporte_mensajes');
            DB::statement('DROP POLICY IF EXISTS reportes_community ON reportes');
        }
        Schema::dropIfExists('reporte_mensajes');
        Schema::dropIfExists('reportes');

        Schema::table('familia_sessions', function (Blueprint $table) {
            $table->dropConstrainedForeignId('user_id');
        });

        Schema::table('users', function (Blueprint $table) {
            $table->dropUnique(['app_pin_lookup']);
            $table->dropColumn(['app_pin_lookup', 'app_pin_sent_at']);
        });
    }
};
