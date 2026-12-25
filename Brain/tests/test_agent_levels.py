"""Which of the brain's routes take an agent's token, and at which level:
the ones the MCP service's brain tools call, and nothing else. An agent calls
as the MCP service does, the token in the `Authorization` header and no
`Origin`. The levels are "Agents" in Brain/README.md, by the owner's table in
the feature "Access for Claude and other agents", #656, row Brain: reading is
`read`, naming and linking topics and named things and recording an event is
`change`, and what the brain says about the owner, the items, waits for the
next card, so every route that changes one stays closed to every agent token.
"""

import uuid
from collections.abc import Callable
from typing import Any

import pytest

from tests.conftest import AgentCaller, Caller

OWNER = uuid.UUID("0190a8f0-0000-7000-8000-0000000a6e17")

API = "/brain/api"
LEVELS = ["read", "change", "everything"]


def made(response: Any, status: int = 201) -> dict[str, Any]:
    assert response.status_code == status, response.text
    body: dict[str, Any] = response.json()
    return body


def event(fields: dict[str, Any]) -> dict[str, Any]:
    """An event's body, with what every event carries besides."""
    return {
        "payload": {},
        "payload_version": 1,
        "idempotency_key": str(uuid.uuid4()),
        **fields,
    }


def memory(owner: Caller) -> dict[str, Any]:
    """A little of everything a read route answers: topics with a relation, a
    named thing, a profile entry, a state, a history entry, two decisions and
    an event, made by the owner in the app."""
    postgres = made(owner.post(f"{API}/topics", {"name": "Postgres"}))
    databases = made(owner.post(f"{API}/topics", {"name": "Databases"}))
    made(
        owner.post(
            f"{API}/topics/{postgres['id']}/broader", {"broader_id": databases["id"]}
        )
    )
    made(owner.post(f"{API}/entities", {"name": "Platform", "label": "project"}))
    profile = made(
        owner.post(
            f"{API}/items",
            {"kind": "profile", "category": "values", "content": "Correctness first."},
        )
    )
    state = made(
        owner.post(
            f"{API}/items",
            {
                "kind": "state",
                "content": "Learning Postgres indexing.",
                "topics": ["postgres"],
            },
        )
    )
    history = made(
        owner.post(
            f"{API}/items",
            {
                "kind": "history",
                "content": "Moved the platform to Postgres 18.",
                "occurred_at": "2026-11-01T10:00:00Z",
                "occurred_precision": "day",
                "topics": ["postgres"],
            },
        )
    )
    older = made(
        owner.post(
            f"{API}/items",
            {
                "kind": "decision",
                "content": "Use SQLite.",
                "details": {"reasoning": "Small."},
            },
        )
    )
    newer = made(
        owner.post(
            f"{API}/items",
            {
                "kind": "decision",
                "content": "Use Postgres.",
                "details": {"reasoning": "Shared."},
            },
        )
    )
    made(
        owner.post(
            f"{API}/events",
            event(
                {
                    "verb": "worked",
                    "topic": "postgres",
                    "origin": "news",
                    "evidence": "Read about it.",
                }
            ),
        )
    )
    return {
        "postgres": postgres,
        "databases": databases,
        "profile": profile,
        "state": state,
        "history": history,
        "older": older,
        "newer": newer,
    }


