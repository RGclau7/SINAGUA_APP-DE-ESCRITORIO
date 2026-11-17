@extends('legal.layout')
@section('titulo', 'Acuerdo de uso y encargo de datos')
@section('contenido')
<h1>Acuerdo de uso del sistema y encargo de datos</h1>
<p class="meta">Versión {{ $version }} · Última actualización: {{ $fecha }}</p>
<p class="resumen">Lo acepta el administrador de cada comunidad, a nombre de su comité del agua, la primera vez que entra a SINAGUA.</p>

<h2>1. Partes</h2>
<p>El <strong>comité del agua</strong> de la comunidad (el "Comité"), representado por la persona administradora que acepta este acuerdo, y <strong>{{ $titular }}</strong>, operador de SINAGUA (el "Operador"), con domicilio en {{ $domicilio }} y correo {{ $correo }}.</p>

<h2>2. Responsabilidad de la información</h2>
<ul>
  <li>El Comité es el <strong>responsable</strong> de los datos personales de las familias y de la información de cuentas que captura: decide qué se registra, para qué y por cuánto tiempo.</li>
  <li>El Comité debe dar a conocer su aviso de privacidad a las familias. SINAGUA lo genera con el nombre de la comunidad y lo muestra en la app.</li>
  <li>El Comité responde por la veracidad de los datos que captura y publica.</li>
</ul>

<h2>3. Obligaciones del Operador como encargado</h2>
<ul>
  <li>Tratar los datos solo para prestar el servicio y conforme a las instrucciones del Comité.</li>
  <li>Guardarlos con medidas de seguridad (cifrado de contraseñas, aislamiento por comunidad, bitácora y respaldos).</li>
  <li>No venderlos, no cederlos y no usarlos para fines propios.</li>
  <li>Guardar confidencialidad, y avisar al Comité de cualquier vulneración de seguridad que lo afecte.</li>
  <li>Consultar los datos de la comunidad solo para dar soporte y supervisar el buen funcionamiento del sistema.</li>
  <li>Al terminar el servicio, entregar o eliminar los datos según lo que indique el Comité, salvo lo que la ley obligue a conservar.</li>
</ul>

<h2>4. Uso de cuentas</h2>
<p>Cada persona usa su propia cuenta y no comparte su contraseña ni su PIN. El Comité da de baja a quien ya no deba tener acceso.</p>

<h2>5. Publicación de totales</h2>
<p>El Comité decide si su comunidad aparece en la página pública. Ahí solo se muestran totales, nunca datos personales.</p>

<h2>6. Ley aplicable</h2>
<p>Este acuerdo se rige por las leyes de los Estados Unidos Mexicanos.</p>
@endsection
