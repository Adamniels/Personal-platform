"""demo/seed against a started platform: what it fills, that it can run again,
and what it refuses. See demo/README.md."""

import json
import threading
from collections.abc import Callable
from datetime import UTC, datetime, timedelta
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from zoneinfo import ZoneInfo

import pytest
from seed_helpers import register, run_seed, session
from seeding.client import Session

# The seed fills a copy Dev flow starts, beside its services, and its
# keep-alive reaches Dev flow on its own port there; never the hosted platform.
pytestmark = pytest.mark.dev_stack_only(
    reason="demo/seed fills a copy Dev flow starts, never the hosted platform"
)


@pytest.fixture
def account(base_url: str) -> str:
    return register(base_url)


@pytest.fixture
def seeded(base_url: str, account: str) -> Callable[[], Session]:
    """The account filled by the seed, and a way to log it in."""
    ran = run_seed(base_url, account)
    assert ran.returncode == 0, ran.stdout + ran.stderr
    return lambda: session(base_url, account)


def _projects(s: Session) -> dict[str, str]:
    listed = s.get("/devflow/api/projects")
    listed = listed["projects"] if isinstance(listed, dict) else listed
    return {project["name"]: project["id"] for project in listed}


def _board(s: Session, project: str) -> dict:
    lanes = s.get(f"/devflow/api/projects/{project}/board")["lanes"]
    return {
        (lane["kind"], lane["number"]): {
            "state": lane["state"],
            "cards": {card["number"]: card["column"] for card in lane["cards"]},
        }
        for lane in lanes
    }


def _worker_states(s: Session, project: str) -> list[str]:
    workers = s.get(f"/devflow/api/projects/{project}/workers")["workers"]
    return sorted(
        worker["doing"]["state"] for worker in workers if worker["doing"] is not None
    )


def test_the_seed_fills_every_part(seeded):
    s = seeded()

    # Dev flow: two projects. In ledgerline, a feature being built with
    # cards in every state and the owner's step that comes later, one ready to
    # merge with two decisions open, one merged, a step that can be done and a
    # card on its own.
    projects = _projects(s)
    assert set(projects) == {"ledgerline", "trailnotes"}
    board = _board(s, projects["ledgerline"])
    building = board[("feature", 10)]
    assert building["state"] == "building"
    assert building["cards"] == {
        10: "queued",
        11: "done",
        12: "in_progress",
        13: "queued",
        14: "queued",
    }
    assert board[("feature", 20)]["state"] == "ready"
    offer = s.get(f"/devflow/api/projects/{projects['ledgerline']}/features/20/merge")
    assert (offer["review"], offer["unanswered"]) == ("approved", 2)
    assert board[("feature", 30)]["state"] == "merged"
    assert board[("own", None)]["cards"] == {40: "needs_you", 45: "done", 46: "backlog"}
    # Needs you: the feature to merge, its two decisions, the step and the
    # stopped card.
    waiting = s.get("/devflow/api/waiting")
    assert waiting["count"] == 5
    # In trailnotes, a stopped card.
    assert _board(s, projects["trailnotes"])[("own", None)]["cards"] == {7: "needs_you"}
    assert [card["number"] for card in waiting["stopped_cards"]] == [7]
    # Workers that work, are on hold and are free, on machines that are online.
    assert _worker_states(s, projects["ledgerline"]) == ["on_hold", "working"]
    assert _worker_states(s, projects["trailnotes"]) == ["free"]
    machines = s.get("/devflow/api/machines")
    assert sorted(m["name"] for m in machines) == ["atlas", "studio"]
    assert all(m["online"] for m in machines)

    # Review: three decks of about thirty cards, some due now, some later, and
    # graded.
    decks = {deck["name"]: deck for deck in s.get("/review/api/decks")}
    assert set(decks) == {"Compilers", "Computer networks", "Swedish history"}
    assert 25 <= sum(deck["card_count"] for deck in decks.values()) <= 40
    cards = s.get("/review/api/cards")
    now = datetime.now(UTC)
    assert s.get("/review/api/queue")["total"] > 0
    later = [
        c for c in cards if datetime.fromisoformat(c["due"]) > now + timedelta(days=1)
    ]
    assert len(later) >= 10
    assert len([c for c in cards if c["last_review"] is not None]) >= 15

    # Memory: a profile, rules, topics at different levels, and decisions and
    # events over the last month, today and yesterday among them.
    items = s.get("/brain/api/items")
    by_kind: dict[str, list[dict]] = {}
    for item in items:
        by_kind.setdefault(item["kind"], []).append(item)
    assert {i["category"] for i in by_kind["profile"]} >= {"identity", "goals"}
    assert len(by_kind["rule"]) >= 3
    assert len({i["value"] for i in by_kind["topic_level"]}) >= 3
    assert len(by_kind["decision"]) >= 3
    zone = ZoneInfo("Europe/Stockholm")
    days = {
        datetime.fromisoformat(i["occurred_at"]).astimezone(zone).date()
        for i in by_kind["history"] + by_kind["decision"]
    }
    today = datetime.now(zone).date()
    assert {today, today - timedelta(days=1)} <= days
    assert min(days) >= today - timedelta(days=31)


