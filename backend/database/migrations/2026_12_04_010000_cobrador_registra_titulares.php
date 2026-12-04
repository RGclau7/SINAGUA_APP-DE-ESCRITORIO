<?php

use Database\Seeders\RoleSeeder;
use Illuminate\Database\Migrations\Migration;

/** El cobrador también registra titulares (permiso padron.registrar): los roles toman la matriz nueva. */
return new class extends Migration
{
    public function up(): void
    {
        (new RoleSeeder)->run();
    }

    public function down(): void
    {
        // La matriz vive en el código (Permissions::MATRIX); no hay nada que deshacer aquí.
    }
};
