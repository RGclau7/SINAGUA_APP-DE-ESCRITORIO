@extends('mail.layout')
@section('body')
<p>Hola, <strong>{{ $name }}</strong>:</p>
<p>La familia <strong>{{ $familia }}</strong> mandó un reporte: <strong>{{ $tipo }}</strong>.</p>
<p style="background:#F6F7F9;border-radius:8px;padding:12px">{{ $descripcion }}</p>
<p>Dónde: {{ $ubicacion }}</p>
<p>Contéstalo desde la app de SINAGUA en tu celular, en Reportes.</p>
@endsection
