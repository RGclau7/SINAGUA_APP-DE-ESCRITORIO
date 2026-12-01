<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>@yield('titulo') · SINAGUA</title>
  <style>
    /* Tema: sigue al teléfono o computadora; el botón de arriba (luna / sol, como en el escritorio)
       lo cambia. Solo CSS (:has), porque estas páginas no permiten scripts. */
    :root { color-scheme: light; --azul:#0B6E99; --fondo:#f4f8fb; --texto:#1d2733; --gris:#5b6875; --linea:#E1E7EE; --tarjeta:#fff; --hover:#E6EBF1; }
    @media (prefers-color-scheme: dark) { :root:not(:has(#tema:checked)) { color-scheme: dark; --azul:#5cb8e6; --fondo:#11171d; --texto:#e7edf3; --gris:#9aa7b4; --linea:#283545; --tarjeta:#16202C; --hover:#223142; } }
    @media not (prefers-color-scheme: dark) { :root:has(#tema:checked) { color-scheme: dark; --azul:#5cb8e6; --fondo:#11171d; --texto:#e7edf3; --gris:#9aa7b4; --linea:#283545; --tarjeta:#16202C; --hover:#223142; } }
    .arriba { display:flex; align-items:center; justify-content:space-between; gap:12px; margin:8px 0 18px; }
    #tema { position:absolute; opacity:0; pointer-events:none; }
    .tema { width:36px; height:36px; display:inline-flex; align-items:center; justify-content:center; border:1px solid var(--linea);
            border-radius:8px; background:var(--tarjeta); color:var(--texto); cursor:pointer; transition:background .15s; }
    .tema:hover { background:var(--hover); }
    #tema:focus-visible + .tema { outline:2px solid var(--azul); outline-offset:2px; }
    .tema svg { width:16px; height:16px; fill:currentColor; }
    .tema .sol { display:none; }
    @media (prefers-color-scheme: dark) { :root:not(:has(#tema:checked)) .tema .luna { display:none; } :root:not(:has(#tema:checked)) .tema .sol { display:block; } }
    @media not (prefers-color-scheme: dark) { :root:has(#tema:checked) .tema .luna { display:none; } :root:has(#tema:checked) .tema .sol { display:block; } }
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
    <input type="checkbox" id="tema" aria-label="Cambiar entre tema claro y oscuro">
    <label for="tema" class="tema" title="Cambiar entre tema claro y oscuro">
      <svg class="luna" viewBox="0 0 24 24" aria-hidden="true"><path d="M12.5,3A9,9 0 1,0 21,13.5A7,7 0 0,1 12.5,3Z"/></svg>
      <svg class="sol" viewBox="0 0 24 24" aria-hidden="true"><path d="M12,7A5,5 0 1,1 12,17A5,5 0 1,1 12,7Z M11,1H13V4H11Z M11,20H13V23H11Z M1,11H4V13H1Z M20,11H23V13H20Z M4.2,5.6L5.6,4.2L7.7,6.3L6.3,7.7Z M16.3,17.7L17.7,16.3L19.8,18.4L18.4,19.8Z M4.2,18.4L6.3,16.3L7.7,17.7L5.6,19.8Z M16.3,6.3L18.4,4.2L19.8,5.6L17.7,7.7Z"/></svg>
    </label>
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