def _snapshot(s: Session) -> dict:
    """What the seed made, without what changes by itself as time passes."""
    projects = _projects(s)
    return {
        "items": sorted((i["kind"], i["content"]) for i in s.get("/brain/api/items")),
        "topics": sorted(t["slug"] for t in s.get("/brain/api/topics")),
        "decks": sorted(
            (d["name"], d["card_count"]) for d in s.get("/review/api/decks")
        ),
        "cards": sorted((c["front"], c["version"]) for c in s.get("/review/api/cards")),
        "projects": sorted(projects),
        "boards": {
            name: sorted(map(repr, _board(s, project).items()))
            for name, project in projects.items()
        },
        "machines": sorted(m["name"] for m in s.get("/devflow/api/machines")),
        "world": json.dumps(s.get("/devflow/api/fake/world"), sort_keys=True),
        "notifications": sorted(
            (n["title"], n["path"], n["read_at"] is None)
            for n in s.get("/notifications/api/notifications")["notifications"]
        ),
    }


def test_the_copy_has_notifications(seeded):
    s = seeded()

    # Dev flow's eight, sent with its key as Dev flow sends them, in its
    # groups, some new and some read.
    listed = s.get("/notifications/api/notifications")
    notifications = listed["notifications"]
    assert len(notifications) == 8
    assert listed["more"] is False
    assert {n["source_name"] for n in notifications} == {"Dev flow"}
    assert {n["group_name"] for n in notifications} <= {
        "Something stopped",
        "Ready for you",
        "Needs an answer",
        "Your step",
    }
    new = [n for n in notifications if n["read_at"] is None]
    assert 0 < len(new) < len(notifications)
    assert s.get("/notifications/api/unread") == {"unread": len(new)}

    # Each leads to a page the copy has, naming a project of it by its id.
    projects = set(_projects(s).values())
    for n in notifications:
        path = n["path"]
        assert path.startswith("/devflow"), path
        assert "{" not in path, path
        assert s.request("GET", path).status == 200, path
        assert path == "/devflow/machines" or any(p in path for p in projects), path


def test_the_seed_can_run_twice(seeded, base_url, account):
    before = _snapshot(seeded())

    again = run_seed(base_url, account)

    assert again.returncode == 0, again.stdout + again.stderr
    assert _snapshot(seeded()) == before


def _nothing_in(s: Session) -> None:
    assert s.get("/review/api/decks") == []
    assert s.get("/brain/api/items") == []
    assert _projects(s) == {}
    assert s.get("/notifications/api/notifications")["notifications"] == []


def test_the_seed_refuses_a_platform_that_is_not_a_copy(base_url, account):
    # Without DEVFLOW=1, or with it set to something else, nothing changes.
    for devflow in (None, "0"):
        refused = run_seed(base_url, account, devflow=devflow)
        assert refused.returncode == 2, refused.stdout + refused.stderr
        assert "DEVFLOW=1 is not set" in refused.stderr
    _nothing_in(session(base_url, account))

    # An account that is not made up, on another domain, is never logged in.
    real = run_seed(base_url, "someone@gmail.com")
    assert real.returncode == 2
    assert "is not a made up one" in real.stderr

    # A platform whose Dev flow talks to GitHub: the seed logs in, asks, and
    # stops there.
    asked: list[str] = []

    class RealPlatform(BaseHTTPRequestHandler):
        def do_POST(self) -> None:
            asked.append(f"POST {self.path}")
            self.send_response(303)
            self.send_header("Location", "/")
            self.send_header("Set-Cookie", "__Host-access=token; Secure; Path=/")
            self.end_headers()

        def do_GET(self) -> None:
            asked.append(f"GET {self.path}")
            body = json.dumps({"code_host": "github", "github": None}).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *args) -> None:
            pass

    server = ThreadingHTTPServer(("127.0.0.1", 0), RealPlatform)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        url = f"http://127.0.0.1:{server.server_address[1]}"
        github = run_seed(base_url, "stub@example.com", url=url)
    finally:
        server.shutdown()
    assert github.returncode == 2, github.stdout + github.stderr
    assert "code host is github, not the fake" in github.stderr
    assert asked == ["POST /login", "GET /devflow/api/status"]
