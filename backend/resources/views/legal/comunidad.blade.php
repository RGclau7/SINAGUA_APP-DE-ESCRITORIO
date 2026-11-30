@extends('legal.layout')
@section('titulo', 'Aviso de privacidad · '.$comunidad->name)
@section('contenido')
<h1>Aviso de privacidad del Comité del Agua de {{ $comunidad->name }}</h1>
<p class="meta">{{ collect([$comunidad->municipality, $comunidad->state])->filter()->join(', ') }} · Versión {{ $version }} · Última actualización: {{ $fecha }}</p>

<h2>1. Responsable</h2>
<p>El <strong>Comité del Agua de {{ $comunidad->name }}</strong> es responsable de los datos personales de las familias de la comunidad. Contacto del comité:
@if ($comunidad->contact_email) {{ $comunidad->contact_email }}@endif
@if ($comunidad->contact_email && $comunidad->contact_phone) · @endif
@if ($comunidad->contact_phone) {{ $comunidad->contact_phone }}@endif
@if (! $comunidad->contact_email && ! $comunidad->contact_phone) directamente con el comité o en la asamblea de la comunidad.@endif
</p>
<p>El comité usa el sistema SINAGUA. Su operador ({{ $titular }}) guarda y procesa los datos solo por cuenta del comité, como encargado, y no los usa para nada más.</p>

<h2>2. Datos que se tratan</h2>
<p>Nombre del titular y de los habitantes, vivienda o domicilio, correo, pagos, recibos, adeudos, multas, reportes de fallas con foto y mensajes con el comité. Si al crear un reporte en la app eliges «Usar mi ubicación», se guarda la ubicación de ese reporte para que el comité llegue al lugar; la app no sigue tu ubicación.</p>

<h2>3. Para qué se usan</h2>
<ul>
  <li>Llevar el padrón de familias y el cobro de la cuota del agua.</li>
  <li>Emitir recibos y que cada familia consulte su estado de cuenta en la app.</li>
  <li>Atender reportes de fallas.</li>
  <li>Rendir cuentas a la asamblea y publicar <strong>solo totales</strong> de la comunidad, sin nombres ni adeudos individuales.</li>
</ul>

<h2>4. Quién más los ve</h2>
<p>Solo el comité y las personas que el comité autoriza (por ejemplo, el cobrador de tu zona). El operador de SINAGUA puede consultarlos únicamente para dar soporte y supervisar el buen funcionamiento del sistema por cuenta del comité. No se venden ni se comparten con terceros, salvo que una autoridad lo pida conforme a la ley.</p>

<h2>5. Tus derechos</h2>
<p>Para pedir acceso, corrección, cancelación u oposición, o retirar tu consentimiento, acude al comité con los datos de contacto de arriba. Si no te responde, escribe a {{ $correo }}. También puedes ver <a href="{{ route('eliminar-cuenta') }}">cómo eliminar tu cuenta</a>.</p>

<p><a href="{{ route('privacidad') }}">Consulta también el aviso de privacidad integral de SINAGUA.</a></p>
@endsection
