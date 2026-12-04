// Servidor de mensajes en vivo de SINAGUA (chat de los reportes en la app móvil).
//
// Habla lo básico del protocolo de Pusher, así la API y la app usan un estándar conocido:
// - Los teléfonos abren un WebSocket en /app/{key} y se suscriben a canales privados
//   ("private-reporte.{id}") con una firma que les da la API solo si pueden ver ese reporte.
// - La API publica cada mensaje con POST /apps/{app_id}/events firmado con el secreto.
// - El único evento que manda un teléfono es "client-escribiendo" (los tres puntitos del chat).
// No guarda nada: los mensajes viven en la base de datos de la API.
import { createHash, createHmac, timingSafeEqual } from 'node:crypto';
import { createServer } from 'node:http';
import { WebSocketServer } from 'ws';

const APP_ID = process.env.TIEMPO_REAL_APP_ID ?? 'sinagua';
const KEY = process.env.TIEMPO_REAL_KEY ?? 'sinagua-app';
const SECRET = process.env.TIEMPO_REAL_SECRET ?? '';
const PORT = Number(process.env.PORT ?? 6001);
const MAX_BODY = 64 * 1024;

if (!SECRET) {
  console.error('Falta TIEMPO_REAL_SECRET.');
  process.exit(1);
}

const hmac = (texto) => createHmac('sha256', SECRET).update(texto).digest('hex');
const igual = (a, b) => a.length === b.length && timingSafeEqual(Buffer.from(a), Buffer.from(b));
const canales = new Map(); // canal -> Set de sockets

function enviar(socket, event, data, channel) {
  if (socket.readyState !== socket.OPEN) return;
  socket.send(JSON.stringify({ event, data: typeof data === 'string' ? data : JSON.stringify(data), ...(channel ? { channel } : {}) }));
}

function quitar(socket) {
  for (const canal of socket.canales) {
    const set = canales.get(canal);
    set?.delete(socket);
    if (set && set.size === 0) canales.delete(canal);
  }
  socket.canales.clear();
}

// ---- Publicar desde la API ----
function publicar(req, res, cuerpo) {
  const url = new URL(req.url, 'http://x');
  const query = Object.fromEntries(url.searchParams);
  const firma = query.auth_signature ?? '';
  delete query.auth_signature;
  const ordenado = Object.keys(query).sort().map((k) => `${encodeURIComponent(k)}=${encodeURIComponent(query[k])}`).join('&');
  const esperado = hmac(`POST\n${url.pathname}\n${ordenado}`);
  const md5 = createHash('md5').update(cuerpo).digest('hex');
  const reciente = Math.abs(Date.now() / 1000 - Number(query.auth_timestamp ?? 0)) < 600;

  if (query.auth_key !== KEY || !igual(firma, esperado) || query.body_md5 !== md5 || !reciente) {
    res.writeHead(401).end('{"error":"firma"}');
    return;
  }

  let evento;
  try {
    evento = JSON.parse(cuerpo);
  } catch {
    res.writeHead(400).end('{"error":"json"}');
    return;
  }
  for (const canal of evento.channels ?? []) {
    for (const socket of canales.get(canal) ?? []) enviar(socket, evento.name, evento.data, canal);
  }
  res.writeHead(200, { 'Content-Type': 'application/json' }).end('{}');
}

const servidor = createServer((req, res) => {
  if (req.method === 'GET' && req.url === '/') {
    res.writeHead(200, { 'Content-Type': 'application/json' }).end('{"ok":true}');
    return;
  }
  if (req.method === 'POST' && req.url?.startsWith(`/apps/${APP_ID}/events`)) {
    let cuerpo = '';
    req.on('data', (parte) => {
      cuerpo += parte;
      if (cuerpo.length > MAX_BODY) req.destroy();
    });
    req.on('end', () => publicar(req, res, cuerpo));
    return;
  }
  res.writeHead(404).end();
});

// ---- Teléfonos ----
const wss = new WebSocketServer({ noServer: true, maxPayload: 16 * 1024 });
let contador = 0;

servidor.on('upgrade', (req, socket, head) => {
  const ruta = new URL(req.url, 'http://x').pathname;
  if (ruta !== `/app/${KEY}`) {
    socket.destroy();
    return;
  }
  wss.handleUpgrade(req, socket, head, (ws) => wss.emit('connection', ws));
});

wss.on('connection', (socket) => {
  contador = (contador + 1) % 1e9;
  socket.socketId = `${Math.floor(Math.random() * 1e9)}.${contador}`;
  socket.canales = new Set();
  socket.vivo = true;
  enviar(socket, 'pusher:connection_established', { socket_id: socket.socketId, activity_timeout: 30 });

  socket.on('message', (crudo) => {
    socket.vivo = true;
    let msg;
    try {
      msg = JSON.parse(String(crudo));
    } catch {
      return;
    }
    if (msg.event === 'pusher:ping') {
      enviar(socket, 'pusher:pong', {});
    } else if (msg.event === 'pusher:pong') {
      // sigue vivo
    } else if (msg.event === 'pusher:subscribe') {
      const canal = String(msg.data?.channel ?? '');
      const auth = String(msg.data?.auth ?? '');
      const esperado = `${KEY}:${hmac(`${socket.socketId}:${canal}`)}`;
      if (!canal.startsWith('private-') || !igual(auth, esperado) || socket.canales.size >= 20) {
        enviar(socket, 'pusher:subscription_error', { type: 'AuthError', status: 403 }, canal);
        return;
      }
      if (!canales.has(canal)) canales.set(canal, new Set());
      canales.get(canal).add(socket);
      socket.canales.add(canal);
      enviar(socket, 'pusher_internal:subscription_succeeded', {}, canal);
    } else if (msg.event === 'client-escribiendo') {
      // "Escribiendo…" del chat (evento de cliente de Pusher): pasa directo a los demás teléfonos
      // del mismo reporte, sin tocar la API. Solo en canales de reporte a los que ya entró, poco
      // texto y como mucho uno cada 1.5 s por teléfono.
      const canal = String(msg.channel ?? '');
      const ahora = Date.now();
      if (!canal.startsWith('private-reporte.') || !socket.canales.has(canal) || ahora - (socket.ultimoEscribiendo ?? 0) < 1500) return;
      const datos = typeof msg.data === 'string' ? msg.data : JSON.stringify(msg.data ?? {});
      if (datos.length > 300) return;
      socket.ultimoEscribiendo = ahora;
      for (const otro of canales.get(canal) ?? []) if (otro !== socket) enviar(otro, 'client-escribiendo', datos, canal);
    } else if (msg.event === 'pusher:unsubscribe') {
      const canal = String(msg.data?.channel ?? '');
      canales.get(canal)?.delete(socket);
      socket.canales.delete(canal);
    }
  });

  socket.on('close', () => quitar(socket));
  socket.on('error', () => quitar(socket));
});

// Cierra conexiones muertas (teléfono sin señal) para no acumularlas.
setInterval(() => {
  for (const socket of wss.clients) {
    if (!socket.vivo) {
      socket.terminate();
      continue;
    }
    socket.vivo = false;
    enviar(socket, 'pusher:ping', {});
  }
}, 30000);

servidor.listen(PORT, () => console.log(`Tiempo real de SINAGUA escuchando en el puerto ${PORT}`));
