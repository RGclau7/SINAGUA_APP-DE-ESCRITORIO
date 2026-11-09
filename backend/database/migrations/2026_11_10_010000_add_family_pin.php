<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    /**
     * Acceso de las familias a la app móvil: al registrar una familia se pide su correo y el
     * servidor le envía un PIN de 6 números, distinto al de cualquier otra familia (de todas
     * las comunidades). Ese PIN, junto con el correo, será su entrada en la app móvil.
     *
     * - email: correo de la familia (las familias que ya existían quedan sin correo).
     * - pin_lookup: huella HMAC del PIN (nunca el PIN). Es única, así no hay dos familias con
     *   el mismo PIN, y sirve para encontrar a la familia cuando entra.
     * - pin_sent_at: cuándo se le envió el PIN por correo (null = todavía no o falló el envío).
     */
    public function up(): void
    {
        Schema::table('familias', function (Blueprint $table) {
            $table->string('email', 190)->nullable();
            $table->string('pin_lookup', 64)->nullable()->unique();
            $table->timestamp('pin_sent_at')->nullable();
            $table->index(['community_id', 'email']);
        });
    }

    public function down(): void
    {
        Schema::table('familias', function (Blueprint $table) {
            $table->dropIndex(['community_id', 'email']);
            $table->dropUnique(['pin_lookup']);
            $table->dropColumn(['email', 'pin_lookup', 'pin_sent_at']);
        });
    }
};
