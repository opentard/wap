const {
  default: makeWASocket,
  useMultiFileAuthState,
  DisconnectReason,
  fetchLatestBaileysVersion,
  makeCacheableSignalKeyStore,
  downloadMediaMessage,
} = require("@whiskeysockets/baileys");
const express = require("express");
const multer = require("multer");
const pino = require("pino");
const QRCode = require("qrcode");
const crypto = require("crypto");
const fs = require("fs");
const path = require("path");

const PORT = parseInt(process.env.PORT || "3001", 10);
const WEBHOOK_URL = process.env.WEBHOOK_URL || "http://localhost:8080";
const AUTH_STATE_DIR = process.env.AUTH_STATE_DIR || "./auth_state";
const MEDIA_CACHE_DIR = process.env.MEDIA_CACHE_DIR || "./media_cache";
// Shared secret proving to the C# server that a webhook came from this bridge. Must match
// WHATSAPP__WEBHOOKVERIFYTOKEN on the server; empty on both sides disables the check.
const WEBHOOK_TOKEN = process.env.WEBHOOK_TOKEN || "";

const logger = pino({ level: "info" });

// Ensure directories exist
fs.mkdirSync(AUTH_STATE_DIR, { recursive: true });
fs.mkdirSync(MEDIA_CACHE_DIR, { recursive: true });

// --- State ---
let sock = null;
let currentQr = null;
let connectionStatus = "disconnected";

// --- Helpers (unit tested in lib/helpers.test.js) ---
const {
  ALLOWED_MEDIA_TYPES,
  jidToPhone,
  phoneToJid,
  toGroupJid,
  resolveCachePath: resolveCachePathIn,
  safeFileName,
  safeExtension,
  isSendableUrl,
} = require("./lib/helpers");

const MEDIA_CACHE_ROOT = path.resolve(MEDIA_CACHE_DIR);
const resolveCachePath = (mediaId) => resolveCachePathIn(MEDIA_CACHE_ROOT, mediaId);

// Clears a directory's contents without removing the directory itself. AUTH_STATE_DIR is a Docker
// volume mount point, and rmSync on a mount point fails with EBUSY — which used to throw straight
// out of the connection.update handler on logout.
function clearDirectory(dir) {
  try {
    for (const entry of fs.readdirSync(dir)) {
      fs.rmSync(path.join(dir, entry), { recursive: true, force: true });
    }
  } catch (err) {
    logger.error({ err, dir }, "Failed to clear directory");
  }
}

// Inbound attachments are downloaded straight into a Buffer, so an oversized one is a remote OOM
// and a disk-fill in one. Cap what we are willing to keep.
const MAX_MEDIA_BYTES = parseInt(process.env.MAX_MEDIA_BYTES || String(64 * 1024 * 1024), 10);

function saveMediaToCache(buffer, mimeType, fileName) {
  if (!Buffer.isBuffer(buffer)) return null;
  if (buffer.length > MAX_MEDIA_BYTES) {
    logger.warn(
      { bytes: buffer.length, limit: MAX_MEDIA_BYTES },
      "Media exceeds MAX_MEDIA_BYTES — not cached"
    );
    return null;
  }

  const mediaId = crypto.randomUUID() + safeExtension(fileName);
  const cachePath = path.join(MEDIA_CACHE_ROOT, mediaId);
  fs.writeFileSync(cachePath, buffer);
  fs.writeFileSync(
    cachePath + ".meta.json",
    JSON.stringify({
      mimeType: typeof mimeType === "string" ? mimeType : "application/octet-stream",
      fileName: safeFileName(fileName, `media_${mediaId}`),
    })
  );
  return mediaId;
}

