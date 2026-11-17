<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>@yield('titulo') · SINAGUA</title>
  <style>
    :root { color-scheme: light dark; --azul:#0B6E99; --fondo:#f4f8fb; --texto:#1d2733; --gris:#5b6875; --linea:#d5dde5; }
    @media (prefers-color-scheme: dark) { :root { --fondo:#11171d; --texto:#e7edf3; --gris:#9aa7b4; --linea:#2c3742; } article { background:#1a222b !important; } }
    * { box-sizing: border-box; }
    body { margin:0; background:var(--fondo); color:var(--texto); font-family:-apple-system,"Segoe UI",Helvetica,Arial,sans-serif; line-height:1.55; }
    main { max-width:760px; margin:0 auto; padding:24px 16px 48px; }
    .marca { color:var(--azul); font-weight:700; font-size:20px; letter-spacing:1px; margin:8px 0 18px; }
    article { background:#fff; border-radius:12px; padding:28px; }
    h1 { font-size:26px; line-height:1.2; margin:0 0 4px; }
    h2 { font-size:18px; margin:28px 0 6px; }
    .meta { color:var(--gris); font-size:14px; margin:0 0 18px; }
    .resumen { border-left:4px solid var(--azul); padding:8px 14px; margin:0 0 8px; }
    ul { padding-left:20px; }
    li { margin:4px 0; }
    a { color:var(--azul); }
    footer { color:var(--gris); font-size:13px; margin-top:20px; }
  </style>
</head>
<body>
<main>
  <div class="marca">SINAGUA</div>
  <article>
    @yield('contenido')
  </article>
  <footer>
    <a href="{{ route('privacidad') }}">Aviso de privacidad de SINAGUA</a> ·
    <a href="{{ route('acuerdo') }}">Acuerdo con los comités</a>
  </footer>
</main>
</body>
</html>
