"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const path = require("path");

const {
  jidToPhone,
  phoneToJid,
  toGroupJid,
  resolveCachePath,
  safeFileName,
  safeExtension,
  isSendableUrl,
} = require("./helpers");

const ROOT = path.resolve("/app/media_cache");

test("resolveCachePath refuses directory traversal", () => {
  // The payload that mattered: auth_state/creds.json is the WhatsApp session, and reading it is
  // full account takeover. GET /api/media/:mediaId/download used to path.join this straight in.
  const attacks = [
    "../../auth_state/creds.json",
    "../creds.json",
    "..",
    "../",
    "....//creds.json",
    "/etc/passwd",
    "/app/auth_state/creds.json",
    "foo/../../bar",
    "a\u0000b.png",
    ".hidden",
    ".",
    "",
    "x".repeat(256),
  ];

  for (const attack of attacks) {
    assert.equal(
      resolveCachePath(ROOT, attack),
      null,
      `expected ${JSON.stringify(attack)} to be rejected`
    );
  }
});

test("resolveCachePath refuses non-strings and metadata files", () => {
  for (const value of [null, undefined, 42, {}, [], Buffer.from("x")]) {
    assert.equal(resolveCachePath(ROOT, value), null);
  }
  // Metadata holds the original filename; it is not itself downloadable content.
  assert.equal(resolveCachePath(ROOT, "abc.meta.json"), null);
});

test("resolveCachePath accepts the ids the bridge actually mints", () => {
  const id = "3f8c1e2a-1111-2222-3333-444455556666.png";
  assert.equal(resolveCachePath(ROOT, id), path.join(ROOT, id));
  assert.equal(resolveCachePath(ROOT, "no-extension"), path.join(ROOT, "no-extension"));
});

test("resolveCachePath never escapes the cache root", () => {
  for (const id of ["a.png", "b-c_d.pdf", "E1.mp4"]) {
    const resolved = resolveCachePath(ROOT, id);
    assert.ok(resolved.startsWith(ROOT + path.sep), `${resolved} escaped ${ROOT}`);
    assert.equal(path.dirname(resolved), ROOT);
  }
});

test("safeFileName strips CR/LF so Content-Disposition cannot be injected", () => {
  const injected = 'report.pdf"\r\nSet-Cookie: admin=1\r\n\r\n<html>';
  const cleaned = safeFileName(injected, "fallback");

  assert.ok(!cleaned.includes("\r"), "carriage return survived");
  assert.ok(!cleaned.includes("\n"), "line feed survived");
  assert.ok(!cleaned.includes('"'), "quote survived");
});

test("safeFileName strips path separators and falls back when nothing is left", () => {
  assert.ok(!safeFileName("../../etc/passwd", "fb").includes("/"));
  assert.equal(safeFileName("", "fb"), "fb");
  assert.equal(safeFileName(null, "fb"), "fb");
  // path.basename("///") is "", so there is nothing left to keep.
  assert.equal(safeFileName("///", "fb"), "fb");
  // ...whereas a name made only of control characters collapses to underscores. Any result is
  // acceptable as long as nothing dangerous survives.
  const collapsed = safeFileName("\r\n\t", "fb");
  assert.ok(!/[\u0000-\u001f]/.test(collapsed), `control chars survived in ${JSON.stringify(collapsed)}`);
});

test("safeFileName keeps ordinary names readable and bounded", () => {
  assert.equal(safeFileName("Quarterly Report.pdf", "fb"), "Quarterly Report.pdf");
  assert.ok(safeFileName("a".repeat(500) + ".pdf", "fb").length <= 200);
});

test("safeExtension only trusts a short alphanumeric extension", () => {
  assert.equal(safeExtension("photo.png"), ".png");
  assert.equal(safeExtension("archive.tar.gz"), ".gz");
  assert.equal(safeExtension("noext"), "");
  assert.equal(safeExtension("weird.this-is-not-an-extension"), "");
  assert.equal(safeExtension("../../evil.sh"), ".sh");
  assert.equal(safeExtension(null), "");
});

test("isSendableUrl rejects everything Baileys would read off local disk", () => {
  // Baileys accepts a filesystem path in { url }, so anything non-http exfiltrates host files.
  for (const value of [
    "/app/auth_state/creds.json",
    "./creds.json",
    "file:///etc/passwd",
    "data:text/plain;base64,aGk=",
    "ftp://example.com/x",
    "",
    null,
    undefined,
    42,
  ]) {
    assert.equal(isSendableUrl(value), false, `expected ${JSON.stringify(value)} to be rejected`);
  }
});

test("isSendableUrl accepts http and https", () => {
  assert.equal(isSendableUrl("http://example.com/a.png"), true);
  assert.equal(isSendableUrl("https://example.com/a.png"), true);
});

test("jidToPhone strips the device suffix", () => {
  assert.equal(jidToPhone("27831234567:12@s.whatsapp.net"), "+27831234567");
  assert.equal(jidToPhone("14155550001@s.whatsapp.net"), "+14155550001");
});

test("jidToPhone returns null for unusable input", () => {
  for (const value of [null, undefined, "", 42, "@s.whatsapp.net"]) {
    assert.equal(jidToPhone(value), null);
  }
});

test("phoneToJid and toGroupJid round-trip the formats the bridge sends", () => {
  assert.equal(phoneToJid("+14155550001"), "14155550001@s.whatsapp.net");
  assert.equal(phoneToJid("14155550001"), "14155550001@s.whatsapp.net");
  assert.equal(toGroupJid("1203630"), "1203630@g.us");
  assert.equal(toGroupJid("1203630@g.us"), "1203630@g.us");
});
