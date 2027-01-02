"""What the seed's tests share, which run against a started platform, the
stack the end to end job has. e2e/pyproject.toml collects them with its own
suite, so `base_url` is pytest-playwright's, the address the suite was given.
Each test makes an account of its own, on example.com, with an invite from the
core's own command, as e2e/conftest.py does. Not a conftest.py, since the
suite imports its own as `conftest`, and two would clash."""

import os
import shlex
import subprocess
import sys
import uuid
from pathlib import Path

DEMO = Path(__file__).resolve().parents[1]
REPOSITORY = DEMO.parent
sys.path.insert(0, str(DEMO))

from seeding.client import Session, send

PASSWORD = "try-it-before-merging"


def invite() -> str:
    """A fresh invite code from the core's own command, or the one
    E2E_CORE_COMMAND names, as e2e/conftest.py runs it."""
    configured = os.environ.get("E2E_CORE_COMMAND", "")
    if configured.strip():
        argv, cwd = [*shlex.split(configured), "invite"], REPOSITORY
    else:
        argv, cwd = ["cargo", "run", "-q", "--", "invite"], REPOSITORY / "Core"
    done = subprocess.run(
        argv, cwd=cwd, capture_output=True, text=True, check=True, timeout=600
    )
    return done.stdout.strip()


def register(base_url: str) -> str:
    """A new account on example.com, as the registration form makes one."""
    email = f"demo-{uuid.uuid4()}@example.com"
    answer = send(
        base_url,
        "POST",
        "/register",
        form={"code": invite(), "email": email, "password": PASSWORD},
        headers={"Origin": base_url},
    )
    assert answer.status == 303, answer.body
    return email


def notifications_key() -> str:
    """Dev flow's key to the notification service, which .devflow/start.sh
    gives the seed as DEMO_NOTIFICATIONS_KEY: E2E_NOTIFICATIONS_KEY when set,
    and otherwise NOTIFICATIONS_KEY_DEVFLOW in infra/.env, which the dev
    stack, CI and Dev flow's check all start the service with."""
    configured = os.environ.get("E2E_NOTIFICATIONS_KEY", "")
    if configured.strip():
        return configured.strip()
    env = REPOSITORY / "infra/.env"
    for line in env.read_text().splitlines() if env.exists() else []:
        if line.startswith("NOTIFICATIONS_KEY_DEVFLOW="):
            return line.split("=", 1)[1].strip()
    raise AssertionError(
        "no key for Dev flow's notifications: set E2E_NOTIFICATIONS_KEY, or "
        "NOTIFICATIONS_KEY_DEVFLOW in infra/.env"
    )


def run_seed(
    base_url: str, email: str, devflow: str | None = "1", url: str | None = None
) -> subprocess.CompletedProcess:
    """demo/seed as .devflow/start.sh runs it, for the account, with
    DEVFLOW set to `devflow` or left out with None, and the platform reached
    at `url`, the base url unless given."""
    environ = {
        key: value
        for key, value in os.environ.items()
        if key != "DEVFLOW" and not key.startswith("DEMO_")
    }
    environ.update(
        DEMO_URL=url or base_url,
        DEMO_ORIGIN=base_url,
        DEMO_USER=email,
        DEMO_PASSWORD=PASSWORD,
        DEMO_NOTIFICATIONS_KEY=notifications_key(),
        DEMO_KEEP_ALIVE_LOG=os.path.join(
            os.environ.get("TMPDIR", "/tmp"), f"demo-keep-alive-{uuid.uuid4()}.log"
        ),
    )
    if devflow is not None:
        environ["DEVFLOW"] = devflow
    return subprocess.run(
        [str(DEMO / "seed")],
        check=False,
        cwd=REPOSITORY,
        env=environ,
        capture_output=True,
        text=True,
        timeout=300,
    )


def session(base_url: str, email: str) -> Session:
    logged_in = Session(base_url, base_url, email, PASSWORD)
    logged_in.log_in()
    return logged_in
