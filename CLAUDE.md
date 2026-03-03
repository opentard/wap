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

# Run server locally (requires sidecar running on port 3001)
dotnet run --project src/OtWap.Server

# Docker (starts both sidecar and server)
docker compose up --build
docker compose down

# Health check
curl http://localhost:8080/health
curl http://localhost:3001/health
```

## Environment Variables

| Variable | Required | Description |
|----------|----------|-------------|
| `WHATSAPP__BRIDGEURL` | No | URL of the Baileys bridge sidecar (defaults to `http://localhost:3001`) |

### Sidecar Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `PORT` | `3001` | Port the sidecar listens on |
| `WEBHOOK_URL` | `http://localhost:8080` | URL of the C# server for forwarding inbound messages |
| `AUTH_STATE_DIR` | `./auth_state` | Directory for Baileys session persistence |
| `MEDIA_CACHE_DIR` | `./media_cache` | Directory for temporary media file cache |

## Architecture

Two-service architecture running in Docker:

- **`ot-wap`** (C# / ASP.NET Core 8.0) — MCP server + webhook receiver
- **`wa-bridge`** (Node.js / Baileys) — WhatsApp Web protocol bridge with REST API

### Endpoints

- **`/mcp`** — MCP server (HTTP/SSE transport via `ModelContextProtocol.AspNetCore`). AI clients connect here.
- **`/webhooks/whatsapp`** — Receives inbound messages forwarded by the sidecar.
- **`/health`** — Health check.

### Key Abstractions

- **`IWhatsAppClient`** (`src/OtWap.Server/WhatsApp/`) — Interface abstracting all outbound WhatsApp calls. `WhatsAppClient` implements it by proxying to the Baileys bridge REST API.
- **`IMessageStore`** (`src/OtWap.Server/MessageStore/`) — In-memory buffer for received messages. Registered as singleton. Written by `WebhookController`, read by MCP tools.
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

The sidecar uses the WhatsApp Web multi-device protocol. On first run, use the `GetWhatsAppQrCode` MCP tool (or `GET http://localhost:3001/api/auth/qr`) to retrieve a QR code. Scan it with the WhatsApp mobile app to link the session. Auth state is persisted in a Docker volume so the session survives container restarts.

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
- `WebhookControllerTests` — Mock store, verify parsing of bridge webhook payloads
- `AuthToolsTests` — Mock `IHttpClientFactory`, verify proxy to bridge auth endpoints
