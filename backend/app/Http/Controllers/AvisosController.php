<?php

namespace App\Http\Controllers;

use App\Legal\Legales;
use App\Models\Community;
use App\Tenancy\CurrentCommunity;
use Illuminate\View\View;

/**
 * Páginas públicas con los textos legales. No piden sesión ni guardan nada.
 * El aviso de cada comunidad solo muestra su nombre, ubicación y el contacto del comité.
 */
class AvisosController extends Controller
{
    public function plataforma(): View
    {
        return view('legal.plataforma', $this->comunes(Legales::AVISO));
    }

    public function comunidad(string $community, CurrentCommunity $context): View
    {
        $c = $context->runAsSystem(fn () => Community::query()->find($community, ['id', 'name', 'municipality', 'state', 'contact_email', 'contact_phone']));
        abort_if($c === null, 404);

        return view('legal.comunidad', $this->comunes(Legales::AVISO) + ['comunidad' => $c]);
    }

    public function acuerdo(): View
    {
        return view('legal.acuerdo', $this->comunes(Legales::ACUERDO));
    }

    public function eliminarCuenta(): View
    {
        return view('legal.eliminar-cuenta', $this->comunes(Legales::AVISO));
    }

    private function comunes(string $documento): array
    {
        return [
            'version' => Legales::version($documento),
            'titular' => config('legal.titular'),
            'domicilio' => config('legal.domicilio'),
            'correo' => config('legal.correo'),
            'fecha' => config('legal.fecha'),
        ];
    }
}
