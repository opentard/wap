"use strict";

const path = require("path");

/**
 * Pure helpers used by the bridge. Kept separate from index.js so they can be unit tested without
 * starting the Express server or a WhatsApp socket — several of them are the only thing standing
 * between a request parameter and the filesystem.
 */

const ALLOWED_MEDIA_TYPES = new Set(["image", "document", "audio", "video"]);

/** "27831234567:12@s.whatsapp.net" -> "+27831234567" (device suffix stripped). */
function jidToPhone(jid) {
  if (typeof jid !== "string" || jid.length === 0) return null;
  const num = jid.split("@")[0].split(":")[0];
  return num.length > 0 ? "+" + num : null;
}

function phoneToJid(phone) {
  return String(phone).replace(/^\+/, "") + "@s.whatsapp.net";
}

function toGroupJid(groupId) {
  return String(groupId).includes("@") ? String(groupId) : groupId + "@g.us";
}

/**
 * Resolves a caller-supplied media id to a path inside the cache directory, or null.
 *
 * Media ids we mint look like "<uuid><ext>". Anything else is refused: path.join would happily
 * accept "../../auth_state/creds.json" and hand back the WhatsApp session credentials, which is
 * full account takeover.
 */
function resolveCachePath(mediaCacheRoot, mediaId) {
  if (typeof mediaId !== "string" || mediaId.length === 0 || mediaId.length > 255) return null;
  if (mediaId !== path.basename(mediaId)) return null;
  if (mediaId.startsWith(".")) return null;
  if (!/^[A-Za-z0-9._-]+$/.test(mediaId)) return null;
  if (mediaId.endsWith(".meta.json")) return null;

  const root = path.resolve(mediaCacheRoot);
  const resolved = path.resolve(root, mediaId);
  if (resolved !== path.join(root, mediaId)) return null;
  if (path.dirname(resolved) !== root) return null;
  return resolved;
}

/**
 * Makes a filename safe to embed in a quoted Content-Disposition value: strips path separators,
 * quotes, backslashes and the control characters (CR/LF included) that would otherwise let a
 * crafted upload name inject extra response headers.
 */
function safeFileName(name, fallback) {
  if (typeof name !== "string" || name.length === 0) return fallback;
  const cleaned = path.basename(name).replace(/[\u0000-\u001f\u007f"\\/]/g, "_").trim();
  return cleaned.length > 0 ? cleaned.slice(0, 200) : fallback;
}

/** Keeps only an extension we are willing to reuse; never trust the sender's. */
function safeExtension(fileName) {
  const raw = fileName ? path.extname(path.basename(String(fileName))) : "";
  return /^\.[A-Za-z0-9]{1,10}$/.test(raw) ? raw : "";
}

/**
 * Baileys treats `{ url }` as "http(s) URL *or* local filesystem path", so an unrestricted value
 * lets a caller exfiltrate any file the process can read by sending it to a WhatsApp contact.
 */
function isSendableUrl(value) {
  if (typeof value !== "string" || value.length === 0) return false;
  try {
    const parsed = new URL(value);
    return parsed.protocol === "http:" || parsed.protocol === "https:";
  } catch {
    return false;
  }
}

module.exports = {
  ALLOWED_MEDIA_TYPES,
  jidToPhone,
  phoneToJid,
  toGroupJid,
  resolveCachePath,
  safeFileName,
  safeExtension,
  isSendableUrl,
};
