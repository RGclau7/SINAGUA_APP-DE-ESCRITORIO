<?php

namespace App\Estadisticas;

use App\Cobranza\CobranzaService;
use App\Gastos\Fondos;
use App\Models\Cargo;
use App\Models\Community;
use App\Models\Familia;
use App\Models\Gasto;
use App\Models\Ingreso;
use App\Models\Pago;
use App\Models\Periodo;
use App\Models\Reporte;
use App\Tenancy\CurrentCommunity;
use Carbon\CarbonImmutable;
use Illuminate\Support\Collection;

/**
 * Estadísticas de una comunidad para el superadministrador: lo que se cobró y gastó por mes,
 * saldo de cada fondo, familias al corriente o con adeudo, cobranza por cobrador y reportes de
 * la app. Se calculan con el filtro de la comunidad puesto (igual que los reportes del comité).
 *
 * Un adeudo está vencido cuando ya pasó su fecha límite: el día "multa_dia_limite" del mes
 * siguiente al del cargo (la misma regla que ve la familia en la app).
 */
class EstadisticasComunidad
{
    public const MESES = [3, 6, 12];

    public function __construct(private readonly CurrentCommunity $context) {}

    /** Todo el detalle de una comunidad para los últimos $meses meses (incluido el actual). */
    public function detalle(Community $community, int $meses = 6, ?CarbonImmutable $hoy = null): array
    {
        $hoy ??= CarbonImmutable::today();
        [$desde, $hasta] = self::rango($meses, $hoy);

        return $this->enComunidad($community, function () use ($community, $meses, $hoy, $desde, $hasta) {
            $pagos = Pago::with('cobrador')->whereNull('voided_at')->whereBetween('paid_at', [$desde, $hasta->endOfDay()])->get();
            $ingresos = Ingreso::whereNull('voided_at')->whereBetween('received_on', [$desde->toDateString(), $hasta->toDateString()])->get();
            $gastos = Gasto::whereNull('voided_at')->whereBetween('spent_on', [$desde->toDateString(), $hasta->toDateString()])->get();
            $adeudos = $this->adeudos($community, $hoy);

            $serie = [];
            for ($m = $desde; $m->lte($hasta); $m = $m->addMonth()) {
                $key = $m->format('Y-m');
                $serie[] = [
                    'year' => $m->year,
                    'month' => $m->month,
                    'label' => ucfirst(Periodo::monthLabel($m->year, $m->month)),
                    'cuotas_cents' => (int) $pagos->filter(fn (Pago $p) => $p->paid_at->format('Y-m') === $key)->sum('total_cents'),
                    'extras_cents' => (int) $ingresos->filter(fn (Ingreso $i) => self::ym($i->received_on) === $key)->sum('amount_cents'),
                    'gastado_cents' => (int) $gastos->filter(fn (Gasto $g) => self::ym($g->spent_on) === $key)->sum('amount_cents'),
                ];
            }

            $reportes = Reporte::query()->whereBetween('created_at', [$desde, $hasta->endOfDay()])->get(['tipo', 'estado']);

            return [
                'periodo' => [
                    'meses' => $meses,
                    'desde' => $desde->toDateString(),
                    'hasta' => $hasta->toDateString(),
                    'texto' => ucfirst(Periodo::monthLabel($desde->year, $desde->month)).' a '.Periodo::monthLabel($hasta->year, $hasta->month),
                ],
                'resumen' => [
                    'saldo_cents' => (int) collect(Fondos::all())->sum('saldo_cents'),
                    'cuotas_cents' => (int) $pagos->sum('total_cents'),
                    'extras_cents' => (int) $ingresos->sum('amount_cents'),
                    'gastado_cents' => (int) $gastos->sum('amount_cents'),
                    'recibos' => $pagos->count(),
                    'por_cobrar_cents' => $adeudos['por_cobrar_cents'],
                    'vencido_cents' => $adeudos['vencido_cents'],
                ],
                'familias' => $adeudos['familias'],
                'meses' => $serie,
                'fondos' => collect(Fondos::all())->map(fn (array $f) => ['nombre' => $f['name'], 'saldo_cents' => $f['saldo_cents']])->values()->all(),
                'gastos_por_fondo' => $gastos->groupBy(fn (Gasto $g) => $g->fondo_id ?? '')
                    ->map(fn (Collection $g, string $fondo) => [
                        'nombre' => $fondo === '' ? Fondos::CUOTAS : (\App\Models\CategoriaIngreso::find($fondo)?->name ?? 'Otro fondo'),
                        'gastado_cents' => (int) $g->sum('amount_cents'),
                        'gastos' => $g->count(),
                    ])->sortByDesc('gastado_cents')->values()->all(),
                'cobradores' => $pagos->groupBy('cobrador_id')
                    ->map(fn (Collection $p) => [
                        'nombre' => $p->first()->cobrador?->name ?? 'Sin nombre',
                        'cobrado_cents' => (int) $p->sum('total_cents'),
                        'recibos' => $p->count(),
                    ])->sortByDesc('cobrado_cents')->values()->all(),
                'deudores' => $adeudos['deudores'],
                'reportes' => [
                    'total' => $reportes->count(),
                    'por_tipo' => collect(Reporte::TIPOS)->map(fn (string $texto, string $tipo) => [
                        'tipo' => $tipo,
                        'texto' => $texto,
                        'total' => $reportes->where('tipo', $tipo)->count(),
                    ])->values()->all(),
                    'pendientes' => $reportes->where('estado', '!=', 'resuelto')->count(),
                    'resueltos' => $reportes->where('estado', 'resuelto')->count(),
                ],
            ];
        });
    }

