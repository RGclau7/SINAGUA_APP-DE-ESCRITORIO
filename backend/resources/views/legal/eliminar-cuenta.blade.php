@extends('legal.layout')
@section('titulo', 'Eliminar tu cuenta')
@section('contenido')
<h1>Cómo eliminar tu cuenta de SINAGUA</h1>
<p class="meta">App SINAGUA (Android, escritorio y web) · Última actualización: {{ $fecha }}</p>
<p class="resumen">Puedes pedir en cualquier momento que se elimine tu cuenta de SINAGUA y los datos personales asociados. No tiene costo.</p>

<h2>1. Cómo pedirlo</h2>
<ul>
  <li><strong>Si eres de una familia</strong> (entras con tu correo y el PIN de tu familia): pídelo al comité del agua de tu comunidad. Sus datos de contacto están en el aviso de privacidad de tu comunidad, que abres desde la app.</li>
  <li><strong>Si eres administrador o cobrador</strong>, o si el comité no te responde: escribe a <a href="mailto:{{ $correo }}?subject=Eliminar%20mi%20cuenta%20de%20SINAGUA">{{ $correo }}</a> con el asunto «Eliminar mi cuenta de SINAGUA», desde el correo con el que entras a la app, e indica tu comunidad.</li>
</ul>
<p>Confirmaremos que la solicitud viene de la persona dueña de la cuenta y responderemos en un plazo máximo de 20 días hábiles.</p>

<h2>2. Qué se elimina</h2>
<ul>
  <li>Tu acceso: correo, PIN o contraseña y sesiones abiertas.</li>
  <li>Tus datos de contacto (nombre, teléfono), tu foto o identificación y tus fotos de reportes.</li>
  <li>La ubicación guardada en tus reportes y tus mensajes con el comité.</li>
</ul>

<h2>3. Qué se conserva y por cuánto tiempo</h2>
<p>Los pagos, recibos y la bitácora de movimientos de dinero del pozo se conservan sin datos que te identifiquen el tiempo que exijan las obligaciones aplicables, porque son parte de las cuentas de la comunidad. Después se eliminan.</p>

<p><a href="{{ route('privacidad') }}">Consulta el aviso de privacidad integral de SINAGUA.</a></p>
@endsection
