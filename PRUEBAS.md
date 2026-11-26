# Cómo probar SINAGUA (M0 a M12)

Guía paso a paso para revisar la app completa: inicio de sesión, trabajo sin internet,
usuarios, bitácora, padrón, cuotas y multas, cobranza con recibo, ingresos extras, gastos con
comprobante, entregas y cortes, alertas y reportes en PDF.

## Cuentas de prueba

Todas usan la contraseña **`prueba12345`**.

| Correo | Rol | Comunidad |
|---|---|---|
| `admin@sanisidro.test` | Administradora | San Isidro (prueba) |
| `cobrador@sanisidro.test` | Cobrador | San Isidro (prueba) |
| `admin@lacanada.test` | Administrador | La Cañada (prueba) |
| `superadmin@sinagua.test` | Superadministrador | (ninguna) |

**Cualquier cuenta entra en cualquier equipo** con su correo y contraseña correctos. El equipo
guarda los datos de una sola comunidad: si entras con una cuenta de otra comunidad (por ejemplo
`admin@lacanada.test` en tu Mac, que tenía San Isidro), la app borra los datos de la comunidad
anterior y descarga los de la nueva; nunca se mezclan. Si el equipo tiene cambios **sin enviar**
de la comunidad anterior, no los borra: te pide entrar primero con una cuenta de esa comunidad,
con internet, para enviarlos.

Son solo para pruebas en tu computadora. Si una cuenta se bloquea o la desactivas, vuelve a
dejarlas como al inicio con el paso 1.4.

---

## 1. Levantar el servidor (backend) en la Mac

Necesitas **Docker Desktop** abierto (la ballena en la barra de arriba).

Abre la app **Terminal** y escribe, una línea a la vez:

```bash
cd ~/Desktop/SINAGUA_ESCRITORIO/backend
docker compose up -d
```

1.1. Espera unos segundos y comprueba que responde:

```bash
curl http://localhost:8081/api/v1/health
```

Debe mostrar algo con `"status":"ok"`.

1.2. **Solo la primera vez** (o si quieres empezar desde cero), crea las tablas y los roles:

```bash
docker compose exec api php artisan migrate:fresh --seed
```

1.3. Carga las cuentas de prueba:

```bash
docker compose exec api php artisan db:seed --class=DemoSeeder
```

   La primera vez también deja **5 familias de ejemplo** en San Isidro (dos de ellas en el mismo
   domicilio, Calle del Pozo 3), una **cuota de $150.00 al mes** desde enero y le asigna a
   `cobrador@sanisidro.test` 3 viviendas (Calle del Pozo 3, Calle Hidalgo 10 y Callejón Real 9). Si ya tenías el servidor de antes, primero agrega las tablas
   nuevas sin borrar nada: `docker compose exec api php artisan migrate` y luego repite este paso.

1.4. Para **reiniciar las cuentas de prueba** (quitar bloqueos, reactivarlas, restaurar
contraseñas), repite el paso 1.3.

Para apagar el servidor: `docker compose stop` (en la misma carpeta).

> Si `backend/.env` no existe (por ejemplo, en otra computadora), primero:
> `cp .env.example .env`, cambia las contraseñas que dicen `cambiar-...`, y después
> `docker compose up -d --build` y `docker compose exec api php artisan key:generate`.

---

## 2. Abrir la app de escritorio

### En la Mac (sin instalar nada más)

Ya dejé la app compilada en `frontend/dist/mac/SINAGUA.app`.

1. En Finder, ve a `Escritorio > SINAGUA_ESCRITORIO > frontend > dist > mac`.
2. Doble clic en **SINAGUA**.
3. Si macOS dice que no puede verificar la app: clic derecho sobre SINAGUA → **Abrir** →
   **Abrir**. (Solo la primera vez.)

La carpeta `dist/` no se sube a GitHub. Si la borras o cambias el código, vuelve a generarla
(ver "Volver a compilar la app" al final).

### En la Mac con el código (opcional, para desarrollar)

Hace falta el **.NET 8 SDK**. Para instalarlo con Homebrew:

```bash
brew install --cask dotnet-sdk@8
```

