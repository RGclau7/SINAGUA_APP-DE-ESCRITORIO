# Servidor de mensajes en vivo (chat de los reportes de la app móvil).
FROM node:22-alpine
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --omit=dev
COPY server.mjs ./
USER node
EXPOSE 6001
CMD ["node", "server.mjs"]