function loadMediaFromCache(mediaId) {
  const cachePath = resolveCachePath(mediaId);
  if (!cachePath || !fs.existsSync(cachePath)) return null;

  const data = fs.readFileSync(cachePath);
  let meta = { mimeType: "application/octet-stream", fileName: mediaId };
  const metaPath = cachePath + ".meta.json";
  if (fs.existsSync(metaPath)) {
    try {
      meta = JSON.parse(fs.readFileSync(metaPath, "utf8"));
    } catch (err) {
      logger.warn({ err, mediaId }, "Unreadable media metadata; falling back to defaults");
    }
  }
  return { data, ...meta };
}

// --- Periodic media cache cleanup (delete files older than 24h) ---
setInterval(() => {
  const cutoff = Date.now() - 24 * 60 * 60 * 1000;
  try {
    for (const file of fs.readdirSync(MEDIA_CACHE_DIR)) {
      const filePath = path.join(MEDIA_CACHE_DIR, file);
      const stat = fs.statSync(filePath);
      if (stat.mtimeMs < cutoff) fs.unlinkSync(filePath);
    }
  } catch (err) {
    logger.error({ err }, "Media cache cleanup error");
  }
}, 60 * 60 * 1000); // Every hour

// --- Forward inbound messages to C# server ---
const WEBHOOK_RETRIES = 4;
const WEBHOOK_RETRY_BASE_MS = 500;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// The C# server is usually still booting when the first messages land (compose starts both at
// once), and a single failed POST used to drop the message permanently. Retry with backoff.
async function forwardToWebhook(messages) {
  for (let attempt = 1; attempt <= WEBHOOK_RETRIES; attempt++) {
    try {
      const res = await fetch(`${WEBHOOK_URL}/webhooks/whatsapp`, {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          ...(WEBHOOK_TOKEN ? { "X-Webhook-Token": WEBHOOK_TOKEN } : {}),
        },
        body: JSON.stringify({ messages }),
        signal: AbortSignal.timeout(10_000),
      });
      if (res.ok) return true;
      logger.warn({ status: res.status, attempt }, "Webhook forward rejected");
    } catch (err) {
      logger.warn({ err, attempt }, "Webhook forward error");
    }

    if (attempt < WEBHOOK_RETRIES) {
      await sleep(WEBHOOK_RETRY_BASE_MS * 2 ** (attempt - 1));
    }
  }

  logger.error(
    { count: messages.length, ids: messages.map((m) => m.id) },
    "Webhook forward failed after all retries — messages dropped"
  );
  return false;
}

// --- Baileys connection ---
const MAX_RECONNECT_DELAY_MS = 60_000;
let reconnectAttempts = 0;
let reconnectTimer = null;

// A bare startSocket() on every close spins into a tight reconnect loop whenever WhatsApp is
// refusing the connection, and stacks overlapping sockets. Back off, and only ever have one timer.
function scheduleReconnect(reason) {
  if (reconnectTimer) return;

  const delay = Math.min(1000 * 2 ** reconnectAttempts, MAX_RECONNECT_DELAY_MS);
  reconnectAttempts++;
  logger.info({ reason, delay, attempt: reconnectAttempts }, "Connection closed, reconnecting");

  reconnectTimer = setTimeout(() => {
    reconnectTimer = null;
    startSocket().catch((err) => {
      logger.error({ err }, "Reconnect failed");
      scheduleReconnect("reconnect_error");
    });
  }, delay);
}

