# Node 18 went end-of-life in April 2025 and stopped receiving security patches; 22 is Active LTS.
FROM node:22-alpine
WORKDIR /app

# package-lock.json is required — `npm ci` fails outright without it.
COPY package.json package-lock.json ./
RUN npm ci --omit=dev

COPY . .

# Runtime state lives in mounted volumes; make them writable by the unprivileged node user.
RUN mkdir -p /app/auth_state /app/media_cache && chown -R node:node /app
USER node

EXPOSE 3001
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:'+(process.env.PORT||3001)+'/health').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"
CMD ["node", "index.js"]
