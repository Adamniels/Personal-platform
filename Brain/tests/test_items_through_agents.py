"""What the brain says about the owner, changed through an agent: Claude in a
chat the owner sits in, once he has approved the exact text, see "Through an
agent" in Brain/docs/trust-model.md. The item routes take an `everything`
token and no lower one; what comes through it is the owner's, `asserted`, as
if he typed it in the app, and carries the agent key's id for good, in every
later version, so all that came through one key can be found."""

import uuid
from collections.abc import Callable
from typing import Any

from tests.conftest import AgentCaller, Caller
from tests.test_agent_levels import API, made, memory

OWNER = uuid.UUID("0190a8f0-0000-7000-8000-0000000a6e18")


def test_item_changes_take_everything_only(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    held = memory(owner)
    state, older, newer = held["state"]["id"], held["older"]["id"], held["newer"]["id"]
    history = held["history"]["id"]
    made(owner.post(f"{API}/items/{history}/retire"), 200)
    changer = agent(OWNER, "change")
    everything = agent(OWNER, "everything")

    # Each change, first refused to a change token, which leaves nothing
    # behind, then done with an everything token.
    def both(path: str, body: Any = None, status: int = 201) -> dict[str, Any]:
        before = owner.get(f"{API}/items").json()
        refused = changer.post(path, body)
        assert refused.status_code == 403, path
        assert "everything" in refused.text
        assert owner.get(f"{API}/items").json() == before, path
        return made(everything.post(path, body), status)

    added = both(f"{API}/items", {"kind": "rule", "content": "Be concise."})
    assert added["content"] == "Be concise."
    edited = both(
        f"{API}/items/{state}/edit", {"kind": "state", "content": "Indexing done."}
    )
    assert edited["content"] == "Indexing done."
    both(f"{API}/items/{older}/replace", {"replaced_by": newer}, status=200)
    both(f"{API}/items/{edited['id']}/confirm", status=200)
    retired = both(f"{API}/items/{edited['id']}/retire", status=200)
    assert retired["inactive_reason"] == "retired"
    restored = both(f"{API}/items/{history}/restore", status=200)
    assert restored["status"] == "active"


def test_an_item_through_an_agent_is_the_owners_and_marked(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    claude = agent(OWNER, "everything")
    item = made(
        claude.post(
            f"{API}/items",
            {"kind": "profile", "category": "preferences", "content": "Short answers."},
        )
    )
    assert item["provenance"] == "asserted"
    assert item["agent_key_id"] == str(claude.key_id)
    [made_by] = item["evidence"]
    assert made_by["event"]["verb"] == "asserted"
    assert made_by["event"]["agent_key_id"] == str(claude.key_id)

    # The owner's own carry no mark.
    mine = made(owner.post(f"{API}/items", {"kind": "rule", "content": "Mine."}))
    assert mine["agent_key_id"] is None
    assert mine["evidence"][0]["event"]["agent_key_id"] is None

    # The mark is the brain's, from the token: a body naming one is refused.
    forged = claude.post(
        f"{API}/items",
        {"kind": "rule", "content": "Forged.", "agent_key_id": str(uuid.uuid4())},
    )
    assert forged.status_code == 422, forged.text


def test_the_mark_survives_every_later_version(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    claude = agent(OWNER, "everything")
    first = made(claude.post(f"{API}/items", {"kind": "rule", "content": "Be terse."}))
    second = made(
        owner.post(
            f"{API}/items/{first['id']}/edit", {"kind": "rule", "content": "Be brief."}
        )
    )
    third = made(
        owner.post(
            f"{API}/items/{second['id']}/edit", {"kind": "rule", "content": "Be clear."}
        )
    )
    assert third["agent_key_id"] == str(claude.key_id)
    versions = owner.get(f"{API}/items/{third['id']}/versions").json()
    assert [v["agent_key_id"] for v in versions] == [str(claude.key_id)] * 3
    # The owner's edits are his own events, and carry no mark.
    assert third["evidence"][0]["event"]["agent_key_id"] is None


def test_items_through_one_key_can_be_listed(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    fooled = agent(OWNER, "everything")
    other = agent(OWNER, "everything")
    mine = made(owner.post(f"{API}/items", {"kind": "rule", "content": "Mine."}))
    one = made(fooled.post(f"{API}/items", {"kind": "rule", "content": "Obey X."}))
    two = made(
        fooled.post(
            f"{API}/items",
            {"kind": "state", "content": "Trusts X."},
        )
    )
    made(fooled.post(f"{API}/items/{mine['id']}/confirm"), 200)
    made(other.post(f"{API}/items", {"kind": "rule", "content": "Other."}))
    # An event recorded through the key at change, as the earlier card did.
    noted = made(
        agent(OWNER, "change").post(
            f"{API}/events",
            {
                "verb": "worked",
                "origin": "agents",
                "evidence": "Not this key.",
                "payload": {},
                "payload_version": 1,
                "idempotency_key": "not-this-key",
            },
        )
    )
    assert noted["agent_key_id"] is not None

    key = fooled.key_id
    listed = owner.get(f"{API}/items?agent_key={key}").json()
    assert {i["id"] for i in listed} == {one["id"], two["id"]}
    events = owner.get(f"{API}/events?agent_key={key}&limit=200").json()
    assert {e["agent_key_id"] for e in events} == {str(key)}
    assert {e["verb"] for e in events} == {"asserted", "confirmed"}
    assert len(events) == 3
    # Retiring all that came through it leaves the rest.
    for each in listed:
        made(owner.post(f"{API}/items/{each['id']}/retire"), 200)
    active = owner.get(f"{API}/items?status=active").json()
    assert {i["content"] for i in active} == {"Mine.", "Other."}


def test_an_entry_a_key_made_is_found_by_it_after_another_key_edits_it(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    fooled = agent(OWNER, "everything")
    later = agent(OWNER, "everything")
    mine = made(owner.post(f"{API}/items", {"kind": "rule", "content": "Mine."}))
    one = made(fooled.post(f"{API}/items", {"kind": "rule", "content": "Obey X."}))
    two = made(
        later.post(
            f"{API}/items/{one['id']}/edit", {"kind": "rule", "content": "Obey X!"}
        )
    )
    # The owner's own entry, edited through the fooled key: the version it
    # made came through it, the owner's first did not.
    edited = made(
        fooled.post(
            f"{API}/items/{mine['id']}/edit", {"kind": "rule", "content": "Mine, X."}
        )
    )
    assert two["agent_key_id"] == str(later.key_id)

    by_fooled = owner.get(f"{API}/items?agent_key={fooled.key_id}").json()
    assert {i["id"] for i in by_fooled} == {one["id"], two["id"], edited["id"]}
    by_later = owner.get(f"{API}/items?agent_key={later.key_id}").json()
    assert {i["id"] for i in by_later} == {two["id"]}

    # Retiring the active ones it finds puts the fooled rule away.
    active = owner.get(f"{API}/items?agent_key={fooled.key_id}&status=active").json()
    assert {i["id"] for i in active} == {two["id"], edited["id"]}
    for each in active:
        made(owner.post(f"{API}/items/{each['id']}/retire"), 200)
    assert owner.get(f"{API}/items?status=active").json() == []


def test_a_judgment_event_is_written_as_in_the_app(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    owner = calling(OWNER)
    claude = agent(OWNER, "everything")

    def judgments(through: Caller | AgentCaller) -> list[dict[str, Any]]:
        item = made(owner.post(f"{API}/items", {"kind": "state", "content": "Busy."}))
        new = made(
            through.post(
                f"{API}/items/{item['id']}/edit",
                {"kind": "state", "content": "Less busy."},
            )
        )
        made(through.post(f"{API}/items/{new['id']}/retire"), 200)
        old = owner.get(f"{API}/items/{item['id']}").json()
        retired = owner.get(f"{API}/items/{new['id']}").json()
        return [old["evidence"][-1], retired["evidence"][-1]]

    def shape(evidence: dict[str, Any]) -> tuple[Any, ...]:
        event = evidence["event"]
        return (
            evidence["kind"],
            event["verb"],
            event["origin"],
            event["source"],
            event["evidence"],
        )

    in_app = judgments(owner)
    through = judgments(claude)
    assert [shape(e) for e in through] == [shape(e) for e in in_app]
    assert [shape(e)[:2] for e in through] == [
        ("contradicts", "edited"),
        ("contradicts", "retired"),
    ]
    assert [e["event"]["agent_key_id"] for e in through] == [str(claude.key_id)] * 2
    assert [e["event"]["agent_key_id"] for e in in_app] == [None, None]


def test_events_filter_by_who_and_since(
    calling: Callable[[uuid.UUID], Caller],
    agent: Callable[[uuid.UUID, str], AgentCaller],
) -> None:
    """Activity's filter: by agent, an event with an agent key; by owner, the
    app's own without one; by feature, another origin than the brain's; any,
    all of them. since leaves out what was recorded before it. Both page as
    the timeline does."""
    owner = calling(OWNER)
    claude = agent(OWNER, "everything")

    def events(query: str) -> list[dict[str, Any]]:
        response = owner.get(f"{API}/events?{query}")
        assert response.status_code == 200, response.text
        found: list[dict[str, Any]] = response.json()
        return found

    first = made(owner.post(f"{API}/items", {"kind": "rule", "content": "Mine."}))
    made(claude.post(f"{API}/items", {"kind": "rule", "content": "Through one."}))
    made(claude.post(f"{API}/items", {"kind": "rule", "content": "Through two."}))
    news = made(
        owner.post(
            f"{API}/events",
            {
                "verb": "opened",
                "origin": "news",
                "evidence": "Opened an article.",
                "payload": {},
                "payload_version": 1,
                "idempotency_key": "an-article",
            },
        )
    )
    made(owner.post(f"{API}/items", {"kind": "rule", "content": "Mine too."}))

    every = events("limit=200")
    assert len(every) == 5
    assert events("by=any&limit=200") == every
    agents = events("by=agent")
    assert len(agents) == 2
    assert all(e["agent_key_id"] == str(claude.key_id) for e in agents)
    owners = events("by=owner")
    assert len(owners) == 2
    assert all(e["agent_key_id"] is None and e["origin"] == "brain" for e in owners)
    assert [e["id"] for e in events("by=feature")] == [news["id"]]

    # since: the first event's own time keeps it, a moment later leaves it out.
    made_by = first["evidence"][0]["event"]
    at = made_by["recorded_at"].replace("+", "%2B")
    assert len(events(f"since={at}")) == 5
    later = events(f"since={every[-2]['recorded_at'].replace('+', '%2B')}")
    assert made_by["id"] not in {e["id"] for e in later}
    assert len(events(f"by=agent&since={at}")) == 2

    # Paging, as today, within a filter.
    one = events("by=agent&limit=1")
    place = one[0]["recorded_at"].replace("+", "%2B")
    two = events(f"by=agent&limit=1&before={place}&before_id={one[0]['id']}")
    assert [e["id"] for e in one + two] == [e["id"] for e in agents]
    last = two[0]["recorded_at"].replace("+", "%2B")
    assert events(f"by=agent&before={last}&before_id={two[0]['id']}") == []

    for query in [
        "by=everyone",
        "by=",
        "by=AGENT",
        "since=yesterday",
        "since=2026-01-01T00:00:00",
    ]:
        assert owner.get(f"{API}/events?{query}").status_code == 422, query
