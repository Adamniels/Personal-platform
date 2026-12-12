ARG DEVFLOW_BASE
FROM ${DEVFLOW_BASE}

# Dev flow's worker for the platform: the toolchains CI's workflows set up, installed as root, so
# .devflow/check.sh can run every area of ci.yml but hosted, and .devflow/start.sh can bring the
# platform up. The project's own packages are not installed here; the check installs them.
#
# Nothing fetched from the network is run or unpacked unverified: each download below is pinned
# to a version and checked against its published sha256 or sha512, for amd64 and arm64 workers.

# System packages: curl for the downloads below, and gnupg to check the PostgreSQL key's
# fingerprint before apt trusts it; a C toolchain, pkg-config and OpenSSL's headers for the core's
# crates; lsof, as scripts/dev/gate.sh uses, to free the platform's ports; ICU for .NET; the
# en_US.UTF-8 locale the postgres:18 image initialises its cluster with; and Caddy, which
# infra/compose.yaml runs as caddy:2, here from Debian, run by the check itself.
RUN apt-get update && \
    apt-get install -y --no-install-recommends \
      ca-certificates curl gnupg build-essential pkg-config libssl-dev \
      lsof locales libicu76 caddy && \
    sed -i 's/^# *\(en_US.UTF-8 UTF-8\)/\1/' /etc/locale.gen && locale-gen && \
    rm -rf /var/lib/apt/lists/*

# Postgres 18, the major version infra/compose.yaml and the workflows test against, from the
# PostgreSQL project's own Debian repository, since trixie ships 17. Its signing key is trusted
# only when its fingerprint is the one apt.postgresql.org publishes. No cluster is made here: the
# check starts a throwaway one of its own.
RUN install -d /usr/share/postgresql-common/pgdg /etc/postgresql-common/createcluster.d && \
    curl -fsSL -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
      https://www.postgresql.org/media/keys/ACCC4CF8.asc && \
    fpr="$(gpg --show-keys --with-colons /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc | \
      awk -F: '$1 == "fpr" { print $10; exit }')" && \
    test "$fpr" = B97B0AFCAA1A47F044F244A07FCC7D46ACCC4CF8 && \
    echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt trixie-pgdg main" \
      > /etc/apt/sources.list.d/pgdg.list && \
    echo 'create_main_cluster = false' > /etc/postgresql-common/createcluster.d/devflow.conf && \
    apt-get update && \
    apt-get install -y --no-install-recommends postgresql-18 && \
    rm -rf /var/lib/apt/lists/* /root/.gnupg

# Rust 1.98.1 with rustfmt and clippy, as Core/rust-toolchain.toml pins, and sqlx-cli 0.9.0, as
# core.yml installs it. rustup-init 1.29.3 is downloaded as a binary and run only when it matches
# its published sha256; rustup then checks every toolchain component against the hash in the
# release's manifest. Owned by agent, so rustup can fetch a toolchain the pin moves to before the
# recipe is rebuilt; the check keeps cargo's downloads in DEVFLOW_CACHE_DIR, not here.
RUN case "$(dpkg --print-architecture)" in \
      amd64) target=x86_64-unknown-linux-gnu; \
             sum=b1c8cb14e30889e7e2999e6b69e62d9e9b9ffc0f4df8180564d306d9680e6c55 ;; \
      arm64) target=aarch64-unknown-linux-gnu; \
             sum=9f608c142e0e38a78957d0661ba1dfaf0b6fb37184cfaa4b9a0aa57af6184282 ;; \
      *) echo "no pinned rustup-init for this architecture" >&2; exit 1 ;; \
    esac && \
    curl --proto '=https' --tlsv1.2 -fsSL -o /tmp/rustup-init \
      "https://static.rust-lang.org/rustup/archive/1.29.3/$target/rustup-init" && \
    echo "$sum  /tmp/rustup-init" | sha256sum -c - && \
    chmod +x /tmp/rustup-init && \
    env RUSTUP_HOME=/opt/rustup CARGO_HOME=/opt/cargo /tmp/rustup-init -y --no-modify-path \
      --profile minimal --default-toolchain 1.98.1 -c rustfmt -c clippy && \
    rm /tmp/rustup-init && \
    env RUSTUP_HOME=/opt/rustup CARGO_HOME=/opt/cargo /opt/cargo/bin/cargo install sqlx-cli \
      --version 0.9.0 --locked --no-default-features --features postgres,sqlx-toml && \
    rm -rf /opt/cargo/registry /opt/cargo/git && \
    chown -R agent:agent /opt/rustup /opt/cargo

# The .NET SDK every C# folder's global.json pins: 10.0.404 with rollForward latestPatch, here
# 10.0.405, the newest patch of that band when this was written, as setup-dotnet installs the
# newest in dotnet.yml and libs.yml. Microsoft's tarball, unpacked only when it matches the sha512
# in Microsoft's release metadata. Moving to a newer patch means changing these lines on purpose.
RUN case "$(dpkg --print-architecture)" in \
      amd64) arch=x64; \
             sum=04194d97c08e371b9a91fa0617ad23dc6b228d3f7c776201c01af1433d569f95f3f30c88c6617c3bbc70f54eb8b4c4333a8b02bdb3ec80fb684dce54e2a37da5 ;; \
      arm64) arch=arm64; \
             sum=edd11c67120c01ca567547f5eaf018fbff6dad7f3bf09b2528b81f4e52c99aec931be3a486552578b988937ef3fabf7a097e9d9fdc91473c79503ae3cee8d7bb ;; \
      *) echo "no pinned .NET SDK for this architecture" >&2; exit 1 ;; \
    esac && \
    curl -fsSL -o /tmp/dotnet-sdk.tar.gz \
      "https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-linux-$arch.tar.gz" && \
    echo "$sum  /tmp/dotnet-sdk.tar.gz" | sha512sum -c - && \
    mkdir -p /usr/share/dotnet && \
    tar -xzf /tmp/dotnet-sdk.tar.gz -C /usr/share/dotnet && \
    rm /tmp/dotnet-sdk.tar.gz && \
    ln -s /usr/share/dotnet/dotnet /usr/local/bin/dotnet

# uv 0.12.19, the version every workflow's setup-uv pins, from its release archive, unpacked only
# when it matches its published sha256; and Python 3.14, what each .python-version names, where
# the check points uv at it. Owned by agent, so uv can add a newer 3.14 patch when a lockfile
# needs one.
RUN case "$(dpkg --print-architecture)" in \
      amd64) target=x86_64-unknown-linux-gnu; \
             sum=23bf5552d220e0842b65c862097b2ebaeba0064b74eda5e565e77fd25969d8c8 ;; \
      arm64) target=aarch64-unknown-linux-gnu; \
             sum=0804e9b164c64b6914182d5920c08551958a095986f10a3731056df701126436 ;; \
      *) echo "no pinned uv for this architecture" >&2; exit 1 ;; \
    esac && \
    curl -fsSL -o /tmp/uv.tar.gz \
      "https://github.com/astral-sh/uv/releases/download/0.12.19/uv-$target.tar.gz" && \
    echo "$sum  /tmp/uv.tar.gz" | sha256sum -c - && \
    tar -xzf /tmp/uv.tar.gz -C /usr/local/bin --strip-components=1 \
      "uv-$target/uv" "uv-$target/uvx" && \
    rm /tmp/uv.tar.gz && \
    env UV_PYTHON_INSTALL_DIR=/opt/uv-python uv python install 3.14 && \
    rm -rf /root/.cache/uv && \
    chown -R agent:agent /opt/uv-python