    /** Una fila por comunidad para compararlas. */
    public function comparar(int $meses = 12, ?CarbonImmutable $hoy = null): array
    {
        $hoy ??= CarbonImmutable::today();
        [$desde, $hasta] = self::rango($meses, $hoy);
        $mes = $hoy->startOfMonth();

        return Community::query()->orderBy('name')->get()->map(fn (Community $c) => $this->enComunidad($c, function () use ($c, $hoy, $desde, $hasta, $mes) {
            $adeudos = $this->adeudos($c, $hoy);
            $pagos = Pago::whereNull('voided_at')->whereBetween('paid_at', [$desde, $hasta->endOfDay()]);

            return [
                'id' => $c->id,
                'name' => $c->name,
                'municipality' => $c->municipality,
                'is_active' => (bool) $c->is_active,
                'familias' => $adeudos['familias']['total'],
                'al_corriente' => $adeudos['familias']['al_corriente'],
                'porcentaje_al_corriente' => $adeudos['familias']['porcentaje_al_corriente'],
                'cobrado_mes_cents' => (int) Pago::whereNull('voided_at')->whereBetween('paid_at', [$mes, $hasta->endOfDay()])->sum('total_cents'),
                'cuotas_cents' => (int) (clone $pagos)->sum('total_cents'),
                'extras_cents' => (int) Ingreso::whereNull('voided_at')->whereBetween('received_on', [$desde->toDateString(), $hasta->toDateString()])->sum('amount_cents'),
                'gastado_cents' => (int) Gasto::whereNull('voided_at')->whereBetween('spent_on', [$desde->toDateString(), $hasta->toDateString()])->sum('amount_cents'),
                'saldo_cents' => (int) collect(Fondos::all())->sum('saldo_cents'),
                'vencido_cents' => $adeudos['vencido_cents'],
                'reportes_pendientes' => Reporte::where('estado', '!=', 'resuelto')->count(),
            ];
        }))->values()->all();
    }

    /** Primer día del primer mes y hoy. @return array{CarbonImmutable, CarbonImmutable} */
    public static function rango(int $meses, CarbonImmutable $hoy): array
    {
        $meses = in_array($meses, self::MESES, true) ? $meses : 6;

        return [$hoy->startOfMonth()->subMonths($meses - 1), $hoy];
    }

    /** Cargos sin pagar: por cobrar, vencido, familias al corriente y las que más deben. */
    private function adeudos(Community $community, CarbonImmutable $hoy): array
    {
        $diaLimite = max(1, (int) ($community->multa_dia_limite ?? 10));
        $familias = Familia::with('vivienda')->where('is_active', true)->get();
        $cargos = CobranzaService::unpaid()->whereIn('familia_id', $familias->pluck('id'))->get();

        $vencidos = $cargos->filter(fn (Cargo $c) => self::vencido($c, $diaLimite, $hoy));
        $porFamilia = $vencidos->groupBy('familia_id');
        $total = $familias->count();
        $conAdeudo = $porFamilia->count();

        return [
            'por_cobrar_cents' => (int) $cargos->sum('amount_cents'),
            'vencido_cents' => (int) $vencidos->sum('amount_cents'),
            'familias' => [
                'total' => $total,
                'al_corriente' => $total - $conAdeudo,
                'con_adeudo' => $conAdeudo,
                'porcentaje_al_corriente' => $total === 0 ? 0 : (int) round(($total - $conAdeudo) * 100 / $total),
            ],
            'deudores' => $porFamilia->map(function (Collection $c, string $familiaId) use ($familias) {
                $familia = $familias->firstWhere('id', $familiaId);

                return [
                    'familia' => $familia?->name ?? 'Familia',
                    'domicilio' => $familia?->vivienda?->label(),
                    'cargos' => $c->count(),
                    'adeudo_cents' => (int) $c->sum('amount_cents'),
                ];
            })->sortByDesc('adeudo_cents')->take(10)->values()->all(),
        ];
    }

    private static function vencido(Cargo $c, int $dia, CarbonImmutable $hoy): bool
    {
        if ($c->year === null || $c->month === null) {
            return true;
        }
        $siguiente = CarbonImmutable::create($c->year, $c->month, 1)->addMonth();

        return $siguiente->setDay(min($dia, $siguiente->daysInMonth))->lt($hoy);
    }

    private static function ym(mixed $date): string
    {
        return $date instanceof \DateTimeInterface ? $date->format('Y-m') : substr((string) $date, 0, 7);
    }

    /**
     * Ejecuta con el filtro de esa comunidad (y su RLS) y luego deja el contexto como estaba.
     *
     * @template T
     *
     * @param  callable(): T  $callback
     * @return T
     */
    private function enComunidad(Community $community, callable $callback): mixed
    {
        $previous = $this->context->id();
        $this->context->set($community->id);
        try {
            return $callback();
        } finally {
            $this->context->set($previous);
        }
    }
}
