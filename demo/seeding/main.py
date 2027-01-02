"""What `demo/seed` does: refuses anything that is not a copy, then fills each
part in turn. See README.md."""

import json
import os
import sys
from collections.abc import Mapping
from datetime import UTC, datetime
from pathlib import Path

from seeding.client import Session
from seeding.devflow import fill_devflow
from seeding.keepalive import start_in_background
from seeding.notifications import fill_notifications
from seeding.review_and_memory import fill_memory, fill_review

DATA = Path(__file__).resolve().parent.parent / "data"
SERVICES = DATA.parents[1] / "infra/services.json"
# The one domain the made up account may have: reserved for examples, so no
# person's account is on it.
MADE_UP_DOMAIN = "@example.com"


def refusal(environ: Mapping[str, str]) -> str | None:
    """Why the seed must not run with this environment, or None. The code
    host is asked only after this, once the account has logged in."""
    if environ.get("DEVFLOW") != "1":
        return "DEVFLOW=1 is not set, so this is not a copy Dev flow started"
    for name in ("DEMO_URL", "DEMO_ORIGIN", "DEMO_USER", "DEMO_PASSWORD"):
        if not environ.get(name):
            return f"{name} is not set"
    if not environ["DEMO_USER"].lower().endswith(MADE_UP_DOMAIN):
        return (
            f"the account {environ['DEMO_USER']} is not a made up one, "
            f"on {MADE_UP_DOMAIN}"
        )
    return None


def devflow_address(environ: Mapping[str, str]) -> str:
    """Where the keep-alive reaches Dev flow: on its own port, from
    infra/services.json, or DEMO_DEVFLOW_URL. Not DEMO_URL, the start's own
    Caddy, which it stops once the seed is done, nor the origin, which may be
    reached only through the copy's address."""
    if environ.get("DEMO_DEVFLOW_URL"):
        return environ["DEMO_DEVFLOW_URL"]
    services = json.loads(SERVICES.read_text())["services"]
    port = next(s["port"] for s in services if s["name"] == "devflow")
    return f"http://127.0.0.1:{port}"


def load(name: str) -> dict:
    return json.loads((DATA / f"{name}.json").read_text())


def main(environ: Mapping[str, str]) -> int:
    why = refusal(environ)
    if why is not None:
        print(f"demo/seed: refused: {why}. Nothing was changed.", file=sys.stderr)
        return 2
    session = Session(
        environ["DEMO_URL"],
        environ["DEMO_ORIGIN"],
        environ["DEMO_USER"],
        environ["DEMO_PASSWORD"],
    )
    session.log_in()
    code_host = session.get("/devflow/api/status")["code_host"]
    if code_host != "fake":
        print(
            f"demo/seed: refused: Dev flow's code host is {code_host}, not the "
            "fake. Nothing was changed.",
            file=sys.stderr,
        )
        return 2

    now = datetime.now(UTC)
    memory = load("memory")
    print("demo/seed: Memory", flush=True)
    fill_memory(session, memory, now)
    print("demo/seed: Review", flush=True)
    fill_review(
        session, load("review"), {t["slug"]: t["name"] for t in memory["topics"]}
    )
    print("demo/seed: Dev flow", flush=True)
    kept = fill_devflow(session, load("devflow"), now)
    if kept is None:
        print("demo/seed: Dev flow has its projects already", flush=True)
    else:
        log = environ.get("DEMO_KEEP_ALIVE_LOG") or os.path.join(
            os.environ.get("TMPDIR", "/tmp"), f"demo-keep-alive-{os.getpid()}.log"
        )
        kept["url"] = devflow_address(environ)
        pid = start_in_background(kept, log)
        print(f"demo/seed: keeps the workers heard from, pid {pid}, log {log}")
    print("demo/seed: Notifications", flush=True)
    fill_notifications(
        session, load("notifications"), environ.get("DEMO_NOTIFICATIONS_KEY")
    )
    print("demo/seed: filled", flush=True)
    return 0