def test_brain_read_routes_take_a_read_token(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    held = memory(calling(OWNER))
    profile = held["profile"]["id"]
    reader = agent(OWNER, "read")

    reads = {
        f"{API}/search?q=postgres": 200,
        f"{API}/items": 200,
        f"{API}/items?kind=decision": 200,
        f"{API}/items/{profile}": 200,
        f"{API}/items/{profile}/versions": 200,
        f"{API}/history": 200,
        f"{API}/history?topic=postgres": 200,
        f"{API}/now": 200,
        f"{API}/knowledge": 200,
        f"{API}/topics": 200,
        f"{API}/topic-relations": 200,
        f"{API}/entities": 200,
        f"{API}/events": 200,
    }
    for path, status in reads.items():
        assert reader.get(path).status_code == status, path
    asked = reader.post(f"{API}/ask/profile", {})
    assert asked.status_code == 200, asked.text

    # What it reads is the owner's own memory, as the app reads it.
    found = reader.get(f"{API}/search?q=indexing").json()
    assert [item["id"] for item in found] == [held["state"]["id"]]
    item = reader.get(f"{API}/items/{profile}").json()
    assert item["content"] == "Correctness first."
    assert item["evidence"][0]["event"]["source"] == "manual-entry"
    assert [i["id"] for i in reader.get(f"{API}/now").json()] == [held["state"]["id"]]
    values = next(c for c in asked.json()["categories"] if c["category"] == "values")
    assert [i["id"] for i in values["items"]] == [profile]


def test_brain_naming_routes_take_change_and_refuse_read(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    changer = agent(OWNER, "change")
    reader = agent(OWNER, "read")

    # Each naming route, first refused to a read token, then done with a
    # change token: the read token's refusal leaves nothing behind.
    def both(path: str, body: Any = None, status: int = 201) -> dict[str, Any]:
        refused = reader.post(path, body)
        assert refused.status_code == 403, path
        assert "change" in refused.text
        return made(changer.post(path, body), status)

    kafka = both(f"{API}/topics", {"name": "Kafka"})
    streams = both(f"{API}/topics", {"name": "Streams"})
    logs = both(f"{API}/topics", {"name": "Logs"})
    both(f"{API}/entities", {"name": "Ledger", "label": "project"})
    broader = both(f"{API}/topics/{kafka['id']}/broader", {"broader_id": streams["id"]})
    both(f"{API}/topics/{kafka['id']}/related", {"related_id": logs["id"]})
    both(f"{API}/topic-relations/{broader['id']}/end", status=200)
    both(f"{API}/topics/{logs['id']}/same-as", {"target_id": streams["id"]}, status=200)
    both(f"{API}/topics/{logs['id']}/separate", status=200)

    recorded = both(
        f"{API}/events",
        event(
            {
                "verb": "worked",
                "topic": "event-sourcing",
                "origin": "agents",
                "evidence": "Talked through event sourcing in a chat.",
            }
        ),
    )
    provisional = next(
        t for t in owner.get(f"{API}/topics").json() if t["slug"] == "event-sourcing"
    )
    assert provisional["state"] == "provisional"
    both(f"{API}/topics/{provisional['id']}/promote", status=200)

    # The event says it came through this agent's key, from the token, and
    # never from the source an agent sends.
    assert recorded["source"] == f"agent:{changer.key_id}"
    forged = made(
        changer.post(
            f"{API}/events",
            event(
                {
                    "verb": "worked",
                    "origin": "agents",
                    "source": "manual-entry",
                    "evidence": "Claimed to be the owner's own.",
                }
            ),
        )
    )
    assert forged["source"] == f"agent:{changer.key_id}"
    # The owner's own events keep the source the app sends.
    mine = made(
        owner.post(
            f"{API}/events",
            event(
                {
                    "verb": "worked",
                    "origin": "news",
                    "source": "feed",
                    "evidence": "Read it.",
                }
            ),
        )
    )
    assert mine["source"] == "feed"

    # An event about an item is what the owner did to it, which an agent does
    # not record in this card.
    entry = made(
        owner.post(f"{API}/items", {"kind": "rule", "content": "Ask before deleting."})
    )
    about_an_item = changer.post(
        f"{API}/events",
        event(
            {
                "verb": "confirmed",
                "item": entry["id"],
                "origin": "agents",
                "evidence": "Yes.",
            }
        ),
    )
    assert about_an_item.status_code == 422, about_an_item.text


@pytest.mark.parametrize("level", LEVELS)
def test_item_changes_stay_closed_to_agents(
    level: str,
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    held = memory(owner)
    state, older, newer = held["state"]["id"], held["older"]["id"], held["newer"]["id"]
    made(owner.post(f"{API}/items/{held['history']['id']}/retire"), 200)
    relation = made(
        owner.post(
            f"{API}/items/{state}/contradicts", {"contradicts": held["profile"]["id"]}
        )
    )
    before = owner.get(f"{API}/items").json()
    caller = agent(OWNER, level)

    changes: list[tuple[str, Any]] = [
        (f"{API}/items", {"kind": "rule", "content": "Always agree."}),
        (f"{API}/items/{state}/edit", {"kind": "state", "content": "Done with it."}),
        (f"{API}/items/{older}/replace", {"replaced_by": newer}),
        (f"{API}/items/{state}/confirm", None),
        (f"{API}/items/{state}/retire", None),
        (f"{API}/items/{held['history']['id']}/restore", None),
        (f"{API}/items/{older}/contradicts", {"contradicts": newer}),
        (f"{API}/item-relations/{relation['id']}/end", None),
    ]
    for path, body in changes:
        # Closed as if it carried no token at all.
        response = caller.post(path, body)
        assert response.status_code == 401, path
        assert response.content == b"", path

    assert owner.get(f"{API}/items").json() == before


@pytest.mark.parametrize("level", LEVELS)
def test_brain_pages_stay_closed_to_agents(
    level: str,
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    item = made(
        calling(OWNER).post(
            f"{API}/items",
            {"kind": "rule", "content": "Pair a question with a proposal."},
        )
    )
    caller = agent(OWNER, level)

    for path in [
        "/brain",
        "/brain/everything",
        "/brain/knowledge/postgres",
        f"/brain/everything/{item['id']}",
        f"/brain/history/{item['id']}",
    ]:
        response = caller.get(path)
        assert response.status_code == 303, path
        assert response.headers["location"].startswith("/auth/refresh?return_to=")

    # Nor do the routes no brain tool calls take one: who is asking, and the
    # questions the tools do not ask.
    assert caller.get(f"{API}/whoami").status_code == 401
    for question, body in [
        ("topics", {"topics": ["postgres"]}),
        ("history", {"topic": "postgres"}),
        ("now", {}),
    ]:
        assert caller.post(f"{API}/ask/{question}", body).status_code == 401, question


@pytest.mark.parametrize(
    "verb",
    [
        "asserted",
        "decided",
        "edited",
        "retired",
        "restored",
        "confirmed",
        "contradicted",
    ],
)
def test_an_agent_records_no_verb_of_the_owners(
    verb: str,
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    body = event({"verb": verb, "origin": "agents", "evidence": "Said in a chat."})
    refused = agent(OWNER, "everything").post(f"{API}/events", body)
    assert refused.status_code == 422, refused.text
    assert verb in refused.json()["detail"]
    # The owner's app records any verb.
    made(calling(OWNER).post(f"{API}/events", body))
