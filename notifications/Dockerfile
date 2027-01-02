# syntax=docker/dockerfile:1
# The notification service's image, built from the repository root, which is the context every
# image shares:
#   docker build -f notifications/Dockerfile .
# infra/hosted/compose.yaml builds it, runs its migrations and sets everything it reads, see
# infra/hosted/README.md.

# --- Build: the service's page, as .github/workflows/web.yml builds it. ---
# design/ui is installed first, since the page installs @platform/ui from it by path.
FROM node:26-trixie-slim AS web
WORKDIR /src
COPY design/ui/package.json design/ui/package-lock.json design/ui/
RUN --mount=type=cache,target=/root/.npm cd design/ui && npm ci
COPY design/ui design/ui
COPY notifications/web/package.json notifications/web/package-lock.json notifications/web/
RUN --mount=type=cache,target=/root/.npm cd notifications/web && npm ci
COPY notifications/web notifications/web
RUN cd notifications/web && npm run build

# --- Build: the published app, from the committed packages.lock.json files. ---
# The SDK notifications/global.json pins, 10.0.4xx; the migrations are embedded in the assembly.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/PlatformAuth libs/dotnet/PlatformAuth
COPY libs/dotnet/PlatformData libs/dotnet/PlatformData
COPY notifications/global.json notifications/Directory.Build.props notifications/Directory.Packages.props notifications/.editorconfig notifications/
COPY notifications/migrations notifications/migrations
COPY notifications/src/Notifications notifications/src/Notifications
WORKDIR /src/notifications
# sharing=locked: every C# image restores into this one cache, and NuGet's package folder is not
# safe for two restores at once, which compose's parallel builds would otherwise run.
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/Notifications/Notifications.csproj --locked-mode && \
    dotnet publish src/Notifications/Notifications.csproj -c Release --no-restore -o /out

# --- Run: the app and its page, as the image's own user that is not root, app. ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --chmod=a+rX --from=build /out /app
# The service serves web/dist from its working directory.
COPY --chmod=a+rX --from=web /src/notifications/web/dist /app/web/dist
USER app
# Serves with no arguments; `migrate` as the command.
ENTRYPOINT ["dotnet", "Notifications.dll"]
