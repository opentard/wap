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

const logger = pino({ level: "info" });

// Ensure directories exist
fs.mkdirSync(AUTH_STATE_DIR, { recursive: true });
fs.mkdirSync(MEDIA_CACHE_DIR, { recursive: true });

// --- State ---
let sock = null;
let currentQr = null;
let connectionStatus = "disconnected";

// --- JID helpers ---
function phoneToJid(phone) {
  return phone.replace(/^\+/, "") + "@s.whatsapp.net";
}

function jidToPhone(jid) {
  const num = jid.split("@")[0];
  return "+" + num;
}

function toGroupJid(groupId) {
  return groupId.includes("@") ? groupId : groupId + "@g.us";
}

// --- Media cache helpers ---
function saveMediaToCache(buffer, mimeType, fileName) {
  const id = crypto.randomUUID();
  const ext = fileName ? path.extname(fileName) : "";
  const cachePath = path.join(MEDIA_CACHE_DIR, id + ext);
  fs.writeFileSync(cachePath, buffer);
  // Store metadata alongside
  fs.writeFileSync(
    cachePath + ".meta.json",
    JSON.stringify({ mimeType, fileName: fileName || `media_${id}${ext}` })
  );
  return id + ext;
}

function loadMediaFromCache(mediaId) {
  const cachePath = path.join(MEDIA_CACHE_DIR, mediaId);
  if (!fs.existsSync(cachePath)) return null;

  const data = fs.readFileSync(cachePath);
  let meta = { mimeType: "application/octet-stream", fileName: mediaId };
  const metaPath = cachePath + ".meta.json";
  if (fs.existsSync(metaPath)) {
    meta = JSON.parse(fs.readFileSync(metaPath, "utf8"));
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
async function forwardToWebhook(messages) {
  try {
    const res = await fetch(`${WEBHOOK_URL}/webhooks/whatsapp`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ messages }),
    });
    if (!res.ok) {
      logger.error({ status: res.status }, "Webhook forward failed");
    }
  } catch (err) {
    logger.error({ err }, "Webhook forward error");
  }
}

// --- Baileys connection ---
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
      logger.info("Connected to WhatsApp");
    }

    if (connection === "close") {
      currentQr = null;
      connectionStatus = "disconnected";
      const reason = lastDisconnect?.error?.output?.statusCode;
      if (reason === DisconnectReason.loggedOut) {
        logger.info("Logged out — clearing auth state");
        fs.rmSync(AUTH_STATE_DIR, { recursive: true, force: true });
        fs.mkdirSync(AUTH_STATE_DIR, { recursive: true });
      }
      logger.info({ reason }, "Connection closed, reconnecting...");
      startSocket();
    }
  });

  sock.ev.on("messages.upsert", async ({ messages: msgs, type }) => {
    if (type !== "notify") return;

    const outbound = [];
    for (const msg of msgs) {
      // Skip messages sent by us
      if (msg.key.fromMe) continue;
      if (!msg.message) continue;

      const from = jidToPhone(msg.key.remoteJid);
      const isGroup = msg.key.remoteJid.endsWith("@g.us");
      const groupId = isGroup ? msg.key.remoteJid.replace("@g.us", "") : null;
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
app.use(express.json());

const upload = multer({ storage: multer.memoryStorage() });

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
    fs.rmSync(AUTH_STATE_DIR, { recursive: true, force: true });
    fs.mkdirSync(AUTH_STATE_DIR, { recursive: true });
    res.json({ success: true });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

// --- Messaging endpoints ---

app.post("/api/messages/send-text", async (req, res) => {
  try {
    const { to, text } = req.body;
    const result = await sock.sendMessage(phoneToJid(to), { text });
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

app.post("/api/messages/send-media", async (req, res) => {
  try {
    const { to, mediaType, mediaUrl, caption, filename } = req.body;
    const content = { [mediaType]: { url: mediaUrl } };
    if (caption) content[mediaType].caption = caption;
    if (filename) content[mediaType].fileName = filename;

    const result = await sock.sendMessage(phoneToJid(to), content);
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

app.post("/api/messages/send-media-by-id", async (req, res) => {
  try {
    const { to, mediaType, mediaId, caption, filename } = req.body;
    const cached = loadMediaFromCache(mediaId);
    if (!cached) {
      return res.status(404).json({ error: "Media not found in cache" });
    }

    const content = { [mediaType]: cached.data };
    if (caption) content.caption = caption;
    if (filename) content.fileName = filename;
    content.mimetype = cached.mimeType;

    const result = await sock.sendMessage(phoneToJid(to), content);
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

// --- Media endpoints ---

app.post("/api/media/upload", upload.single("file"), (req, res) => {
  try {
    const mimeType = req.body.mimeType || req.file.mimetype;
    const fileName = req.body.fileName || req.file.originalname;
    const mediaId = saveMediaToCache(req.file.buffer, mimeType, fileName);
    res.json({ id: mediaId });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

app.get("/api/media/:mediaId/download", (req, res) => {
  const cached = loadMediaFromCache(req.params.mediaId);
  if (!cached) {
    return res.status(404).json({ error: "Media not found" });
  }
  res.set("Content-Type", cached.mimeType);
  res.set("Content-Disposition", `attachment; filename="${cached.fileName}"`);
  res.send(cached.data);
});

// --- Group endpoints ---

app.post("/api/messages/send-group-text", async (req, res) => {
  try {
    const { groupId, text } = req.body;
    const result = await sock.sendMessage(toGroupJid(groupId), { text });
    res.json({ messages: [{ id: result.key.id }] });
  } catch (err) {
    res.status(500).json({ error: err.message });
  }
});

app.get("/api/groups", async (req, res) => {
  try {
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

// --- Start ---
app.listen(PORT, () => {
  logger.info({ port: PORT }, "Bridge REST API listening");
  startSocket();
});
