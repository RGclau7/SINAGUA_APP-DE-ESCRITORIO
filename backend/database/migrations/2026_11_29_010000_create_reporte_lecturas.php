<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Schema;

/**
 * Hasta dónde leyó cada quien la conversación de un reporte, para el contador de mensajes sin leer
 * de la app. lector = "familia:{id}" o "user:{id}" (cada persona del comité lleva su propia cuenta).
 */
return new class extends Migration
{
    public function up(): void
    {
        Schema::create('reporte_lecturas', function (Blueprint $table) {
            $table->foreignUuid('reporte_id')->constrained('reportes')->cascadeOnDelete();
            $table->string('lector', 60);
            $table->foreignUuid('community_id')->constrained('communities');
            $table->timestamp('leido_at');

            $table->primary(['reporte_id', 'lector']);
        });

        if (DB::getDriverName() === 'pgsql') {
            DB::statement('ALTER TABLE reporte_lecturas ENABLE ROW LEVEL SECURITY');
            DB::statement('ALTER TABLE reporte_lecturas FORCE ROW LEVEL SECURITY');
            DB::statement('CREATE POLICY reporte_lecturas_community ON reporte_lecturas USING (app_can_access(community_id)) WITH CHECK (app_can_access(community_id))');
        }
    }

    public function down(): void
    {
        if (DB::getDriverName() === 'pgsql') {
            DB::statement('DROP POLICY IF EXISTS reporte_lecturas_community ON reporte_lecturas');
        }
        Schema::dropIfExists('reporte_lecturas');
    }
};
