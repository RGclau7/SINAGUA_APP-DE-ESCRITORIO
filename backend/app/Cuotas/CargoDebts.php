<?php

namespace App\Cuotas;

use App\Models\Cargo;
use App\Models\Familia;
use App\Models\Vivienda;
use App\Padron\Debts;

/**
 * Adeudo = cargos no anulados. Cobranza (M7) restará lo pagado; mientras no haya pagos,
 * todo cargo generado está pendiente.
 */
class CargoDebts implements Debts
{
    public function owedByFamilia(Familia $familia): int
    {
        return (int) Cargo::where('familia_id', $familia->id)->whereNull('voided_at')->sum('amount_cents');
    }

    public function owedByVivienda(Vivienda $vivienda): int
    {
        return (int) Cargo::whereIn('familia_id', $vivienda->familias()->select('id'))->whereNull('voided_at')->sum('amount_cents');
    }
}
