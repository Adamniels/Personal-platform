ARG DEVFLOW_BASE
FROM ${DEVFLOW_BASE}

# Dev flow's worker for the platform: the toolchains CI's workflows set up, installed as root, so
# .devflow/check.sh can run every area of ci.yml but hosted, and .devflow/start.sh can bring the
# platform up. The project's own packages are not installed here; the check installs them.

# System packages: curl and gnupg for the installs below; a C toolchain, pkg-config and OpenSSL's
# headers for the core's crates; lsof, as scripts/dev/gate.sh uses, to free the platform's ports;
# ICU for .NET; the en_US.UTF-8 locale the postgres:18 image initialises its cluster with; and
# Caddy, which infra/compose.yaml runs as caddy:2, here from Debian, run by the check itself.
RUN apt-get update && \
    apt-get install -y --no-install-recommends \
      ca-certificates curl gnupg xz-utils unzip build-essential pkg-config libssl-dev \
      lsof locales libicu76 caddy && \
    sed -i 's/^# *\(en_US.UTF-8 UTF-8\)/\1/' /etc/locale.gen && locale-gen && \
    rm -rf /var/lib/apt/lists/*

# Postgres 18, the major version infra/compose.yaml and the workflows test against, from the
# PostgreSQL project's own Debian repository, since trixie ships 17. No cluster is made here: the
# check starts a throwaway one of its own.
RUN install -d /usr/share/postgresql-common/pgdg /etc/postgresql-common/createcluster.d && \
    curl -fsSL -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
      https://www.postgresql.org/media/keys/ACCC4CF8.asc && \
    echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt trixie-pgdg main" \
      > /etc/apt/sources.list.d/pgdg.list && \
    echo 'create_main_cluster = false' > /etc/postgresql-common/createcluster.d/devflow.conf && \
    apt-get update && \
    apt-get install -y --no-install-recommends postgresql-18 && \
    rm -rf /var/lib/apt/lists/*

# Rust 1.98.1 with rustfmt and clippy, as Core/rust-toolchain.toml pins, and sqlx-cli 0.9.0, as
# core.yml installs it. Owned by agent, so rustup can fetch a toolchain the pin moves to before
# the recipe is rebuilt; the check keeps cargo's downloads in DEVFLOW_CACHE_DIR, not here.
RUN curl --proto '=https' --tlsv1.2 -sSf https://sh.rustup.rs | \
      env RUSTUP_HOME=/opt/rustup CARGO_HOME=/opt/cargo sh -s -- -y --no-modify-path \
        --profile minimal --default-toolchain 1.98.1 -c rustfmt -c clippy && \
    env RUSTUP_HOME=/opt/rustup CARGO_HOME=/opt/cargo /opt/cargo/bin/cargo install sqlx-cli \
      --version 0.9.0 --locked --no-default-features --features postgres,sqlx-toml && \
    rm -rf /opt/cargo/registry /opt/cargo/git && \
    chown -R agent:agent /opt/rustup /opt/cargo

# The .NET SDK every C# folder's global.json pins, 10.0.404 rolling forward to the newest patch of
# its feature band, as setup-dotnet installs it in dotnet.yml and libs.yml.
RUN curl -fsSL -o /tmp/dotnet-install.sh https://dot.net/v1/dotnet-install.sh && \
    bash /tmp/dotnet-install.sh --channel 10.0.4xx --install-dir /usr/share/dotnet && \
    ln -s /usr/share/dotnet/dotnet /usr/local/bin/dotnet && \
    rm /tmp/dotnet-install.sh

# uv 0.12.19, the version every workflow's setup-uv pins, and Python 3.14, what each
# .python-version names, where the check points uv at it. Owned by agent, so uv can add a newer
# 3.14 patch when a lockfile needs one.
RUN curl -LsSf https://astral.sh/uv/0.12.19/install.sh | \
      env UV_INSTALL_DIR=/usr/local/bin UV_NO_MODIFY_PATH=1 sh && \
    env UV_PYTHON_INSTALL_DIR=/opt/uv-python uv python install 3.14 && \
    rm -rf /root/.cache/uv && \
    chown -R agent:agent /opt/uv-python