async function startSocket() {
  const { state, saveCreds } = await useMultiFileAuthState(AUTH_STATE_DIR);
  const { version } = await fetchLatestBaileysVersion();

  sock = makeWASocket({
    version,
    auth: {
      creds: state.creds,
      keys: makeCacheableSignalKeyStore(state.keys, logger),
    },
    logger: logger.child({ module: "baileys" }),
    printQRInTerminal: true,
  });

  sock.ev.on("creds.update", saveCreds);

  sock.ev.on("connection.update", (update) => {
    const { connection, lastDisconnect, qr } = update;

    if (qr) {
      currentQr = qr;
      connectionStatus = "qr_ready";
      logger.info("QR code available — scan with WhatsApp mobile app");
    }

    if (connection === "open") {
      currentQr = null;
      connectionStatus = "connected";
      reconnectAttempts = 0;
      logger.info("Connected to WhatsApp");
    }

    if (connection === "close") {
      currentQr = null;
      connectionStatus = "disconnected";
      const reason = lastDisconnect?.error?.output?.statusCode;
      if (reason === DisconnectReason.loggedOut) {
        logger.info("Logged out — clearing auth state");
        clearDirectory(AUTH_STATE_DIR);
        reconnectAttempts = 0;
      }
      scheduleReconnect(reason);
    }
  });

  sock.ev.on("messages.upsert", async ({ messages: msgs, type }) => {
    if (type !== "notify") return;

    const outbound = [];
    for (const msg of msgs) {
      // Skip messages sent by us
      if (msg.key.fromMe) continue;
      if (!msg.message) continue;

      const remoteJid = msg.key.remoteJid;
      if (typeof remoteJid !== "string") continue;

      // Skip status broadcasts and newsletters — they are not conversations.
      if (remoteJid === "status@broadcast" || remoteJid.endsWith("@newsletter")) continue;

      const isGroup = remoteJid.endsWith("@g.us");
      const groupId = isGroup ? remoteJid.replace("@g.us", "") : null;

      // In a group, remoteJid is the group itself — the actual human is key.participant. Without
      // this, `from` came back as the group id and replies were addressed to a non-existent number.
      const senderJid = isGroup ? msg.key.participant : remoteJid;
      const from = jidToPhone(senderJid);
      if (!from) continue;

      const senderName = msg.pushName || "Unknown";

      let msgType = "text";
      let text = null;
      let image = null;
      let document = null;
      let audio = null;
      let video = null;

      const m = msg.message;

      if (m.conversation || m.extendedTextMessage) {
        msgType = "text";
        text = { body: m.conversation || m.extendedTextMessage?.text || "" };
      } else if (m.imageMessage) {
        msgType = "image";
        try {
          const buffer = await downloadMediaMessage(msg, "buffer", {}, { logger });
          const mediaId = saveMediaToCache(
            buffer,
            m.imageMessage.mimetype,
            m.imageMessage.fileName
          );
          image = {
            id: mediaId,
            mime_type: m.imageMessage.mimetype,
            caption: m.imageMessage.caption || null,
          };
        } catch (err) {
          logger.error({ err }, "Failed to download image");
          image = { id: null, mime_type: m.imageMessage.mimetype, caption: m.imageMessage.caption || null };
        }
      } else if (m.documentMessage) {
        msgType = "document";
        try {
          const buffer = await downloadMediaMessage(msg, "buffer", {}, { logger });
          const mediaId = saveMediaToCache(
            buffer,
            m.documentMessage.mimetype,
            m.documentMessage.fileName
          );
          document = {
            id: mediaId,
            mime_type: m.documentMessage.mimetype,
            caption: m.documentMessage.caption || null,
            filename: m.documentMessage.fileName || null,
          };
        } catch (err) {
          logger.error({ err }, "Failed to download document");
          document = { id: null, mime_type: m.documentMessage.mimetype, caption: null };
        }
      } else if (m.audioMessage) {
        msgType = "audio";
        try {
          const buffer = await downloadMediaMessage(msg, "buffer", {}, { logger });
          const mediaId = saveMediaToCache(buffer, m.audioMessage.mimetype, null);
          audio = { id: mediaId, mime_type: m.audioMessage.mimetype, caption: null };
        } catch (err) {
          logger.error({ err }, "Failed to download audio");
          audio = { id: null, mime_type: m.audioMessage.mimetype, caption: null };
        }
      } else if (m.videoMessage) {
        msgType = "video";
        try {
          const buffer = await downloadMediaMessage(msg, "buffer", {}, { logger });
          const mediaId = saveMediaToCache(
            buffer,
            m.videoMessage.mimetype,
            m.videoMessage.fileName
          );
          video = {
            id: mediaId,
            mime_type: m.videoMessage.mimetype,
            caption: m.videoMessage.caption || null,
          };
        } catch (err) {
          logger.error({ err }, "Failed to download video");
          video = { id: null, mime_type: m.videoMessage.mimetype, caption: null };
        }
      } else {
        // Unsupported message type — skip
        continue;
      }

      outbound.push({
        id: msg.key.id,
        from,
        senderName,
        timestamp: msg.messageTimestamp?.toString(),
        type: msgType,
        text,
        image,
        document,
        audio,
        video,
        group_id: groupId,
      });
    }

    if (outbound.length > 0) {
      await forwardToWebhook(outbound);
    }
  });
}

