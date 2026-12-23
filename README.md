# Gemini Coding Agent

A personal, local-first AI coding assistant: a chat app plus a coding agent that can read, edit, build and test your local projects — with your approval for every sensitive step.

- **Brain:** Google Gemini API (cloud)
- **Runtime and security boundary:** ASP.NET Core on .NET 10
- **UI:** Angular
- **Memory:** PostgreSQL + pgvector
- **Runs on:** macOS and Windows

> **Status:** all 7 phases are implemented: streaming chat, workspaces, the coding agent with approvals, undo, build/test and a local MCP server, search by meaning and conversation memory, plans, agent profiles, and the tasks and usage pages. Read the illustrated [app guide](docs/app-guide.html) (purpose, how to use it, architecture) and [`docs/technical-specification.md`](docs/technical-specification.md) for the full design.

## Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | 10.0.x (pinned in `global.json`) |
| Node.js | current LTS or newer |
| Docker Desktop | latest (runs PostgreSQL, or the whole app) |
| Git | any recent |
| Gemini API key | free from [Google AI Studio](https://aistudio.google.com/apikey) |

## Run it with Docker (easiest)

Only Docker Desktop is needed. The commands are the same on macOS and Windows.

```bash
cp .env.example .env        # Windows PowerShell: Copy-Item .env.example .env
# edit .env: set GEMINI_API_KEY (or AI_PROVIDER=Fake to try it offline)
#            and PROJECTS_DIR, the folder that holds your projects
docker compose up -d
```

Open **http://localhost:8080** and create your account. The first start builds the images (a few minutes); later starts take seconds.

- **Your projects** are mounted at `/workspaces`. If `PROJECTS_DIR=D:/Projects` and your project is `D:\Projects\MyApi`, add the workspace as **`/workspaces/MyApi`**. Only folders under `PROJECTS_DIR` are visible to the app.
- **Three containers:** `postgres` (PostgreSQL + pgvector), `api` (the Web API and the MCP server, with the .NET 10 SDK, Node.js and git so the agent can build and test), and `web` (the Angular app served by nginx, which forwards `/api` to the API, including the streamed answers). Everything is bound to `127.0.0.1`.
- **Data** is kept in Docker volumes: the database, app data (JWT signing key, attachments, undo snapshots), NuGet packages and data-protection keys. `docker compose down` keeps them; `docker compose down -v` deletes them.
- **After pulling new code:** `docker compose up -d --build`. Logs: `docker compose logs -f api`.
- The API runs as a normal (non-root) user. Build and test commands run inside the `api` container, with the SDK versions of the image (.NET 10, Node.js 22). `Agent:CommandIsolation=Docker` is not available in this mode.

## Run it locally for development

The commands are the same on macOS and Windows.

```bash
# 1. Start only PostgreSQL (bound to 127.0.0.1:5432)
docker compose up -d postgres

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

### Coding agent

Open a workspace, switch to the **Agent** tab and describe a task. The agent reads the project with its tools (folder tree, file list, code search, file reading, read-only git), then proposes changes. **Every change waits for your approval**: you see the exact diff and can approve, or reject with a reason the agent reads and adapts to. Pending approvals also show in the sidebar and survive a restart of the API.

When a run has finished, its page lists every changed file with its diff and an **Undo all changes** button. Undo restores the original files, except files you edited yourself afterwards; those are left alone and listed.

Safety rules that always apply, whatever the tool permissions say: the agent cannot touch secret files, build folders or anything outside the workspace; edits need the file's current SHA-256 (so it cannot overwrite changes it has not seen); writes are atomic and keep the file's encoding and line endings; git tools are read-only. Under *Show tool permissions* you can let specific tools run without asking, or turn tools off. Overwriting a whole file always needs approval. Limits per run (model calls, tokens, cost, working time) are in `appsettings.json` under `Agent`.

**Build and test.** The agent can run `dotnet build`, `dotnet test`, `dotnet restore`, `dotnet format` and `npm ci`, `npm install`, `npm run build`, `npm test`. It does this after changing code, reads the compiler errors or failed tests, fixes them and runs the command again. These are the only commands it can run; it can fill in only a project path inside the workspace, Debug/Release and a test filter. npm never runs install scripts. Each command asks for approval by default, with a warning and the run's changes so far, because **building or testing runs the project's own code**: only use workspaces you trust. Commands stop after `Agent:CommandTimeoutMinutes` (default 5), and stopping a run stops the whole process tree. `dotnet` (and `npm` for front-end projects) must be installed on the machine running the API.

**Plans, agent kinds and deep mode.** For longer tasks the agent keeps a short checklist (its `update_plan` tool), shown at the top of the run page and updated as it works. When starting a task you can pick the **Agent**: *General*; *Reviewer*, which reads the code and reports findings with `path:line` and severity but cannot change files or run commands; or *Tester*, which focuses on writing and running tests. **Model: Deep** uses the stronger model (`AI:Models:Deep`, paid tier); chat has the same switch (**Deep** next to Send). The **Tasks** page (sidebar) lists runs of all workspaces with their status, plan progress and cost. Up to `Agent:MaxConcurrentRuns` (2) run at the same time, one per workspace.

**Optional container isolation.** Set `Agent:CommandIsolation` to `Docker` to run build, test and npm commands in a throw-away container (`mcr.microsoft.com/dotnet/sdk:10.0` or `node:22`) that can see only the workspace folder, with all Linux capabilities dropped, no privilege escalation, and memory and CPU limits (`Agent:Container`). Network access stays on by default, because restore and npm install need it. Set `Agent:Container:Network` to `none` to block it. NuGet packages are cached in a Docker volume. Docker must be installed and running. This limits what a malicious build script can reach; it does not make untrusted code safe to run on a machine you care about.

With the offline fake AI you can try the flow without a key: each line `call: tool_name {json}` in the task becomes one tool call, for example `call: read_file {"path":"README.md"}`.

### MCP tool server

The read, git and build/test tools run in `GeminiCodingAgent.McpServer`, a [Model Context Protocol](https://modelcontextprotocol.io) server that the API starts for each workspace (stdio, no network port) and stops after 10 idle minutes. Approvals, permissions, previews and undo stay in the API; the server checks paths, secret files and command arguments again on its own. Writes (create/edit/write file) stay in the API, because their undo history lives in the database. Tools that ran through the server show an **MCP** tag on the run page. If the server cannot start, the same tools run inside the API (set `Mcp:Enabled` to `false` to always do that).

The server also works with other MCP clients. It is built to `src/GeminiCodingAgent.McpServer/bin/<Debug|Release>/net10.0/` (and copied to `mcp-server/` next to the API). For example, in an MCP client's configuration:

```json
{
  "command": "dotnet",
  "args": ["<path>/GeminiCodingAgent.McpServer.dll", "--root", "<full path of your project>"]
}
```

On its own the server offers only the read-only tools. Add `--allow-commands` for build/test/npm and `--allow-writes` for file changes. Outside this app nothing asks you before those run (unless your MCP client does), and changes cannot be undone. Workspace settings come from environment variables prefixed `GCA_MCP_` (e.g. `GCA_MCP_Workspace__MaxFileSizeBytes`).

### Search by meaning and project memory

Open a workspace and click **Index** (above the search box). The app splits the project's source files into chunks (C# by class and member, other files by 60-line windows), embeds them with `gemini-embedding-2` at 768 dimensions and stores them in PostgreSQL with pgvector. **Update index** only re-embeds files whose content changed and drops deleted files. Secret files, excluded and build folders, lock files and files over 256 KB are never indexed. Then switch the search box to **Meaning** and describe what you are looking for ("where are invoices totalled"). The agent uses the same index through its `search_knowledge` tool.

Conversations are summarized in the background (with the cheap model) after every few messages. Tick **By meaning** under the conversation search to find them by topic, and use the 🧠 button in the chat box to add up to 3 earlier conversations as background for the current one.

Indexing and summaries call the Gemini API and count toward your usage. Settings are under `Knowledge` in `appsettings.json`.

### Attachments

Use the 📎 button in the chat box to attach up to 5 files (10 MB each): code and text files, PNG/JPEG/WebP images, and PDFs. Secret files are refused. Attachments are stored under the app's data folder, not in your project.

### Usage and cost

The **Usage** page (sidebar) shows AI calls, tokens and estimated cost for the last 7, 30 or 90 days: per day (chart or table), per model and per kind of call (chat, agent, summary, embedding). Costs come from the price table under `AI:Pricing` and are estimates. Calls to models without a price show no cost.

### Gemini models

Configured in `src/GeminiCodingAgent.WebAPI/appsettings.json` under `AI:Models`. The default chat model is `gemini-helium` (free tier, supports function calling). On the free tier, Google may use your prompts to improve its products — don't send proprietary code until you are on the paid tier.

## Tests

```bash
dotnet test tests/GeminiCodingAgent.UnitTests          # fast, no dependencies
dotnet test tests/GeminiCodingAgent.IntegrationTests   # needs Docker (starts its own PostgreSQL container)

cd frontend/gemini-coding-agent-ui && npm test -- --watch=false
```

**Live evaluation against Gemini** (makes paid API calls). Scenarios: fix a compile error and verify it with a build; a reviewer finds a planted bug; find code by meaning with the index. They check results (files, build output, cited files), not wording, and are skipped unless `GEMINI_API_KEY` is set:

```bash
GEMINI_API_KEY=<key> dotnet test tests/GeminiCodingAgent.IntegrationTests --filter Category=LiveAI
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

- `main` is always buildable; work happens on branches (`phase-3/...`, `fix/...`) and merges through pull requests.
- CI (`.github/workflows/ci.yml`) builds and tests on Windows, macOS and Ubuntu.
- Commit messages follow Conventional Commits.

## Roadmap

1. ~~Foundation, auth and chat~~
2. ~~Workspaces and project understanding~~
3. ~~Tools, function calling and approvals~~
4. ~~Command execution and verification~~
5. ~~MCP~~
6. ~~RAG and project memory~~
7. ~~Advanced agent experience~~
