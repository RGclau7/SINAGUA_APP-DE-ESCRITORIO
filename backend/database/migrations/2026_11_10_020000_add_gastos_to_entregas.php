<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    /**
     * Gastos del cobrador en su corte: si el cobrador pagó algo con el dinero que cobró (y lo
     * registró como gasto), ese gasto se descuenta de lo que tiene que entregar. La entrega guarda
     * qué gastos incluyó (entrega_gastos) y cuánto sumaron (gastos_cents), para que no se
     * descuenten dos veces. Lo esperado puede quedar en negativo cuando gastó más de lo que cobró:
     * entonces hay que reponerle esa diferencia.
     */
    public function up(): void
    {
        Schema::create('entrega_gastos', function (Blueprint $table) {
            $table->uuid('id')->primary();
            $table->foreignUuid('community_id')->constrained('communities');
            $table->foreignUuid('entrega_id')->constrained('entregas');
            $table->foreignUuid('gasto_id')->constrained('gastos');
            $table->timestamps();
            $table->unique(['entrega_id', 'gasto_id']);
            $table->index(['community_id', 'gasto_id']);
        });

        Schema::table('entregas', function (Blueprint $table) {
            $table->unsignedInteger('gastos_cents')->default(0)->after('expected_cents');
        });
        Schema::table('entregas', function (Blueprint $table) {
            $table->integer('expected_cents')->change();
        });

        if (DB::getDriverName() === 'pgsql') {
            DB::statement('ALTER TABLE entrega_gastos ENABLE ROW LEVEL SECURITY');
            DB::statement('ALTER TABLE entrega_gastos FORCE ROW LEVEL SECURITY');
            DB::statement('CREATE POLICY entrega_gastos_community ON entrega_gastos USING (app_can_access(community_id)) WITH CHECK (app_can_access(community_id))');
        }
    }

    public function down(): void
    {
        if (DB::getDriverName() === 'pgsql') {
            DB::statement('DROP POLICY IF EXISTS entrega_gastos_community ON entrega_gastos');
        }
        Schema::dropIfExists('entrega_gastos');
        Schema::table('entregas', function (Blueprint $table) {
            $table->dropColumn('gastos_cents');
        });
    }
};