// --- Express REST API ---
const app = express();
app.use(express.json({ limit: "1mb" }));

const MAX_UPLOAD_BYTES = 64 * 1024 * 1024;
const upload = multer({
  storage: multer.memoryStorage(),
  limits: { fileSize: MAX_UPLOAD_BYTES, files: 1 },
});

function requireSocket(res) {
  if (!sock || connectionStatus !== "connected") {
    res.status(503).json({ error: `WhatsApp not connected (status: ${connectionStatus})` });
    return false;
  }
  return true;
}

function requireString(res, value, field) {
  if (typeof value !== "string" || value.trim().length === 0) {
    res.status(400).json({ error: `${field} is required` });
    return false;
  }
  return true;
}

// --- Auth endpoints ---

app.get("/api/auth/qr", async (req, res) => {
  if (connectionStatus === "connected") {
    return res.json({ status: "connected", qr: null });
  }
  if (!currentQr) {
    return res.json({ status: "waiting_for_qr", qr: null });
  }
  try {
    const qrPng = await QRCode.toDataURL(currentQr);
    return res.json({ status: "qr_ready", qr: qrPng });
  } catch (err) {
    return res.status(500).json({ error: "Failed to generate QR code" });
  }
});

app.get("/api/auth/status", (req, res) => {
  const phoneNumber = sock?.user?.id ? jidToPhone(sock.user.id) : null;
  res.json({ status: connectionStatus, phoneNumber });
});

