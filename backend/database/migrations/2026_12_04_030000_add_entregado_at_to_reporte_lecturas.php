<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

/**
 * Palomitas del chat (como WhatsApp): además de hasta dónde leyó cada quien, hasta dónde le llegaron
 * los mensajes a su teléfono (entregado_at). Un renglón puede tener entregado y aún no leído.
 */
return new class extends Migration
{
    public function up(): void
    {
        Schema::table('reporte_lecturas', function (Blueprint $table) {
            $table->timestamp('leido_at')->nullable()->change();
            $table->timestamp('entregado_at')->nullable();
        });
    }

    public function down(): void
    {
        Schema::table('reporte_lecturas', function (Blueprint $table) {
            $table->dropColumn('entregado_at');
        });
    }
};
