# syntax=docker/dockerfile:1
# The MCP service's image, built from the repository root, which is the context every image shares:
#   docker build -f agents/Dockerfile .
# infra/hosted/compose.yaml builds it and sets everything it reads, see infra/hosted/README.md. It
# has no page and no database, so no web build and no migrate.

# --- Build: the published app, from the committed packages.lock.json files. ---
# The SDK agents/global.json pins, 10.0.4xx.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/PlatformAuth libs/dotnet/PlatformAuth
COPY agents/global.json agents/Directory.Build.props agents/Directory.Packages.props agents/.editorconfig agents/
COPY agents/src/Agents agents/src/Agents
WORKDIR /src/agents
# sharing=locked: every C# image restores into this one cache, and NuGet's package folder is not
# safe for two restores at once, which compose's parallel builds would otherwise run.
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/Agents/Agents.csproj --locked-mode && \
    dotnet publish src/Agents/Agents.csproj -c Release --no-restore -o /out

# --- Run: the app, as the image's own user that is not root, app. ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --chmod=a+rX --from=build /out /app
USER app
ENTRYPOINT ["dotnet", "Agents.dll"]
