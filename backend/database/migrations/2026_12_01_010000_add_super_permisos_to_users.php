<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

/**
 * Qué puede hacer cada superadministrador (lista de App\Models\SuperPermisos). Vacío (null) =
 * todo: así quedan los superadministradores que ya existían y el que se crea desde la consola.
 */
return new class extends Migration
{
    public function up(): void
    {
        Schema::table('users', function (Blueprint $table) {
            $table->json('super_permisos')->nullable();
        });
    }

    public function down(): void
    {
        Schema::table('users', function (Blueprint $table) {
            $table->dropColumn('super_permisos');
        });
    }
};
