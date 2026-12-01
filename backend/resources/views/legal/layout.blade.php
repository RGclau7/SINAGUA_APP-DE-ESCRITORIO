<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>@yield('titulo') · SINAGUA</title>
  <style>
    /* Tema: sigue al teléfono o computadora; los botones de arriba lo cambian a claro u oscuro.
       Solo CSS (:has), porque estas páginas no permiten scripts. */
    :root { color-scheme: light; --azul:#0B6E99; --fondo:#f4f8fb; --texto:#1d2733; --gris:#5b6875; --linea:#d5dde5; --tarjeta:#fff; }
    @media (prefers-color-scheme: dark) {
      :root:not(:has(#tema-claro:checked)) { color-scheme: dark; --azul:#5cb8e6; --fondo:#11171d; --texto:#e7edf3; --gris:#9aa7b4; --linea:#2c3742; --tarjeta:#1a222b; }
    }
    :root:has(#tema-oscuro:checked) { color-scheme: dark; --azul:#5cb8e6; --fondo:#11171d; --texto:#e7edf3; --gris:#9aa7b4; --linea:#2c3742; --tarjeta:#1a222b; }
    .arriba { display:flex; align-items:center; justify-content:space-between; gap:12px; flex-wrap:wrap; margin:8px 0 18px; }
    .tema { display:inline-flex; border:1px solid var(--linea); border-radius:999px; padding:3px; gap:2px; }
    .tema input { position:absolute; opacity:0; pointer-events:none; }
    .tema label { font-size:13px; color:var(--gris); padding:5px 12px; border-radius:999px; cursor:pointer; user-select:none; }
    .tema input:checked + label { background:var(--azul); color:var(--fondo); font-weight:600; }
    .tema input:focus-visible + label { outline:2px solid var(--azul); outline-offset:2px; }
    * { box-sizing: border-box; }
    body { margin:0; background:var(--fondo); color:var(--texto); font-family:-apple-system,"Segoe UI",Helvetica,Arial,sans-serif; line-height:1.55; }
    main { max-width:760px; margin:0 auto; padding:24px 16px 48px; }
    .marca { color:var(--azul); font-weight:700; font-size:20px; letter-spacing:1px; }
    article { background:var(--tarjeta); border-radius:12px; padding:28px; }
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
  <div class="arriba">
    <div class="marca">SINAGUA</div>
    <div class="tema" role="radiogroup" aria-label="Apariencia">
      <input type="radio" name="tema" id="tema-auto" checked><label for="tema-auto">Automático</label>
      <input type="radio" name="tema" id="tema-claro"><label for="tema-claro">Claro</label>
      <input type="radio" name="tema" id="tema-oscuro"><label for="tema-oscuro">Oscuro</label>
    </div>
  </div>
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
