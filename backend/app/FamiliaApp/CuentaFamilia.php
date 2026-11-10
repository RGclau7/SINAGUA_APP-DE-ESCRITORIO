<?php

namespace App\FamiliaApp;

use App\Cobranza\CobranzaService;
use App\Gastos\Fondos;
use App\Models\Cargo;
use App\Models\Familia;
use App\Models\Gasto;
use App\Models\Ingreso;
use App\Models\Pago;
use App\Models\PagoDetalle;
use App\Models\Periodo;
use Carbon\CarbonImmutable;

/**
 * Lo que ve una familia en la app: su estado de cuenta, sus recibos y las finanzas de la
 * comunidad. Todo se calcula con los mismos datos que usa el escritorio.
 */
class CuentaFamilia
{
    public function __construct(private readonly CobranzaService $cobranza) {}

    /**
     * Estado de cuenta: total por pagar, fecha límite y si está al día, pendiente o vencida.
     * Un mes se paga a más tardar el día "multa_dia_limite" del mes siguiente (ajustes de cobro).
     */
    public function cuenta(Familia $familia, ?CarbonImmutable $hoy = null): array
    {
        $hoy ??= CarbonImmutable::today();
        $diaLimite = max(1, (int) ($familia->community?->multa_dia_limite ?? 10));

        $pendientes = collect($this->cobranza->estado($familia))->where('status', 'por_pagar')->values();
        $limites = $pendientes->map(fn (array $c) => $this->fechaLimite((int) $c['year'], (int) $c['month'], $diaLimite));
        $primera = $limites->sort()->first();

        $estado = match (true) {
            $pendientes->isEmpty() => 'al_dia',
            $limites->contains(fn (CarbonImmutable $d) => $d->lt($hoy)) => 'vencido',
            default => 'pendiente',
        };

        return [
            'estado' => $estado,
            'total_cents' => (int) $pendientes->sum('amount_cents'),
            'fecha_limite' => $primera?->toDateString(),
            'referencia' => self::referencia($familia),
            'conceptos' => $pendientes->map(fn (array $c) => [
                'id' => $c['id'],
                'concepto' => $c['label'],
                'amount_cents' => $c['amount_cents'],
            ])->all(),
            'recibos' => $this->recibos($familia, 3),
        ];
    }

    /** Recibos pagados (sin anulados), el más reciente primero. */
    public function recibos(Familia $familia, ?int $limite = null): array
    {
        $pagos = Pago::with(['detalles', 'cobrador'])
            ->where('familia_id', $familia->id)
            ->whereNull('voided_at')
            ->orderByDesc('paid_at')
            ->when($limite !== null, fn ($q) => $q->limit($limite))
            ->get();

        $cargos = Cargo::whereIn('id', $pagos->flatMap(fn (Pago $p) => $p->detalles->pluck('cargo_id')))->get()->keyBy('id');

        return $pagos->map(fn (Pago $p) => [
            'id' => $p->id,
            'folio' => $p->folio,
            'total_cents' => $p->total_cents,
            'paid_at' => $p->paid_at?->toIso8601String(),
            'cobrador' => $p->cobrador?->name,
            'conceptos' => $p->detalles->map(fn (PagoDetalle $d) => [
                'concepto' => ($c = $cargos->get($d->cargo_id)) ? CobranzaService::concept($c) : 'Pago',
                'amount_cents' => $d->amount_cents,
            ])->values()->all(),
        ])->all();
    }

    /** Saldo de la comunidad, lo que entró y salió este mes y los últimos gastos. */
    public function finanzas(?CarbonImmutable $hoy = null): array
    {
        $hoy ??= CarbonImmutable::today();
        $inicio = $hoy->startOfMonth();
        $fin = $hoy->endOfMonth();

        $cuotas = (int) Pago::whereNull('voided_at')->whereBetween('paid_at', [$inicio, $fin])->sum('total_cents');
        $extras = (int) Ingreso::whereNull('voided_at')->whereBetween('received_on', [$inicio->toDateString(), $fin->toDateString()])->sum('amount_cents');
        $gastado = (int) Gasto::whereNull('voided_at')->whereBetween('spent_on', [$inicio->toDateString(), $fin->toDateString()])->sum('amount_cents');

        return [
            'saldo_cents' => (int) collect(Fondos::all())->sum('saldo_cents'),
            'mes' => ucfirst(Periodo::monthLabel($hoy->year, $hoy->month)),
            'ingresado_cents' => $cuotas + $extras,
            'gastado_cents' => $gastado,
            'gastos' => Gasto::whereNull('voided_at')->orderByDesc('spent_on')->orderByDesc('created_at')->limit(15)->get()
                ->map(fn (Gasto $g) => [
                    'id' => $g->id,
                    'concepto' => $g->concepto,
                    'amount_cents' => $g->amount_cents,
                    'fecha' => $g->spent_on instanceof \DateTimeInterface ? $g->spent_on->format('Y-m-d') : (string) $g->spent_on,
                ])->all(),
        ];
    }

    /** Referencia corta y fija para identificar a la familia al pagar: "F-1A2B3C4D". */
    public static function referencia(Familia $familia): string
    {
        return 'F-'.strtoupper(substr(str_replace('-', '', $familia->id), -8));
    }

    private function fechaLimite(int $year, int $month, int $dia): CarbonImmutable
    {
        $siguiente = CarbonImmutable::create($year, $month, 1)->addMonth();

        return $siguiente->setDay(min($dia, $siguiente->daysInMonth));
    }
}
