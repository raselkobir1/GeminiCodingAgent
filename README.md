# Gemini Coding Agent

A personal, local-first AI coding assistant: a chat app plus a coding agent that can read, edit, build and test your local projects — with your approval for every sensitive step.

- **Brain:** Google Gemini API (cloud)
- **Runtime and security boundary:** ASP.NET Core on .NET 10
- **UI:** Angular
- **Memory:** PostgreSQL + pgvector
- **Runs on:** macOS and Windows

> **Status:** Phase 1 (foundation, login, streaming chat) and Phase 2 (workspaces, safe file browsing and search, chat attachments) are implemented. See [`docs/technical-specification.md`](docs/technical-specification.md) for the full design and roadmap.

## Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | 10.0.x (pinned in `global.json`) |
| Node.js | current LTS or newer |
| Docker Desktop | latest (runs PostgreSQL only) |
| Git | any recent |
| Gemini API key | free from [Google AI Studio](https://aistudio.google.com/apikey) |

## Run it locally

The commands are the same on macOS and Windows.

```bash
# 1. Start PostgreSQL (bound to 127.0.0.1:5432)
docker compose -f docker/docker-compose.yml up -d

# 2. Store your Gemini key outside the repository (run this in your own terminal)
dotnet user-secrets set "Gemini:ApiKey" "<your-key>" --id gemini-coding-agent

# 3. Start the API on http://localhost:5080 (applies database migrations on start)
dotnet run --project src/GeminiCodingAgent.WebAPI

# 4. In a second terminal, start the UI on http://localhost:4200
cd frontend/gemini-coding-agent-ui
npm ci
npm start
```

Open http://localhost:4200. On the first visit you create your local account (username and a password of at least 12 characters); after that you sign in.

On the very first start the API log shows one `ERR` line saying it could not connect to database `gemini_agent`. That is EF Core noticing the database is new, just before the migration creates its tables; it does not happen again.

**No key yet?** Run the API with the offline fake AI, which echoes your messages:

```bash
dotnet run --project src/GeminiCodingAgent.WebAPI -- --AI:Provider=Fake
```

### Workspaces

In the sidebar, click **+** next to *Workspaces* and enter the full path of a project folder (for example `D:\Projects\MyApi` or `/Users/me/code/my-api`). You can then browse the folder tree, open files and search the code. Everything is read-only in this phase.

What the app will never show or send to the model: secret files (`.env*`, `*.pem`, `*.key`, `id_rsa*`, `appsettings.Production.json`, `.ssh/`, `.aws/` and more — see `WorkspaceDefaults.cs`), build and tool folders (`bin`, `obj`, `node_modules`, `.git`, ...), anything outside the folder (including through symbolic links or junctions), and binary files. Drive roots and your home folder cannot be registered as a workspace. Extra folders to hide can be set per workspace in *Settings*, and limits in `appsettings.json` under `Workspace`.

### Attachments

Use the 📎 button in the chat box to attach up to 5 files (10 MB each): code and text files, PNG/JPEG/WebP images, and PDFs. Secret files are refused. Attachments are stored under the app's data folder, not in your project.

### Gemini models

Configured in `src/GeminiCodingAgent.WebAPI/appsettings.json` under `AI:Models`. The default chat model is `gemini-helium` (free tier, supports function calling). On the free tier, Google may use your prompts to improve its products — don't send proprietary code until you are on the paid tier.

## Tests

```bash
dotnet test tests/GeminiCodingAgent.UnitTests          # fast, no dependencies
dotnet test tests/GeminiCodingAgent.IntegrationTests   # needs Docker (starts its own PostgreSQL container)

cd frontend/gemini-coding-agent-ui && npm test -- --watch=false
```

## Project layout

```text
src/GeminiCodingAgent.Domain          Entities (no dependencies)
src/GeminiCodingAgent.Application     Managers, interfaces, provider-neutral AI models
src/GeminiCodingAgent.Infrastructure  EF Core + Npgsql, Gemini adapter, JWT, password hashing, file system
src/GeminiCodingAgent.WebAPI          Controllers, SSE streaming, error handling, startup
frontend/gemini-coding-agent-ui       Angular app (login, streaming chat, attachments, workspace browser)
tests/                                xUnit unit and integration tests
docker/                               PostgreSQL + pgvector for local development
docs/                                 Technical specification
```

## Repository workflow

- `main` is always buildable; work happens on branches (`phase-2/...`, `fix/...`) and merges through pull requests.
- CI (`.github/workflows/ci.yml`) builds and tests on Windows, macOS and Ubuntu.
- Commit messages follow Conventional Commits.

## Roadmap

1. ~~Foundation, auth and chat~~
2. ~~Workspaces and project understanding~~
3. Tools, function calling and approvals
4. Command execution and verification
5. MCP
6. RAG and project memory
7. Advanced agent experience