(o descárgalo de https://dotnet.microsoft.com/download/dotnet/8.0, "macOS Arm64 Installer").
Después:

```bash
cd ~/Desktop/SINAGUA_ESCRITORIO/frontend
dotnet run --project src/Sinagua.Desktop
```

### En Windows

1. Copia a la computadora con Windows la carpeta `frontend/dist/windows/SINAGUA` completa
   (por USB, por ejemplo).
2. Averigua la dirección de tu Mac en la red: en la Mac, en Terminal,
   `ipconfig getifaddr en0` (por ejemplo `192.168.1.50`).
3. En la carpeta copiada, abre `appsettings.json` con el Bloc de notas y cambia
   `localhost` por esa dirección:
   `"ApiBaseUrl": "http://192.168.1.50:8081/api/v1/"`
4. Doble clic en **SINAGUA.exe**. Si Windows muestra "Windows protegió su PC", clic en
   **Más información** → **Ejecutar de todas formas**.

Las dos computadoras deben estar en la misma red Wi-Fi, y la Mac con el servidor encendido.

---

## 3. Qué probar

Marca cada punto cuando lo hayas comprobado.

### Inicio de sesión

- [ ] Entra con `admin@sanisidro.test`. Arriba debe decir **Administrador · San Isidro (prueba)**
      y el indicador **En línea** en verde.
- [ ] Cierra sesión (botón **Cerrar sesión**) y entra con una contraseña equivocada:
      aparece "Correo o contraseña incorrectos."
- [ ] Equivócate **5 veces seguidas** con `cobrador@sanisidro.test`: la cuenta se bloquea
      15 minutos y ni la contraseña correcta funciona. (Para no esperar, paso 1.4.)
- [ ] Un correo que no existe da el mismo mensaje que una contraseña mala.

### Menú según el rol

- [ ] Con `admin@sanisidro.test` ves todos los módulos, incluido **Usuarios y permisos**.
- [ ] Con `cobrador@sanisidro.test` solo ves **Inicio**, **Cobranza** y **Entregas y cortes**.
- [ ] Con `superadmin@sinagua.test` solo ves **Comunidades**.

### Trabajar sin internet

Para simular que no hay internet, apaga solo la parte web del servidor (en Terminal, dentro
de `backend/`):

```bash
docker compose stop nginx
```

- [ ] Con la app abierta, en unos segundos el indicador cambia a **Sin conexión** (gris).
- [ ] Cierra sesión y vuelve a entrar con `admin@sanisidro.test`: entra igual, porque ya había
      iniciado sesión antes en este equipo.
- [ ] Sin internet, intenta entrar con una cuenta que nunca entró en este equipo: no puede (la
      primera vez se necesita internet).

Para volver a tener "internet": `docker compose start nginx`.

### Usuarios sin conexión y sincronización

Con el servidor web apagado (`docker compose stop nginx`) y entrando como `admin@sanisidro.test`:

- [ ] Ve a **Usuarios y permisos**: ves la tabla de usuarios. Pulsa el botón redondo **+** de
      la esquina inferior derecha: se abre un panel a la derecha con el formulario.
      Llena el registro completo, por ejemplo:
      Nombre(s) "María", Apellido paterno "López", Apellido materno "Ruiz" (opcional),
      Teléfono "415 123 4567", Dirección "Calle Hidalgo 10, San Isidro",
      Correo `maria@sanisidro.test`, Rol Cobrador, contraseña de al menos 10 caracteres → **Guardar**.
      El panel se cierra, arriba de la tabla aparece "Usuario registrado…" y en la tabla sale
      **Activo** con la etiqueta **Pendiente**; arriba sube el número de pendientes.
- [ ] Haz clic en una fila de la tabla: se abre el mismo panel para editarla. Ciérralo con
      **Cancelar**, con la **X**, con la tecla **Esc** o haciendo clic fuera del panel.
- [ ] Intenta guardar sin teléfono, con un teléfono de menos de 10 dígitos o sin dirección:
      la pantalla dice qué falta y no lo guarda.
- [ ] Edita su teléfono o su dirección y guarda. Sigue pendiente.
- [ ] Intenta crear otro usuario con el mismo correo: "Ese correo ya está registrado."
- [ ] Intenta desactivarte a ti misma: no lo permite.
- [ ] Vuelve a encender: `docker compose start nginx`. Pulsa **Sincronizar** (o espera).
      María queda **Activo** sin "pendiente" y los pendientes vuelven a 0.
- [ ] Cierra sesión y entra como `maria@sanisidro.test` con la contraseña que le pusiste:
      entra con el menú de cobrador.
- [ ] Vuelve a entrar como administradora, desactiva a María y sincroniza. Ahora María
      ya no puede entrar ("La cuenta está desactivada").
- [ ] Actívala de nuevo y comprueba que puede volver a entrar.

### Tema claro y oscuro

- [ ] En el login y en la barra superior está el selector **Claro / Oscuro**. Cambia entre los
      dos: toda la app cambia de colores al momento. Si nunca elegiste, arranca en **Claro**.
- [ ] Elige uno, cierra la app y vuelve a abrirla: recuerda tu elección (se guarda por equipo).

### Ocultar el menú

- [ ] En la barra superior, a la izquierda del título, pulsa el botón **☰**: el menú lateral se
      reduce a solo íconos y la pantalla gana espacio. Pasa el ratón sobre un ícono: aparece su nombre.
- [ ] Pulsa **☰** otra vez para verlo completo. También funciona con el teclado:
      **Cmd+B** en Mac o **Ctrl+B** en Windows.
- [ ] Déjalo compacto, cierra la app y vuelve a abrirla: sigue compacto.
- [ ] En una pantalla pequeña (ventana de menos de 1100 px de ancho) el menú arranca compacto
      si nunca lo has cambiado.

Capturas de referencia en `docs/capturas/` (menú completo y compacto, en claro y oscuro).

### Alta de comunidades (superadministrador)

Necesita el servidor encendido (`docker compose start nginx`).

- [ ] Entra con `superadmin@sinagua.test`. Solo ves **Comunidades**, con la lista de las
      comunidades registradas.
- [ ] Pulsa el botón **+** de la esquina inferior derecha y llena el panel **Registrar comunidad**:
      nombre, estado, municipio, localidad o dirección del pozo,
      teléfono de contacto (y correo, opcional), y los datos del **administrador inicial**
      (nombre, apellidos, teléfono, dirección, correo y contraseña) → **Registrar comunidad**.
      El panel se cierra y la comunidad nueva aparece en la tabla.
- [ ] Deja vacío algún campo con * o pon un teléfono incompleto: te dice cuál falta.
- [ ] Intenta registrar otra con el mismo nombre: "Ya existe una comunidad con ese nombre."
- [ ] Con el servidor web apagado (`docker compose stop nginx`) avisa que se necesita internet.
- [ ] El administrador nuevo puede entrar **desde otro equipo** (este ya es de San Isidro).

### Detalle de una comunidad (superadministrador)

- [ ] En **Comunidades**, haz clic en una fila (no en los 3 puntos): se abre su detalle con
      **Datos de la comunidad**, **Administrador** y **Personas y familias** (usuarios del comité,
      familias registradas y cuántos administradores, cobradores y pendientes hay).
- [ ] Los reportes que mandan las familias desde la app **no** aparecen aquí: solo los ve el
      comité de esa comunidad.
- [ ] Desde el detalle también funcionan **Cambiar administrador**, **Dar de alta** y
      **Activar/Desactivar**; al guardar, el detalle se actualiza.
- [ ] **Comunidades** (arriba a la izquierda) regresa a la tabla.
- [ ] Sin internet avisa que para ver el detalle se necesita internet.

### Desactivar y cambiar administrador (superadministrador)

- [ ] **Desactivar** pide tres cosas: **por qué** se desactiva (mínimo 10 letras), **escribir el
      nombre** de la comunidad y tu **PIN de seguridad**. Si el nombre no coincide o el PIN está
      mal, no se desactiva. El motivo queda en la **Bitácora**.
- [ ] **Activar** pide solo el PIN.
- [ ] **Cambiar administrador** tiene dos opciones: **Alguien ya registrado** (elige de la lista)
      o **Persona nueva** (nombre, correo y teléfono opcional). La persona nueva queda pendiente y
      le llega un correo con un PIN para activar su cuenta de administrador.
- [ ] Con **Persona nueva** y un correo que ya existe: "Ese correo ya está registrado."

### Estadísticas y comparar comunidades (superadministrador)

- [ ] Al abrir una comunidad, la pestaña **Estadísticas** muestra: saldo de hoy, lo que entró
      (cuotas y extras, con número de recibos), lo que se gastó, lo que falta por cobrar y lo ya
      vencido; el % de **familias al corriente**; una gráfica de **lo que entró y se gastó cada mes**
      (pasa el mouse sobre un mes para ver las cantidades); el saldo de cada fondo, en qué fondo se
      gastó, **quién cobró**, y las **familias que más deben**.
- [ ] Cambia entre **3 / 6 / 12 meses**: todo se recalcula.
- [ ] **PDF** abre las estadísticas en el visor (de ahí se guardan o imprimen), con las
      **gráficas**: entró y se gastó por mes, familias al corriente, saldo de cada fondo y cobrado
      por persona.
- [ ] En la tabla de comunidades, **Comparar comunidades** muestra todas lado a lado: familias,
      % al corriente, cobrado (y lo de este mes), gastado, saldo y adeudo vencido,
      con totales arriba. Ordena con la lista (por ejemplo **Adeudo vencido**), cambia
      los meses y abre el **PDF** (trae gráficas de cobrado y gastado, % al corriente y
      adeudo vencido por comunidad).
- [ ] Clic en una comunidad de la comparación abre su detalle; **Comunidades** regresa a la comparación.
- [ ] "Vencido" = ya pasó el día límite de pago del mes siguiente (el de **Cómo se cobra**).

### Bitácora (M3)

Entra como `admin@sanisidro.test` y pulsa **Sincronizar** para descargar lo más reciente.

- [ ] Ve a **Bitácora**: cada registro se lee como una frase sencilla, por ejemplo
      "Ana María López registró a José Martínez como cobrador.", con un ícono de color según el
      tipo (entrar, alta, cambio, baja, anulación, aviso) y la fecha en palabras ("Hoy 10:32",
      "Ayer 18:05"). No hay botón **+**: la bitácora no se edita.
- [ ] Filtra por **usuario** y por **tipo**. Pulsa el campo de fechas: se abre un calendario
      con el mes en español, el día de hoy marcado y atajos (**Hoy**, **Ayer**,
      **Últimos 7 días**, **Este mes**, **Mes pasado**). Elige un rango con dos clics (primer y
      último día): se resalta y la tabla se filtra. También funciona con las flechas del teclado
      y **Enter**. **Limpiar** quita las fechas.
- [ ] Si no hay resultados dice "No hay registros para los filtros elegidos."
- [ ] Haz clic en un registro: el panel cuenta quién lo hizo, cuándo y, si cambió datos de una
      persona, cada cambio como **Antes → Ahora** (Teléfono, Dirección, Rol…). Los datos
      técnicos están escondidos en **Detalles técnicos (para soporte)**.
- [ ] Sin internet (`docker compose stop nginx`) la bitácora sigue disponible con lo último
      que se sincronizó.
- [ ] Entra como `cobrador@sanisidro.test`: no aparece la Bitácora en su menú.
- [ ] Comprueba que nadie la alteró (en Terminal, dentro de `backend/`):
      `docker compose exec api php artisan sinagua:verificar-bitacora` → todas las comunidades
      con "registros íntegros".
- [ ] La base de datos no deja modificarla, ni siquiera al superusuario. Este comando
      **debe fallar** con "La bitácora es inmutable" (y no borra nada):
      `docker compose exec postgres psql -U postgres -d sinagua -c "delete from audit_logs"`

La **anulación de movimientos** (con motivo obligatorio) ya está lista por dentro, pero se
verá en pantalla cuando existan los primeros movimientos de dinero (cobros, gastos, entregas).

### Padrón (M4)

Entra como `admin@sanisidro.test` y pulsa **Sincronizar**. Ve a **Registro**: arriba hay dos
pestañas, **Familias** y **Viviendas**. Ya no se registran integrantes (personas sueltas): cada
familia es su **titular**, y el paquete de la casa dice cuántas familias caben.

- [ ] En **Familias** ves las familias de ejemplo con su titular y su domicilio. Busca `perez`
      (sin acento): aparecen "Pérez Gómez" y "Ramírez Pérez". `GONZALEZ`, `gonzalez` y `González`
      encuentran lo mismo; `peña` no es lo mismo que `pena`.
- [ ] Pulsa el **+** y registra una familia nueva: titular "Rosa Martínez Luna" (el teléfono es
      opcional), elige el **Paquete 2** y escribe la calle. Arriba del paquete se ve
      "1 de 2 familias en la casa". Pulsa **Agregar otro titular** y escribe a "Luis González":
      ahora dice "2 de 2". Pulsa otra vez **Agregar otro titular**: sale el aviso
      **Ya no caben más familias** con el botón **Cambiar al Paquete 3** (lo escrito no se pierde).
- [ ] Guarda sin escribir algo obligatorio: sale el aviso **Falta completar** con la lista y el
      primer campo queda marcado en rojo.
- [ ] Registra otra familia y escribe como domicilio `calle del pozo 3` y barrio `centro`
      (en minúsculas): aparece el aviso de que ahí ya viven familias y pide confirmar.
- [ ] También puedes elegir **Casa ya registrada** y escoger la casa de la lista: viene su
      paquete y dice quién vive ahí y cuántas familias más caben.
- [ ] Haz clic en una familia: puedes cambiar su nombre, su domicilio y **corregir los datos del
      titular**. Abajo, **Familias en esta casa** muestra las familias con su titular y el cupo
      ("2 de 2 familias en la casa · Paquete 2"). **Agregar familia** abre el alta en
      esa casa; si ya no cabe, sale el aviso para ampliar el paquete.
- [ ] **Baja:** abre una familia y pulsa **Dar de baja**. Aparece un recuadro que explica que
      nada se borra; escribe un motivo (opcional) y **Confirmar baja**. Con el filtro
      **Dados de baja** la ves con la fecha y el motivo. Pulsa **Reactivar**: vuelve.
- [ ] Da de baja una **vivienda** con dos familias: se dan de baja también sus familias.
      Reactívala y vuelven.
- [ ] El aviso de **adeudo** ("La familia … tiene un adeudo de $… ¿Darla de baja de todos
      modos?") ya está listo, pero se verá cuando existan los cobros (M7); hoy nadie debe nada.
- [ ] **Sin internet** (`docker compose stop nginx`): registra, edita y da de baja; todo queda
      **Pendiente** y sube al volver la conexión (`docker compose start nginx` y **Sincronizar**).
- [ ] En la **Bitácora**, filtra por tipo **Padrón**: "Ana María López registró a la familia
      Martínez Luna en Calle Morelos 5.", "… dio de baja a la familia …" con su motivo, y los
      cambios como **Antes → Ahora** (Titular, Domicilio, Teléfono…).
- [ ] Con `cobrador@sanisidro.test` no aparece **Padrón** en el menú; busca a los titulares en
      **Cobranza**.
- [ ] Una comunidad no ve el padrón de la otra: `admin@lacanada.test` no ve ninguna de estas familias.

Capturas de referencia: `docs/capturas/padron-*.png` (claro y oscuro).

### Cuotas y multas (M5)

Entra como `admin@sanisidro.test`, pulsa **Sincronizar** y ve a **Cuotas y multas**. Hay tres
pestañas: **Cuotas por mes**, **Multas** e **Historial de montos**.

- [ ] **Cuota del mes:** en **Cuotas por mes** pulsa **+**, elige el mes actual. El monto ya
      viene puesto ($150, el de ejemplo). Abajo ves cuántas familias quedarán debiendo y el total.
      Pulsa **Asignar a 5 familias**: aparece el mes con su total por cobrar.
- [ ] Pulsa **+** con el mes siguiente y cambia el monto a `180`: desde ese mes la cuota es $180
      (en **Historial de montos** aparece la nueva). Los meses anteriores no cambian.
- [ ] Vuelve a elegir un mes ya asignado: el monto queda fijo y dice que todas las familias ya
      tienen su cuota. Registra una familia nueva en **Padrón**, abre el mes y pulsa
      **Asignar a las familias nuevas**: solo se le asigna a ella. Nunca se duplica.
- [ ] Abre un mes: ves cada familia con su domicilio, el monto y "Por pagar". Elige una, escribe
      un motivo (mínimo 5 letras) y **Anular cargo**: queda **Anulado** y deja de contar.
- [ ] **Multas:** en la pestaña **Multas** pulsa **+**, escribe el motivo ("No asistió a la
      faena"), el monto (`100`) y el mes; busca y marca una o varias familias y pulsa
      **Asignar a N familias**. Aparecen en la lista como "Por pagar". Ábrela y **anúlala** con
      un motivo si fue un error.
- [ ] En **Padrón**, al dar de baja una familia con cuotas o multas sin pagar, aparece el aviso
      "La familia … tiene un adeudo de $… ¿Darla de baja de todos modos?".
- [ ] **Sin internet** también se asignan meses y multas y se anulan; quedan **Pendiente** y
      suben al reconectar. Si otro equipo asignó el mismo mes, no se duplica nada.
- [ ] En la **Bitácora**, tipo **Cuotas y multas**: "… generó los cargos de octubre 2026 por $…",
      "… asignó una multa de $100.00 a la familia …" y las anulaciones.

Capturas de referencia: `docs/capturas/cuotas-*.png`.

### Cobranza (M7)

Antes, en **Cuotas y multas**, asigna la cuota de este mes y del anterior, y una multa a alguna
familia. Luego ve a **Cobranza**.

- [ ] En **Cobrar** ves cada familia con su domicilio, titular, teléfono y cuánto debe. Busca el
      domicilio (por ejemplo `pozo` o `salto`, sin acentos).
- [ ] Haz clic en una familia: se abre la **cuadrícula** con una celda por mes y por multa
      (las multas con borde amarillo). Marca los que paga: el total se va sumando. Cada celda se
      paga completa; no hay forma de cobrar menos.
- [ ] Pulsa **Cobrar $…**: aparece el **recibo** con su folio (por ejemplo `E01-000001`), fecha,
      familia, domicilio, titular, lo que pagó y el total. **Listo**.
- [ ] En el recibo pulsa **Guardar PDF**: elige dónde guardarlo ("Recibo E01-000001.pdf"). Ábrelo:
      trae la comunidad, el folio, la familia, lo pagado, el total con letra y quién cobró.
      **Imprimir** abre el PDF en Vista Previa (Mac) o en el visor de Windows; ahí Cmd+P / Ctrl+P.
      Un recibo anulado sale con "ANULADO" y su motivo. Funciona sin internet.
- [ ] Vuelve a abrir la familia: lo pagado aparece en verde con "Pagado · E01-000001" y ya no se
      puede marcar. **Marcar todo lo pendiente** marca lo que falta. En la lista, su adeudo bajó.
- [ ] En **Recibos** ves todos los cobros. Abre uno y **anúlalo** con un motivo: queda
      "Anulado" y sus meses vuelven a quedar por pagar.
- [ ] **Sin internet** (`docker compose stop nginx`) se puede cobrar igual: el recibo sale con el
      folio del equipo y queda **Pendiente**; al reconectar se envía.
- [ ] **El cobrador:** entra como `cobrador@sanisidro.test` y sincroniza. En **Cobranza** solo
      ve las familias de sus viviendas, puede cobrarles y ve sus recibos, pero no anularlos.
- [ ] En la **Bitácora**, tipo **Cobranza**: "… cobró $… a la familia … con el folio …" y lo
      que pagó.

Capturas de referencia: `docs/capturas/cobranza-*.png`.

### Cobro como lo hace la comunidad

Primero actualiza el servidor (una vez): `docker compose exec api php artisan migrate`.

- [ ] **Inicio:** al entrar ves "Hola, …", si **hoy es día de cobro**, botones grandes
      (**Cobrar**, **Deudores**, **Registrar titular**, **Cómo se cobra**) y los números: titulares,
      cuántos deben, cuánto hay por cobrar y lo cobrado hoy. Cada botón te lleva a su pantalla.
- [ ] **Cómo se cobra** (botón de Inicio o **Cuotas y multas**): responde las 6 preguntas
      (cuánto paga cada titular, cada cuándo, qué días se recibe el pago —se marcan en el
      calendario—, si se cobra fuera de esos días, la multa y cuántos periodos se adelantan). Abajo
      dice "Así quedará" en palabras. **Guardar** y sincroniza.
- [ ] **Automático:** la cuota del periodo aparece sola a cada titular (la especial a quien la
      tenga). Si pasa el último día de pago sin pagar, se suma la multa; una por cada periodo
      atrasado. Para verlo sin esperar: `docker compose exec api php artisan sinagua:cobro-automatico`.
- [ ] **Cada 2 meses:** elige "Cada 2 meses" y sincroniza: el cargo dice "noviembre–diciembre".
- [ ] **Días de pago:** con "No, solo esos días", fuera de ellos Cobranza no deja cobrar ("Hoy no
      es día de cobro…").
- [ ] **Familias:** en **Registro → Familias** cada fila es una familia: su nombre, su titular
      (quien paga el agua), su **paquete** y su domicilio. Con el **+** se registra una familia:
      su titular, el paquete y la casa. Ya no se pide cuota especial ni nombre de la familia: la
      cuota la pone el paquete y la familia se llama como los apellidos del titular.
- [ ] Elige **Casa ya registrada** y una casa llena: dice en rojo "Aquí ya vive: … Ya no cabe otra
      familia" y no deja guardar hasta elegir un paquete con más familias.
- [ ] **Cobranza:** busca el nombre; en la cuadrícula están los periodos atrasados y, en azul
      claro, los que se pueden adelantar. Si un mes tiene multa va en el **mismo recuadro**
      ("Nov 2026 · $350.00 · + multa $200.00") y al marcarlo se pagan los dos. Cada uno se paga completo.
- [ ] **Deben:** en **Cobranza**, el filtro **Deben** muestra quién debe, cuánto, cuántos periodos
      y multas y desde cuándo, del que más debe al que menos; **Al corriente**, quien ya pagó. El
      botón **Deudores** de Inicio abre Cobranza con ese filtro. Clic en un titular = cobrarle.
- [ ] **Buscar sin acentos:** en Cobranza escribe `jose lopez`, `JOSÉ` o `lopez jose`: lo
      encuentra igual. En Padrón, al registrar un titular en una **vivienda ya registrada**, escribe
      parte de la calle y elige de la lista.
- [ ] **Recibo:** titular, lo pagado, los nombres de los cobradores y una línea de firma.
- [ ] **Cobradores:** con `cobrador@sanisidro.test` ves Inicio, Cobranza y Entregas;
      cobras a cualquier titular.

### Ingresos extras (M8)

Primero actualiza el servidor (una vez): `docker compose exec api php artisan migrate` y, para los
datos de ejemplo, `docker compose exec api php artisan db:seed --class=DemoSeeder`.

- [ ] En el menú, **Dinero → Entradas** (antes "Ingresos extras"). Arriba hay una lista
      desplegable con cada categoría y su saldo; la de ejemplo es **Baños comunitarios**.
- [ ] **Nueva categoría:** crea "Renta del salón". Si escribes "baños comunitarios" otra vez, avisa
      que ya existe.
- [ ] El **+** registra un ingreso: categoría, monto, fecha y nota. El saldo de su tarjeta sube.
- [ ] Clic en una tarjeta = ver solo los ingresos de esa categoría; **Todas** = todos.
- [ ] Abre un ingreso y **anúlalo** con motivo: queda "Anulado" y su categoría baja ese monto.
- [ ] El **lápiz** de una tarjeta cambia el nombre o la deja de usar (ya no aparece al registrar).
- [ ] Sin internet también funciona; se envía al reconectar. El cobrador no ve este módulo.
- [ ] En la **Bitácora**, tipo **Ingresos extras**: "… registró un ingreso de $… en …".

Capturas de referencia: `docs/capturas/ingresos-*.png` y `docs/capturas/cobranza-deben-*.png`.

### Gastos (M9)

Primero actualiza el servidor (una vez): `docker compose exec api php artisan migrate`.

- [ ] En **Dinero → Salidas** (antes "Gastos"), arriba hay una lista desplegable con cada fondo y
      su saldo: **Cuotas del agua** (lo cobrado) y uno por cada categoría de Entradas. Elegir uno =
      ver solo sus gastos.
- [ ] El **+** registra un gasto: de qué fondo sale, en qué se gastó, monto, fecha, nota y el
      comprobante (foto o PDF, con **Elegir archivo**). Si el monto es mayor a lo que hay en el
      fondo, no lo deja ("En … solo hay $…").
- [ ] Guarda uno sin comprobante: queda "Sin comprobante". Ábrelo y usa **Adjuntar**; con
      internet se sube solo al sincronizar. **Ver** lo abre (en otro equipo lo descarga).
- [ ] Anula un gasto con motivo: el dinero vuelve a su fondo (también baja/sube la tarjeta en
      Ingresos extras).
- [ ] En la **Bitácora**, tipo **Gastos**: "… registró un gasto de $… por «…», del fondo …".

### Entregas y cortes (M10)

- [ ] Cobra algo como `cobrador@sanisidro.test` y sincroniza. En **Entregas y cortes → Por
      entregar** ve su corte: recibos y total. **Imprimir corte** abre el PDF con líneas de firma.
- [ ] Entra como `admin@sanisidro.test`: en **Por entregar** aparece cada quien que cobró con lo
      que tiene. Abre el de José, escribe lo que contaste y **Registrar entrega**. Si no coincide
      ("Faltan $50.00") pide explicar en la nota.
- [ ] En **Entregas hechas** queda la entrega: completa o con su diferencia. Anúlala con motivo:
      sus recibos vuelven a **Por entregar**.
- [ ] Un recibo no se entrega dos veces, ni aunque dos equipos lo registren sin internet (el
      segundo queda "No aceptada").

### Alertas (M11)

- [ ] **Alertas** ya no está en el menú: es la **campanita** de arriba, con un número rojo cuando
      hay algo por revisar. Muestra lo que hay que revisar, lo grave primero: entregas con faltante o
      sobrante, recibos anulados que ya se habían entregado, fondos en negativo, gastos sin
      comprobante, dinero con más de 7 días sin entregar y cambios que el servidor no aceptó.
- [ ] Cada una tiene un botón que lleva a su pantalla; al resolverla (adjuntar el comprobante,
      por ejemplo) desaparece. En **Inicio** el administrador ve "Hay N alertas por revisar".

### Reportes (M12)

- [ ] En **Reportes** elige **Este mes**, **Mes pasado**, **Este año** o las fechas. Arriba ves
      lo que entró, lo que salió y el saldo de todos los fondos.
- [ ] **Ver e imprimir** abre el PDF (de ahí Cmd+P / Ctrl+P) y **Guardar PDF** lo guarda:
      Resumen del periodo, Cobranza por cobrador, Adeudos, Gastos e Ingresos extras.
- [ ] Funciona sin internet con lo último sincronizado.

Capturas de referencia: `docs/capturas/gastos-*.png`, `entregas-*.png`, `alertas-*.png`,
`reportes-*.png` y los ejemplos `corte-ejemplo.pdf` y `reporte-resumen-ejemplo.pdf`.

### Cierre por inactividad

- [ ] Deja la app sin tocar teclado ni ratón **30 minutos**: se cierra la sesión y el login
      avisa "La sesión se cerró tras 30 minutos sin actividad".

### Una comunidad no ve a la otra

- [ ] Como `admin@sanisidro.test`, en **Usuarios y permisos** solo aparecen personas de
      San Isidro; nunca `admin@lacanada.test`.
- [ ] Cierra sesión y, con el servidor encendido, entra con `admin@lacanada.test` en este mismo
      equipo: entra, y tras sincronizar solo ves la gente, familias y cobros de La Cañada; nada
      de San Isidro (ni en la bitácora).
- [ ] Vuelve a entrar con `admin@sanisidro.test`: el equipo regresa a San Isidro y descarga sus
      datos de nuevo.
- [ ] Sin internet, haz un cambio (por ejemplo, registra una familia), cierra sesión y, ya con
      internet, entra con `admin@lacanada.test`: no deja, porque hay "1 cambio(s) de la comunidad
      San Isidro que todavía no se envían". Entra con `admin@sanisidro.test`, sincroniza y luego sí.

---

## Utilidades

**Borrar los datos locales de la app en la Mac** (empezar como equipo nuevo): cierra la app y en
Terminal:

```bash
rm -rf ~/Library/Application\ Support/SINAGUA
```

En Windows, borra la carpeta `%LOCALAPPDATA%\SINAGUA`.

**Volver a compilar la app** (necesita Docker; tarda unos minutos):

```bash
cd ~/Desktop/SINAGUA_ESCRITORIO/frontend
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:8.0 sh -c \
  'dotnet publish src/Sinagua.Desktop -c Release -r osx-arm64 --self-contained -o dist/mac/SINAGUA.app/Contents/MacOS && \
   dotnet publish src/Sinagua.Desktop -c Release -r win-x64 --self-contained -o dist/windows/SINAGUA'
mkdir -p dist/mac/SINAGUA.app/Contents/Resources
cp packaging/mac/Info.plist dist/mac/SINAGUA.app/Contents/Info.plist
cp packaging/mac/SINAGUA.icns dist/mac/SINAGUA.app/Contents/Resources/SINAGUA.icns
codesign --force --deep -s - dist/mac/SINAGUA.app
```

`packaging/mac` trae el `Info.plist` y el ícono de SINAGUA (la gota con agua). Si el Dock sigue
mostrando el ícono viejo, cierra la app y vuelve a abrirla (o reinicia el Dock con `killall Dock`).

**Ver lo que quedó en la bitácora** del servidor:

```bash
cd ~/Desktop/SINAGUA_ESCRITORIO/backend
docker compose exec postgres psql -U postgres -d sinagua -c "select created_at, action, entity from audit_logs order by id desc limit 20"
```

---

## Perfiles y seguridad (rama perfiles-seguridad)

Los correos de prueba (PIN de activación y códigos) se ven en **http://localhost:8025** (Mailpit);
no salen a internet.

**Superadministrador** (`superadmin@sinagua.test`), pantalla **Comunidades**:
1. Botón **Mi PIN**: crea tu PIN de seguridad de 6 números (pide tu contraseña).
2. Menú **⋮** de una comunidad › **Cambiar administrador**: elige a la persona, escribe tu PIN y
   decide si el administrador anterior se desactiva o queda como cobrador. Prueba un PIN equivocado:
   te dice cuántos intentos quedan; al quinto se bloquea 15 minutos.
3. Menú **⋮** › **Activar / Desactivar comunidad**: desactivada, nadie de ella entra ni sincroniza.
4. Menú **⋮** › **Dar de alta por correo**: nombre, correo y si será administrador o cobrador.
   Abre Mailpit, copia el PIN y en la pantalla de entrar pulsa **Activar mi cuenta** (o abre el
   enlace del correo). Pide contraseña nueva y una foto JPG o PNG.

**Administrador**: la primera vez que entra en un equipo le llega un código al correo (Mailpit).
En **Cuotas y paquetes › Cómo se cobra › Salidas del cobrador** pone el tope. En
**Autorizaciones** genera el código para una salida grande del cobrador.

**Cobrador**: en **Dinero › Salidas**, una salida mayor al tope pide el código del administrador
(con internet). Menor al tope se guarda aunque no haya internet.

Si el superadministrador olvida su PIN: `docker compose exec api php artisan sinagua:borrar-pin superadmin@sinagua.test`.

Para la nube, ver [DESPLIEGUE-NUBE.md](DESPLIEGUE-NUBE.md).