app.post("/api/auth/logout", async (req, res) => {
  try {
    if (sock) await sock.logout();
    clearDirectory(AUTH_STATE_DIR);
    res.json({ success: true });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

// --- Messaging endpoints ---

app.post("/api/messages/send-text", async (req, res) => {
  try {
    const { to, text } = req.body || {};
    if (!requireString(res, to, "to") || !requireString(res, text, "text")) return;
    if (!requireSocket(res)) return;

    const result = await sock.sendMessage(phoneToJid(to), { text });
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    logger.error({ err }, "send-text failed");
    res.status(500).json({ error: err.message });
  }
});

app.post("/api/messages/send-media", async (req, res) => {
  try {
    const { to, mediaType, mediaUrl, caption, filename } = req.body || {};
    if (!requireString(res, to, "to")) return;
    if (!ALLOWED_MEDIA_TYPES.has(mediaType)) {
      return res.status(400).json({
        error: `mediaType must be one of: ${[...ALLOWED_MEDIA_TYPES].join(", ")}`,
      });
    }
    if (!isSendableUrl(mediaUrl)) {
      return res.status(400).json({ error: "mediaUrl must be an http(s) URL" });
    }
    if (!requireSocket(res)) return;

    // Baileys reads caption/fileName from the TOP level of the content object. Nesting them inside
    // the media object silently dropped every caption and document filename.
    const content = { [mediaType]: { url: mediaUrl } };
    if (caption) content.caption = caption;
    if (filename) content.fileName = safeFileName(filename, "file");

    const result = await sock.sendMessage(phoneToJid(to), content);
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    logger.error({ err }, "send-media failed");
    res.status(500).json({ error: err.message });
  }
});

app.post("/api/messages/send-media-by-id", async (req, res) => {
  try {
    const { to, mediaType, mediaId, caption, filename } = req.body || {};
    if (!requireString(res, to, "to")) return;
    if (!ALLOWED_MEDIA_TYPES.has(mediaType)) {
      return res.status(400).json({
        error: `mediaType must be one of: ${[...ALLOWED_MEDIA_TYPES].join(", ")}`,
      });
    }

    const cached = loadMediaFromCache(mediaId);
    if (!cached) {
      return res.status(404).json({ error: "Media not found in cache" });
    }
    if (!requireSocket(res)) return;

    const content = { [mediaType]: cached.data };
    if (caption) content.caption = caption;
    if (filename) content.fileName = safeFileName(filename, cached.fileName);
    content.mimetype = cached.mimeType;

    const result = await sock.sendMessage(phoneToJid(to), content);
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    logger.error({ err }, "send-media-by-id failed");
    res.status(500).json({ error: err.message });
  }
});

// --- Media endpoints ---

app.post("/api/media/upload", upload.single("file"), (req, res) => {
  try {
    if (!req.file) {
      return res.status(400).json({ error: "file is required (multipart field 'file')" });
    }
    const mimeType = req.body?.mimeType || req.file.mimetype;
    const fileName = req.body?.fileName || req.file.originalname;
    const mediaId = saveMediaToCache(req.file.buffer, mimeType, fileName);
    res.json({ id: mediaId });
  } catch (err) {
    logger.error({ err }, "media upload failed");
    res.status(500).json({ error: err.message });
  }
});

app.get("/api/media/:mediaId/download", (req, res) => {
  const cached = loadMediaFromCache(req.params.mediaId);
  if (!cached) {
    return res.status(404).json({ error: "Media not found" });
  }
  res.set("Content-Type", cached.mimeType);
  res.set(
    "Content-Disposition",
    `attachment; filename="${safeFileName(cached.fileName, "download")}"`
  );
  res.send(cached.data);
});

// --- Group endpoints ---

app.post("/api/messages/send-group-text", async (req, res) => {
  try {
    const { groupId, text } = req.body || {};
    if (!requireString(res, groupId, "groupId") || !requireString(res, text, "text")) return;
    if (!requireSocket(res)) return;

    const result = await sock.sendMessage(toGroupJid(groupId), { text });
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    logger.error({ err }, "send-group-text failed");
    res.status(500).json({ error: err.message });
  }
});

app.get("/api/groups", async (req, res) => {
  try {
    if (!requireSocket(res)) return;
    const groups = await sock.groupFetchAllParticipating();
    const data = Object.values(groups).map((g) => ({
      id: g.id.replace("@g.us", ""),
      name: g.subject || "",
      admin: null,
    }));
    res.json({ data });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

// --- Health ---
app.get("/health", (req, res) => {
  res.json({ status: connectionStatus });
});

// --- Express error handler (multer limits, malformed JSON, ...) ---
// eslint-disable-next-line no-unused-vars
app.use((err, req, res, next) => {
  logger.error({ err, path: req.path }, "Request failed");
  if (res.headersSent) return;
  const status = err.status || (err.code === "LIMIT_FILE_SIZE" ? 413 : 500);
  res.status(status).json({ error: err.message || "Internal error" });
});

// Keep a stray rejection from taking the WhatsApp session down with the process.
process.on("unhandledRejection", (err) => logger.error({ err }, "Unhandled promise rejection"));
process.on("uncaughtException", (err) => logger.error({ err }, "Uncaught exception"));

// --- Start ---
app.listen(PORT, () => {
  logger.info({ port: PORT }, "Bridge REST API listening");
  startSocket().catch((err) => {
    logger.error({ err }, "Initial WhatsApp connection failed");
    scheduleReconnect("startup_error");
  });
});
