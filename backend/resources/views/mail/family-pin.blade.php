@extends('mail.layout')
@section('body')
<p>Hola, familia <strong>{{ $familyName }}</strong>:</p>
<p>Ya están registrados en el pozo de agua de <strong>{{ $communityName }}</strong>. Este es el PIN de su familia:</p>
<p style="font-size:32px;font-weight:bold;letter-spacing:8px;text-align:center;margin:20px 0">{{ $pin }}</p>
<p>Con este correo (<strong>{{ $email }}</strong>) y el PIN van a entrar en la app de SINAGUA en su celular para ver sus pagos y adeudos.</p>
<p>Guarden este PIN y no lo compartan: es solo de su familia. Si lo pierden, pidan al administrador del agua que se lo envíe de nuevo.</p>
@endsection
