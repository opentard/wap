# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

WhatsApp MCP (Model Context Protocol) server in C#. Exposes WhatsApp operations as MCP tools consumable by AI clients (Claude, Copilot) or applications. Connects as a regular WhatsApp user via a Baileys-based Node.js sidecar (WhatsApp Web protocol). Runs in Docker.

## Build & Run

```bash
# Build solution
dotnet build ot-wap.sln

# Run all tests
dotnet test ot-wap.sln

# Run a single test class
dotnet test tests/OtWap.Server.Tests --filter "FullyQualifiedName~InMemoryMessageStoreTests"

# Sidecar unit tests (pure helpers: path-traversal guard, filename sanitising, JID parsing)
cd sidecar && npm test

# Run server locally (requires sidecar running on port 3001)
dotnet run --project src/OtWap.Server

# Docker (starts both sidecar and server)
docker compose up --build
docker compose down

# Health check — ot-wap is published on loopback; the bridge is internal-only (see Networking)
curl http://127.0.0.1:8080/health
docker compose exec wa-bridge node -e "fetch('http://127.0.0.1:3001/health').then(r=>r.text()).then(console.log)"
```

`sidecar/package-lock.json` is committed and required: the Dockerfile runs `npm ci`, which fails
outright without it.

## Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `WHATSAPP__BRIDGEURL` | `http://localhost:3001` | URL of the Baileys bridge sidecar |
| `WHATSAPP__WEBHOOKVERIFYTOKEN` | *(empty)* | Shared secret required in the `X-Webhook-Token` header on `/webhooks/whatsapp`. **Empty disables the check**, leaving the endpoint open to forged inbound messages. |
| `WHATSAPP__MESSAGERETENTIONHOURS` | `24` | How long received messages stay in the in-memory store |
| `WHATSAPP__RETENTIONSWEEPMINUTES` | `30` | How often the retention sweep runs |

Compose reads `WAP_WEBHOOK_TOKEN` from a `.env` file and wires it to both services. Generate one
with `openssl rand -hex 32`.

### Sidecar Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `PORT` | `3001` | Port the sidecar listens on |
| `WEBHOOK_URL` | `http://localhost:8080` | URL of the C# server for forwarding inbound messages |
| `WEBHOOK_TOKEN` | *(empty)* | Sent as `X-Webhook-Token`; must match `WHATSAPP__WEBHOOKVERIFYTOKEN` |
| `AUTH_STATE_DIR` | `./auth_state` | Directory for Baileys session persistence |
| `MEDIA_CACHE_DIR` | `./media_cache` | Directory for temporary media file cache |
| `MAX_MEDIA_BYTES` | `67108864` (64 MiB) | Largest inbound attachment cached; larger ones are dropped |

## Networking and trust

`docker-compose.yml` deliberately does **not** publish the bridge. None of its endpoints are
authenticated, so anyone who could reach port 3001 could read the pairing QR and hijack the WhatsApp
session, force a logout, or send messages as you. ot-wap reaches it over the compose network, and
the QR is available through the `GetWhatsAppQrCode` MCP tool.

ot-wap itself is published on `127.0.0.1:8080` only — the MCP endpoint has no authentication of its
own, so binding it to `0.0.0.0` would hand the LAN control of the WhatsApp account.

Anything accepted at `/webhooks/whatsapp` is replayed to the agent as a genuine inbound WhatsApp
message, which is why the verify token matters even on a single host.

## Architecture

Two-service architecture running in Docker:

- **`ot-wap`** (C# / ASP.NET Core 8.0) — MCP server + webhook receiver
- **`wa-bridge`** (Node.js / Baileys) — WhatsApp Web protocol bridge with REST API

### Endpoints

- **`/mcp`** — MCP server via `ModelContextProtocol.AspNetCore`. `MapMcp("/mcp")` serves
  **Streamable HTTP on `POST /mcp`**; the legacy SSE stream lives at **`/mcp/sse`**, and a plain
  `GET /mcp` returns 404. A client configured for legacy SSE against `/mcp` never connects — apex's
  gateway sets `UseStreamableHttp = true` for exactly this reason.
- **`/webhooks/whatsapp`** — Receives inbound messages forwarded by the sidecar. Requires the
  `X-Webhook-Token` header when `WHATSAPP__WEBHOOKVERIFYTOKEN` is set.
- **`/health`** — Health check.

### Key Abstractions

- **`IWhatsAppClient`** (`src/OtWap.Server/WhatsApp/`) — Interface abstracting all outbound WhatsApp calls. `WhatsAppClient` implements it by proxying to the Baileys bridge REST API.
- **`IMessageStore`** (`src/OtWap.Server/MessageStore/`) — In-memory buffer for received messages. Registered as singleton. Written by `WebhookController`, read by MCP tools. `MessageRetentionWorker` applies `PurgeOlderThan` on a timer; without it the store grows for the life of the process.
- **MCP Tools** (`src/OtWap.Server/Tools/`) — Five tool classes exposing 15 MCP tools total. Non-static classes with constructor-injected dependencies. Tools use `[McpServerToolType]` and `[McpServerTool]` attributes.

### MCP Tools

| Class | Tools |
|-------|-------|
| `AuthTools` | `GetWhatsAppQrCode`, `GetWhatsAppStatus`, `WhatsAppLogout` |
| `LinkUserTools` | `LinkWhatsAppUser` |
| `MessagingTools` | `SendTextMessage`, `ReceiveMessages`, `ReceiveAllMessages` |
| `ChannelTools` | `ListGroups`, `SendGroupMessage`, `ReceiveGroupMessages`, `JoinDirectMessageChannel` |
| `FileTools` | `SendFile`, `UploadAndSendFile`, `DownloadReceivedFile`, `ListReceivedFiles` |

### Data Flow

1. Outbound: MCP tool → `IWhatsAppClient` → Baileys bridge REST API → WhatsApp
2. Inbound: WhatsApp → Baileys bridge → POST to `/webhooks/whatsapp` → `WebhookController` → `IMessageStore` → MCP tool reads

### Authentication

The sidecar uses the WhatsApp Web multi-device protocol. On first run, call the `GetWhatsAppQrCode` MCP tool to retrieve a QR code, then scan it with the WhatsApp mobile app to link the session. Auth state is persisted in a Docker volume so the session survives container restarts.

The bridge's own `GET /api/auth/qr` is **not reachable from the host** — compose deliberately does not publish port 3001, because anyone who can read that QR can pair themselves to the account. Go through the MCP tool, or `docker compose exec wa-bridge` if you need the raw endpoint.

## Sidecar (`sidecar/`)

Node.js Express service using `@whiskeysockets/baileys`. Exposes REST endpoints:

- `GET /api/auth/qr` — Get QR code for authentication
- `GET /api/auth/status` — Connection status
- `POST /api/auth/logout` — Disconnect and clear session
- `POST /api/messages/send-text` — Send text message
- `POST /api/messages/send-media` — Send media by URL
- `POST /api/messages/send-media-by-id` — Send previously uploaded media
- `POST /api/media/upload` — Upload media file
- `GET /api/media/:id/download` — Download cached media
- `POST /api/messages/send-group-text` — Send group text message
- `GET /api/groups` — List groups

## Testing

xUnit + Moq. Tests mirror source structure under `tests/OtWap.Server.Tests/`.

- `WhatsAppClientTests` — Mocks `HttpMessageHandler` to verify request construction to bridge API
- `InMemoryMessageStoreTests` — Direct instantiation, tests filtering/purge
- Tool tests — Mock `IWhatsAppClient` and `IMessageStore`, verify delegation and output format
- `WebhookControllerTests` — Mock store, verify parsing of bridge webhook payloads, verify-token
  enforcement, and rejection of malformed messages
- `AuthToolsTests` — Mock `IHttpClientFactory`, verify proxy to bridge auth endpoints

The sidecar's security-critical pure helpers live in `sidecar/lib/helpers.js` (separated from
`index.js` so they are testable without booting Express or a WhatsApp socket) and are covered by
`sidecar/lib/helpers.test.js` via `node --test`.

### Wire-format note

MCP tools serialize with `JsonSerializer.Serialize(new { count, messages })` — a camelCase wrapper
around PascalCase `StoredMessage` bodies. Consumers must parse case-insensitively; a strict reader
silently binds `messages` to null and sees no traffic at all.
