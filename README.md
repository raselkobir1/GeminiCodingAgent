# Gemini Coding Agent

A personal, local-first AI coding assistant: a chat app plus a coding agent that can read, edit, build and test your local projects — with your approval for every sensitive step.

- **Brain:** Google Gemini API (cloud)
- **Runtime and security boundary:** ASP.NET Core on .NET 10
- **UI:** Angular
- **Memory:** PostgreSQL + pgvector
- **Runs on:** macOS and Windows

> **Status:** specification ready, Phase 1 not started. See [`docs/technical-specification.md`](docs/technical-specification.md).

## Prerequisites

| Tool | Version |
|---|---|
| .NET SDK | 10.x |
| Node.js | current LTS or newer |
| Angular CLI | latest |
| Docker Desktop | latest (runs PostgreSQL only) |
| Git | any recent |
| Gemini API key | free from [Google AI Studio](https://aistudio.google.com/apikey) |

## Getting a Gemini API key

1. Open https://aistudio.google.com/apikey and sign in with a Google account.
2. Create an API key.
3. After Phase 1 exists, store it with User Secrets (never in a file in the repo):

   ```bash
   dotnet user-secrets set "Gemini:ApiKey" "<your-key>" --project src/GeminiCodingAgent.WebAPI
   ```

On the free tier, Google may use your prompts to improve its products. Don't send proprietary code until you're on the paid tier.

## Repository workflow

- `main` is always buildable; work happens on branches (`phase-1/...`, `fix/...`) and merges through pull requests.
- CI (`.github/workflows/ci.yml`) builds and tests on Windows, macOS and Ubuntu.
- Commit messages follow Conventional Commits.

## Roadmap

1. Foundation, auth and chat
2. Workspaces and project understanding
3. Tools, function calling and approvals
4. Command execution and verification
5. MCP
6. RAG and project memory
7. Advanced agent experience
