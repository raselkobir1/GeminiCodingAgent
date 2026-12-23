# syntax=docker/dockerfile:1
# Backend image: the Web API plus the MCP tool server.
# The runtime stage is based on the .NET SDK (not the slim ASP.NET runtime) because the coding agent
# runs `dotnet build/test/restore/format` in your workspaces; Node.js and git are added for the
# npm and git tools.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# global.json is left out on purpose: it pins the SDK of a developer machine; the image brings its own 10.0 SDK.
COPY Directory.Build.props Directory.Packages.props GeminiCodingAgent.slnx ./
COPY src/ src/
RUN dotnet publish src/GeminiCodingAgent.WebAPI/GeminiCodingAgent.WebAPI.csproj -c Release -o /app

FROM node:22-bookworm-slim AS node

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS runtime
# Node.js and npm for the npm_* tools.
COPY --from=node /usr/local/bin/node /usr/local/bin/node
COPY --from=node /usr/local/lib/node_modules /usr/local/lib/node_modules
RUN ln -s ../lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm \
 && ln -s ../lib/node_modules/npm/bin/npx-cli.js /usr/local/bin/npx \
 && node --version && npm --version && git --version \
 # Workspaces are bind-mounted from the host and owned by another user; git would refuse to read them.
 && git config --system --add safe.directory '*' \
 # Folders for the named volumes, owned by the non-root user so the volumes inherit the ownership.
 && mkdir -p /data /workspaces /home/app/.nuget/packages /home/app/.aspnet \
 && chown -R ${APP_UID}:${APP_UID} /data /workspaces /home/app

ENV ASPNETCORE_ENVIRONMENT=Production \
    Urls=http://+:5080 \
    Storage__DataRoot=/data \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    NPM_CONFIG_UPDATE_NOTIFIER=false \
    NPM_CONFIG_FUND=false

WORKDIR /app
COPY --from=build /app ./

# The agent must not run as root (the MCP server refuses to).
USER ${APP_UID}
EXPOSE 5080
HEALTHCHECK --interval=10s --timeout=5s --start-period=40s --retries=6 \
  CMD curl -fsS http://localhost:5080/api/health || exit 1
ENTRYPOINT ["dotnet", "GeminiCodingAgent.WebAPI.dll"]
