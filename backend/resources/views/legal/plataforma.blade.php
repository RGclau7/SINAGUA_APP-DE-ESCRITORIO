@extends('legal.layout')
@section('titulo', 'Aviso de privacidad')
@section('contenido')
<h1>Aviso de privacidad integral de SINAGUA</h1>
<p class="meta">Versión {{ $version }} · Última actualización: {{ $fecha }}</p>
<p class="resumen">SINAGUA es una herramienta que usan los comités del agua. Cada comité es responsable de los datos de las familias de su comunidad; SINAGUA los guarda por encargo del comité y nunca los publica ni los vende.</p>
<p>Este aviso se emite conforme a la Ley Federal de Protección de Datos Personales en Posesión de los Particulares y demás normativa aplicable en México.</p>

<h2>1. ¿Quién es responsable de tus datos?</h2>
<ul>
  <li><strong>Datos de las familias de cada comunidad</strong> (padrón, pagos, adeudos, reportes y mensajes): el <strong>comité del agua de esa comunidad</strong>. Cada comunidad tiene su propio aviso de privacidad, que puedes consultar desde la app.</li>
  <li><strong>Datos de las cuentas del sistema</strong> (nombre, correo, teléfono y foto o identificación de administradores y cobradores), la página pública y la seguridad del sistema: <strong>{{ $titular }}</strong>, como operador de SINAGUA, con domicilio para oír y recibir notificaciones en {{ $domicilio }} y correo {{ $correo }}.</li>
</ul>
<p>Respecto de los datos de las familias, el operador de SINAGUA actúa como <strong>encargado</strong>: los trata solo por cuenta del comité, para prestar el servicio, conforme al acuerdo que el comité acepta.</p>

<h2>2. Datos que se tratan</h2>
<ul>
  <li>Cuentas del sistema: nombre, correo, teléfono, contraseña (guardada cifrada, nunca legible), foto o identificación para verificar la identidad y bitácora de acciones.</li>
  <li>Familias: nombre del titular y habitantes, domicilio o vivienda, correo, pagos, recibos, adeudos, multas, reportes con foto y mensajes con el comité.</li>
  <li>Ubicación del problema reportado: solo cuando la persona toca «Usar mi ubicación» al crear un reporte en la app móvil. Se guarda únicamente la ubicación de ese reporte para que el comité llegue al lugar; la app no sigue tu ubicación ni la consulta en segundo plano.</li>
  <li>Fotos de evidencia: solo la foto que la persona toma con la cámara o elige de su galería para un reporte. La app no revisa ni sube otras fotos.</li>
  <li>Datos técnicos: dirección IP, equipo y fecha y hora de acceso, para seguridad.</li>
</ul>
<p>No se tratan datos personales sensibles. La foto de identificación se usa solo para verificar quién activa una cuenta.</p>

<h2>3. Finalidades</h2>
<ul>
  <li>Llevar el registro de cuotas, cobros, gastos y cortes de caja del pozo comunitario.</li>
  <li>Emitir recibos y avisar a cada familia de su estado de cuenta.</li>
  <li>Atender reportes de fallas y comunicarse con las familias.</li>
  <li>Proteger el sistema, evitar fraudes y conservar la bitácora de movimientos.</li>
  <li>Publicar cifras <strong>totales</strong> de cada comunidad, sin datos personales, cuando su comité lo decida.</li>
</ul>

<h2>4. Lo que nunca se publica</h2>
<p>En la página pública y en la sección de transparencia solo hay totales. Nunca se publican nombres de familias, adeudos individuales, domicilios, teléfonos ni datos del comité o de los cobradores.</p>

<h2>5. Transferencias</h2>
<p>No se venden ni se ceden datos. Solo se comparten con proveedores de alojamiento, correo y almacenamiento que actúan por cuenta de SINAGUA bajo confidencialidad, o con una autoridad competente cuando la ley lo exija.</p>

<h2>6. Derechos ARCO y revocación</h2>
<p>Puedes pedir el acceso, la rectificación, la cancelación u oposición al uso de tus datos, o revocar tu consentimiento. Si eres de una familia, dirígete al comité de tu comunidad (los datos de contacto están en su aviso). Para cuentas del sistema o si el comité no te responde, escribe a {{ $correo }}. Se responderá en los plazos que marca la ley.</p>
<p>Para pedir que se borre tu cuenta y tus datos, consulta <a href="{{ route('eliminar-cuenta') }}">cómo eliminar tu cuenta</a>.</p>

<h2>7. Conservación</h2>
<p>Los movimientos de dinero y la bitácora se conservan mientras la comunidad use SINAGUA y el tiempo que exijan las obligaciones aplicables; después se eliminan o se anonimizan.</p>

<h2>8. Cambios</h2>
<p>Si este aviso cambia, se publicará aquí con su nueva fecha.</p>
@endsection
