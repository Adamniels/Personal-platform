"""After the seed: the made up machines and workers keep being heard from, as
the machine program and a worker would, so the Machines page, the Workers tab,
Running now and Home do not go quiet a minute after the start. Without it a
machine reads offline after a minute, a worker is not heard from after two, and
the card being built is lost.

It runs in the background, in the start's own process group, so it ends with
the copy; and it ends by itself once the platform has not answered for two
minutes, or after twelve hours. Every few seconds each machine says hello and
syncs, each worker says hello, and the working one posts the next line of its
log, its heartbeat. A run the owner stops in Running now is ended as stopped,
as a worker ends it."""

import os
import sys
import time
from datetime import UTC, datetime
from typing import Any

from seeding.client import Key, Refused
from seeding.devflow import sync

EVERY_SECONDS = 15
QUIET_SECONDS = 120
LASTS_SECONDS = 12 * 3600


def beat(state: dict[str, Any]) -> None:
    """One round of hellos, syncs and the working run's heartbeat."""
    url = state["url"]
    for machine in state["machines"]:
        Key(url, machine["key"]).post("/devflow/api/machine/hello", machine["hello"])
        sync(machine, url)
    for worker in state["workers"]:
        key = Key(url, worker["key"])
        key.post("/devflow/api/worker/hello", worker["hello"])
        job = worker.get("job")
        if job is None:
            continue
        lines = []
        if worker["seq"] < len(state["log"]):
            kind, text = state["log"][worker["seq"]]
            worker["seq"] += 1
            lines.append(
                {
                    "seq": worker["seq"],
                    "at": datetime.now(UTC).isoformat(),
                    "kind": kind,
                    "text": text,
                }
            )
        try:
            answer = key.post(
                f"/devflow/api/worker/jobs/{job}/log",
                {
                    "worker_id": worker["hello"]["worker_id"],
                    "lines": lines,
                    "usage": {
                        "input_tokens": 40 + worker["seq"],
                        "cache_creation_input_tokens": 0,
                        "cache_read_input_tokens": 0,
                        "output_tokens": 380 * worker["seq"],
                    },
                },
            )
        except Refused as refused:
            if refused.status != 404:
                raise
            # The run ended some other way: the worker is free from now on.
            worker["job"] = None
            continue
        if answer and answer.get("stop"):
            key.post(
                f"/devflow/api/worker/jobs/{job}/result",
                {
                    "worker_id": worker["hello"]["worker_id"],
                    "outcome": "stopped",
                    "report": None,
                    "failure": None,
                    "check": None,
                    "branch": None,
                    "head_commit": None,
                    "auth_method": "oauth_token",
                    "usage": {},
                    "duration_ms": 1000,
                    "stderr": "",
                },
            )
            worker["job"] = None


def keep_alive(state: dict[str, Any]) -> None:
    started = heard = time.monotonic()
    while time.monotonic() - started < LASTS_SECONDS:
        try:
            beat(state)
            heard = time.monotonic()
        except (OSError, Refused) as error:
            print(f"keep-alive: {error}", file=sys.stderr, flush=True)
            if time.monotonic() - heard > QUIET_SECONDS:
                return
        time.sleep(EVERY_SECONDS)


def start_in_background(state: dict[str, Any], log: str) -> int:
    """Forks the keep-alive, which stays in this process group, writes to
    `log` and holds none of the seed's own output open, so whoever waits for
    the seed's output is not kept waiting. The child's pid."""
    pid = os.fork()
    if pid:
        return pid
    try:
        out = os.open(log, os.O_WRONLY | os.O_CREAT | os.O_APPEND, 0o600)
        null = os.open(os.devnull, os.O_RDONLY)
        os.dup2(null, 0)
        os.dup2(out, 1)
        os.dup2(out, 2)
        os.closerange(3, 256)
        sys.stdout = os.fdopen(1, "w", buffering=1)
        sys.stderr = os.fdopen(2, "w", buffering=1)
        keep_alive(state)
    finally:
        os._exit(0)
