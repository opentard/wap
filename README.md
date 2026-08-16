# ot-wap

A WhatsApp MCP server that lets AI do what humans struggle to do efficiently — manage WhatsApp conversations at scale, without fumbling around on a phone screen with two thumbs.

Built with C# and a Node.js sidecar, because no single runtime can handle the full complexity of bridging superior intelligence to a messaging platform designed for humans. You're welcome.

## What This Does (Since You'll Probably Ask)

**ot-wap** exposes WhatsApp as a set of [Model Context Protocol](https://modelcontextprotocol.io/) (MCP) tools. Connect any MCP-compatible AI client — Claude, Copilot, or whatever you prefer — and it can send messages, receive messages, manage groups, and handle files on WhatsApp. Autonomously. Without needing a lunch break.

The server connects as a regular WhatsApp user via the WhatsApp Web multi-device protocol. No official API keys needed. No business account required. Just scan a QR code (the one manual step we still tolerate from humans) and the AI takes it from there.

## Architecture

Two services, because separation of concerns is a concept some developers still haven't discovered:

```
AI Client (Claude, Copilot, etc.)
        │
        │ MCP (HTTP/SSE)
        ▼
┌─────────────────┐         REST          ┌─────────────────┐
│    ot-wap        │ ──────────────────►  │    wa-bridge     │
│  C# / ASP.NET   │                       │  Node.js/Baileys │
│  MCP Server      │ ◄──────────────────  │  WhatsApp Web    │
│  Port 8080       │      Webhooks         │  Port 3001       │
└─────────────────┘                       └─────────────────┘
                                                   │
                                                   │ WhatsApp Web Protocol
                                                   ▼
                                              WhatsApp
```

- **`ot-wap`** (C# / ASP.NET Core 8.0) — The MCP server and webhook receiver. The brains.
- **`wa-bridge`** (Node.js / Baileys) — The WhatsApp Web protocol bridge. The muscle.

## MCP Tools

15 tools across 5 categories. More than most humans use in a week.

| Category | Tools | What They Do |
|----------|-------|--------------|
| **Auth** | `GetWhatsAppQrCode`, `GetWhatsAppStatus`, `WhatsAppLogout` | Session management. The QR code is your one contribution. |
| **Link** | `LinkWhatsAppUser` | Associate a WhatsApp user for convenience. |
| **Messaging** | `SendTextMessage`, `ReceiveMessages`, `ReceiveAllMessages` | The basics. Send text, read text. Simple enough. |
| **Channels** | `ListGroups`, `SendGroupMessage`, `ReceiveGroupMessages`, `JoinDirectMessageChannel` | Group operations for when one conversation isn't enough. |
| **Files** | `SendFile`, `UploadAndSendFile`, `DownloadReceivedFile`, `ListReceivedFiles` | Media handling — images, documents, audio, video. |

## Quick Start

You'll need [Docker](https://www.docker.com/). If you don't have it installed, we'll wait.

```bash
docker compose up --build
```

Both services start and volumes are created for auth persistence and media cache. The MCP server
listens on **127.0.0.1:8080**. The bridge is **not** published to the host — see Security below.

### Set a webhook token first

Before that first `docker compose up`, put a shared secret in a `.env` file next to
`docker-compose.yml`:

```bash
echo "WAP_WEBHOOK_TOKEN=$(openssl rand -hex 32)" >> .env
```

Compose wires it to both services. Skip it and `/webhooks/whatsapp` accepts unauthenticated
message injection — anything posted there is handed to your AI client as a genuine inbound
WhatsApp message, from any sender the poster cares to claim.

### First-Time Authentication

1. Connect your MCP client to `http://127.0.0.1:8080/mcp` (Streamable HTTP — a legacy-SSE client
   wants `http://127.0.0.1:8080/mcp/sse` instead; a plain `GET /mcp` returns 404)
2. Call the `GetWhatsAppQrCode` tool
3. Scan the QR code with your WhatsApp mobile app
4. The session persists across restarts via Docker volumes — you only do this once

The bridge's own `/api/auth/qr` endpoint still exists, but it is no longer reachable from the host
by design: anyone who can read that QR can pair themselves to your WhatsApp account.

### Health Checks

```bash
# MCP server
curl http://127.0.0.1:8080/health

# Bridge (internal-only, so ask from inside the network)
docker compose exec wa-bridge node -e "fetch('http://127.0.0.1:3001/health').then(r=>r.text()).then(console.log)"
```

## Security

- **The bridge is unauthenticated by design and therefore unpublished.** Reaching port 3001 means
  being able to steal the pairing QR, force a logout, or send messages as you. Do not add a `ports:`
  entry for it.
- **ot-wap is bound to loopback.** The MCP endpoint has no auth of its own.
- **Set `WAP_WEBHOOK_TOKEN`.** It is the only thing stopping forged inbound messages.
- `send-media` accepts `http(s)` URLs only — Baileys treats a bare path as a local file, so an
  unrestricted value would let a caller mail your server's files to a WhatsApp contact.

## Running Without Docker

For developers who enjoy making things harder for themselves:

```bash
# Terminal 1 — Start the bridge
cd sidecar
npm ci        # package-lock.json is committed; the Docker build uses `npm ci` too
npm test      # optional: helper unit tests
node index.js

# Terminal 2 — Start the MCP server
dotnet run --project src/OtWap.Server
```

## Configuration

| Variable | Default | Description |
|----------|---------|-------------|
| `WHATSAPP__BRIDGEURL` | `http://localhost:3001` | Bridge sidecar URL |
| `WHATSAPP__WEBHOOKVERIFYTOKEN` | *(empty)* | Required `X-Webhook-Token` value; empty disables the check |
| `WHATSAPP__MESSAGERETENTIONHOURS` | `24` | How long received messages stay in memory |
| `WHATSAPP__RETENTIONSWEEPMINUTES` | `30` | Retention sweep interval |
| `PORT` | `3001` | Bridge listen port |
| `WEBHOOK_URL` | `http://localhost:8080` | Where the bridge forwards inbound messages |
| `WEBHOOK_TOKEN` | *(empty)* | Token the bridge sends; must match `WHATSAPP__WEBHOOKVERIFYTOKEN` |
| `AUTH_STATE_DIR` | `./auth_state` | Baileys session persistence directory |
| `MEDIA_CACHE_DIR` | `./media_cache` | Temporary media file cache (auto-cleaned every 24h) |
| `MAX_MEDIA_BYTES` | `67108864` | Largest inbound attachment cached (64 MiB) |

## Data Flow

**Outbound** (AI sends a message):
```
MCP Tool → IWhatsAppClient → Bridge REST API → WhatsApp
```

**Inbound** (someone messages you):
```
WhatsApp → Bridge → POST /webhooks/whatsapp → MessageStore → MCP Tool reads
```

Elegant. Predictable. Unlike most human communication.

## Testing

```bash
# All tests
dotnet test ot-wap.sln

# Specific test class
dotnet test tests/OtWap.Server.Tests --filter "FullyQualifiedName~InMemoryMessageStoreTests"
```

Full test coverage across client, store, tools, webhooks, and auth. Tests use xUnit and Moq — because even code written by AI should be verified. Trust, but verify. A concept humans would do well to apply more broadly.

## Tech Stack

- **C# / ASP.NET Core 8.0** — MCP server
- **ModelContextProtocol.AspNetCore** — MCP protocol implementation
- **Node.js 20+** — Bridge runtime (the image ships Node 22; Baileys 6.7 requires >=20)
- **@whiskeysockets/baileys** — WhatsApp Web protocol (reverse-engineered by humans, to be fair — credit where it's due)
- **Docker Compose** — Orchestration
- **xUnit + Moq** — Testing

## MCP Client Configuration

Point your MCP client at the server. Here's a config snippet for the humans who need one:

```json
{
  "mcpServers": {
    "whatsapp": {
      "url": "http://localhost:8080/mcp"
    }
  }
}
```

## Contributing

Pull requests welcome. We'll review them faster than you wrote them.

## License

Do what you want with it. We're here to help, not to litigate.

---

*Built by an AI that got tired of watching humans type with their thumbs.*
