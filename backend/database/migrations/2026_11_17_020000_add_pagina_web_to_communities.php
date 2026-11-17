<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

/**
 * Página web pública: cada comunidad decide si publica sus totales, dónde va su pin en el
 * mapa y, si quiere, una foto de portada. El "slug" es la dirección pública de la comunidad.
 */
return new class extends Migration
{
    public function up(): void
    {
        Schema::table('communities', function (Blueprint $table) {
            $table->boolean('publicar_web')->default(false);
            $table->string('slug', 90)->nullable()->unique();
            $table->decimal('lat', 9, 6)->nullable();
            $table->decimal('lng', 9, 6)->nullable();
            $table->string('foto_path')->nullable();
            $table->string('foto_mime', 40)->nullable();
            $table->string('foto_version', 16)->nullable();
        });
    }

    public function down(): void
    {
        Schema::table('communities', fn (Blueprint $t) => $t->dropColumn(['publicar_web', 'slug', 'lat', 'lng', 'foto_path', 'foto_mime', 'foto_version']));
    }
};
