# syntax=docker/dockerfile:1
# Dev flow's image, built from the repository root, which is the context every image shares:
#   docker build -f devflow/Dockerfile .
# infra/hosted/compose.yaml builds it, runs its migrations and sets everything it reads, see
# infra/hosted/README.md. Written like review/Dockerfile.

# --- Build: Dev flow's page, as .github/workflows/web.yml builds it. ---
# design/ui is installed first, since the page installs @platform/ui from it by path.
FROM node:26-trixie-slim AS web
WORKDIR /src
COPY design/ui/package.json design/ui/package-lock.json design/ui/
RUN --mount=type=cache,target=/root/.npm cd design/ui && npm ci
COPY design/ui design/ui
COPY devflow/web/package.json devflow/web/package-lock.json devflow/web/
RUN --mount=type=cache,target=/root/.npm cd devflow/web && npm ci
COPY devflow/web devflow/web
RUN cd devflow/web && npm run build

# --- Build: the published app, from the committed packages.lock.json files. ---
# The SDK devflow/global.json pins, 10.0.4xx; the migrations are embedded in the assembly.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY libs/dotnet/PlatformAuth libs/dotnet/PlatformAuth
COPY libs/dotnet/PlatformData libs/dotnet/PlatformData
COPY devflow/global.json devflow/Directory.Build.props devflow/Directory.Packages.props devflow/.editorconfig devflow/
COPY devflow/migrations devflow/migrations
# The machine program's install script, which the app's project publishes to /out/machine/.
COPY devflow/machine devflow/machine
COPY devflow/src/DevFlow devflow/src/DevFlow
COPY devflow/src/DevFlow.Protocol devflow/src/DevFlow.Protocol
WORKDIR /src/devflow
# sharing=locked: every C# image restores into this one cache, and NuGet's package folder is not
# safe for two restores at once, which compose's parallel builds would otherwise run.
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/DevFlow/DevFlow.csproj --locked-mode && \
    dotnet publish src/DevFlow/DevFlow.csproj -c Release --no-restore -o /out

# --- Pack: the worker's base image's build context, which Dev flow serves to machines. ---
# devflow/worker.Dockerfile and every path it copies, at their paths in the repository, so a machine
# builds the base image with `docker build -f devflow/worker.Dockerfile -` and the tarball on
# standard input. Sorted, with fixed times, owners and modes and gzip without a name or a time, so
# the same commit packs the same bytes. BaseContextTests holds this list to worker.Dockerfile's
# COPY sources; see "The base image" in devflow/README.md.
FROM node:26-trixie-slim AS worker-context
WORKDIR /context
COPY devflow/worker.Dockerfile devflow/worker.Dockerfile
COPY devflow/global.json devflow/Directory.Build.props devflow/Directory.Packages.props devflow/.editorconfig devflow/
COPY devflow/src/DevFlow.Protocol devflow/src/DevFlow.Protocol
COPY devflow/src/DevFlow.Worker devflow/src/DevFlow.Worker
COPY devflow/worker/package.json devflow/worker/package-lock.json devflow/worker/
RUN tar --sort=name --mtime=@0 --owner=0 --group=0 --numeric-owner --mode=u+rwX,go+rX,go-w -cf /worker-context.tar devflow && \
    gzip -n -9 /worker-context.tar

# --- Build: the machine program, one self-contained file for each machine it runs on. ---
# A Mac and arm64 and x64 Linux, the runtimes DevFlow.Machine.csproj lists, with the release as its
# version, DEVFLOW_RELEASE, which infra/hosted/compose.yaml passes as the release Dev flow is given,
# so the program a machine downloads is always Dev flow's own. Unsigned: Linux cannot sign a Mac's
# file, so install.sh signs it on the Mac. Restored once from the committed packages.lock.json,
# which holds all three runtimes; sharing=locked, as above. See "Installing it" in
# devflow/README.md.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS machine
ARG DEVFLOW_RELEASE=dev
WORKDIR /src
COPY devflow/global.json devflow/Directory.Build.props devflow/Directory.Packages.props devflow/.editorconfig devflow/
COPY devflow/src/DevFlow.Protocol devflow/src/DevFlow.Protocol
COPY devflow/src/DevFlow.Machine devflow/src/DevFlow.Machine
WORKDIR /src/devflow
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/DevFlow.Machine/DevFlow.Machine.csproj --locked-mode
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    mkdir -p /machine && \
    for runtime in osx-arm64 linux-arm64 linux-x64; do \
      dotnet publish src/DevFlow.Machine/DevFlow.Machine.csproj -c Release --no-restore -r "$runtime" -p:DevFlowRelease=$DEVFLOW_RELEASE -o "/publish/$runtime" && \
      mv "/publish/$runtime/devflow-machine" "/machine/devflow-machine-$runtime" || exit 1; \
    done

# --- Run: the app and its page, as the image's own user that is not root, app. ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0
# git, for the fake code host only: in the fake mode it keeps a bare git repository per repository
# and runs git on it. The real code host never runs git in this image.
RUN apt-get update \
    && apt-get install -y --no-install-recommends git \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --chmod=a+rX --from=build /out /app
# Dev flow serves web/dist from its working directory.
COPY --chmod=a+rX --from=web /src/devflow/web/dist /app/web/dist
# The machine program for each runtime, beside install.sh from the app's publish, hashed once at
# start and served at /devflow/machine/; see MachineDownloads.
COPY --chmod=a+rX --from=machine /machine /app/machine
# Read once at start and served at /devflow/api/machine/base-context; see BaseContext.
COPY --chmod=a+r --from=worker-context /worker-context.tar.gz /app/worker-context.tar.gz
USER app
# Serves with no arguments; `migrate` as the command.
ENTRYPOINT ["dotnet", "DevFlow.dll"]
