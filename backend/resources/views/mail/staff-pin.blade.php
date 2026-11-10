@extends('mail.layout')
@section('body')
<p>Hola, <strong>{{ $name }}</strong>:</p>
<p>Este es tu PIN para la app de SINAGUA en el celular ({{ $communityName }}):</p>
<p style="font-size:32px;font-weight:bold;letter-spacing:8px;text-align:center;margin:20px 0">{{ $pin }}</p>
<p>Con él vas a ver y contestar los reportes que mandan las familias. Cobrar, gastos y usuarios siguen en el escritorio con tu contraseña.</p>
<p>No compartas este PIN. Si lo pierdes, pídelo de nuevo desde la app con tu correo.</p>
@endsection
