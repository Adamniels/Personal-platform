"""The API for events, under `/brain/api/events`: the endpoint a feature
sends what happened to, "record event" in "The two contracts" in
High-level/docs/feature-contract.md. Every route needs a valid token and acts
for the account it names, through `brain.db.transaction`. The rules are in
`brain.events`; this module reads the request and shapes the answer. The
routes are listed in "What it serves" in Brain/README.md."""

import json
from dataclasses import replace
from datetime import UTC, datetime
from typing import Annotated, Any, Literal, Self
from uuid import UUID

from fastapi import APIRouter, Request
from fastapi.responses import JSONResponse, Response
from platform_auth.verify import Claims, Level
from pydantic import (
    AwareDatetime,
    BaseModel,
    ConfigDict,
    Field,
    StringConstraints,
    field_validator,
    model_validator,
)

from brain import db, events, topics
from brain.edge import (
    FORBIDDEN,
    REFUSED,
    UNAUTHORIZED,
    body_as,
    documented,
    open_to_agents_at,
    query_as,
)
from brain.errors import Refused
from brain.subjects import Name, Slug

router = APIRouter(prefix="/brain/api")

# The largest payload, as compact JSON in UTF-8.
PAYLOAD_MAX_BYTES = 16 * 1024
# The largest evidence: a few sentences that stand on their own, not a copy
# of the thing itself, which stays the feature's.
EVIDENCE_MAX = 4000

# A feature's name: lowercase letters, digits and hyphens, starting with a
# letter or digit, as a topic's slug is.
Origin = Annotated[
    str, StringConstraints(pattern=topics.SLUG_PATTERN, max_length=topics.SLUG_MAX)
]
# Free text a feature chooses, such as a run's id: surrounding space
# dropped, then 1 to 200 characters.
Text = Annotated[
    str, StringConstraints(strip_whitespace=True, min_length=1, max_length=200)
]
Evidence = Annotated[
    str,
    StringConstraints(strip_whitespace=True, min_length=1, max_length=EVIDENCE_MAX),
]
Key = Annotated[str, StringConstraints(min_length=1, max_length=200)]
# Postgres' integer, so a larger one is refused here rather than by it.
Version = Annotated[int, Field(strict=True, ge=1, le=2**31 - 1)]
Precision = Literal["instant", "day", "month", "year"]


class NewEvent(BaseModel):
    """What happened, as a feature sends it. A field it does not know is
    refused, so a misspelt one is not silently lost."""

    model_config = ConfigDict(extra="forbid")

    verb: Annotated[str, StringConstraints(min_length=1, max_length=80)]
    # What it is about, at most one: a topic by its slug, or a named thing by
    # its name. Either is created when the user does not have it yet.
    topic: Slug | None = None
    entity: Name | None = None
    # A memory item, for what the owner did to it.
    item: UUID | None = None
    # The feature sending it, never brain.
    origin: Origin
    # How it arose, such as manual-entry.
    source: Text | None = None
    # Groups the events from one pass of the feature.
    run: Text | None = None
    # When it happened, with a zone; without one, when it was recorded.
    occurred_at: AwareDatetime | None = None
    occurred_precision: Precision = "instant"
    # Readable text that stands on its own.
    evidence: Evidence
    # A JSON object, opaque to the brain, at most 16 KiB. Typed Any, since the
    # body is parsed from JSON, so every value in it already is JSON.
    payload: dict[str, Any]
    payload_version: Version
    # Unique per origin: sent again, it is the event already recorded.
    idempotency_key: Key

    @field_validator("origin")
    @classmethod
    def not_the_brain(cls, origin: str) -> str:
        if origin == events.BRAIN_ORIGIN:
            raise ValueError("brain is the brain's own origin, send the feature's")
        return origin

    @field_validator("verb", "entity", "source", "run", "evidence", "idempotency_key")
    @classmethod
    def no_nul(cls, text: str | None) -> str | None:
        # Postgres text cannot hold one.
        if text is not None and "\x00" in text:
            raise ValueError("text may not hold a NUL character")
        return text

    @field_validator("payload")
    @classmethod
    def small_and_storable(cls, payload: dict[str, Any]) -> dict[str, Any]:
        encoded = json.dumps(payload, ensure_ascii=False, separators=(",", ":"))
        if len(encoded.encode()) > PAYLOAD_MAX_BYTES:
            raise ValueError(f"the payload is over {PAYLOAD_MAX_BYTES} bytes as JSON")
        # Postgres jsonb cannot hold one, in a key or a value.
        if "\\u0000" in encoded:
            raise ValueError("the payload may not hold a NUL character")
        return payload

    @model_validator(mode="after")
    def one_subject(self) -> Self:
        if self.topic is not None and self.entity is not None:
            raise ValueError("an event is about a topic or a named thing, not both")
        return self


class EventTopic(BaseModel):
    id: UUID
    slug: str
    name: str


class EventEntity(BaseModel):
    id: UUID
    name: str


class Event(BaseModel):
    id: UUID
    verb: str
    # The topic as the event named it, an alias included.
    subject_topic: UUID | None
    # The topic it is read on: subject_topic, or its target if it is an alias.
    topic: EventTopic | None
    entity: EventEntity | None
    subject_item: UUID | None
    origin: str
    source: str | None
    run: str | None
    occurred_at: datetime
    occurred_precision: Precision
    # The brain's time when it was recorded.
    recorded_at: datetime
    evidence: str
    payload: dict[str, Any]
    payload_version: int
    idempotency_key: str
    # The item this event made, which it cannot name as its subject since it
    # comes first; null for every other event.
    made_item: UUID | None
    # The agent key whose token recorded it, from the verified token: the
    # mark of what came through an agent. Null for what the app recorded.
    agent_key_id: UUID | None

    @classmethod
    def of(cls, event: events.Event) -> Event:
        topic, entity = event.topic, event.entity
        return cls(
            id=event.id,
            verb=event.verb,
            subject_topic=event.subject_topic,
            topic=EventTopic(id=topic.id, slug=topic.slug, name=topic.name)
            if topic is not None
            else None,
            entity=EventEntity(id=entity.id, name=entity.name)
            if entity is not None
            else None,
            subject_item=event.subject_item,
            origin=event.origin,
            source=event.source,
            run=event.run,
            occurred_at=event.occurred_at,
            occurred_precision=event.occurred_precision,
            recorded_at=event.recorded_at,
            evidence=event.evidence,
            payload=event.payload,
            payload_version=event.payload_version,
            idempotency_key=event.idempotency_key,
            made_item=event.made_item,
            agent_key_id=event.agent_key_id,
        )


ALREADY_RECORDED: dict[int | str, dict[str, Any]] = {
    200: {
        "description": (
            "The user already has an event from this origin with this key:"
            " that event, unchanged."
        ),
        "model": Event,
    }
}


@router.post(
    "/events",
    status_code=201,
    response_model=Event,
    responses={**UNAUTHORIZED, **FORBIDDEN, **ALREADY_RECORDED, **REFUSED},
    openapi_extra=documented(body=NewEvent),
)
@open_to_agents_at(Level.CHANGE)
async def record_event(request: Request, claims: Claims) -> Response:
    """Records what happened, 201. The same origin and idempotency key again
    is 200, with the event already recorded. 422 for an unknown verb, an
    origin of brain, evidence that is missing or blank, a topic and a named
    thing together, a malformed slug, or a payload that is not a JSON object
    of at most 16 KiB. An unknown topic is created provisional, an unknown
    named thing is created too. Recorded through an agent, its source is
    `agent:<the key's id>`, from the token, whatever the body says, and an
    event about an item, or with a verb of the owner's own, is 422."""
    body = await body_as(request, NewEvent)
    new = recorded(body)
    if claims.is_agent:
        new = through_an_agent(new, claims)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        event, created = await events.record(conn, new, now=now)
    return JSONResponse(
        Event.of(event).model_dump(mode="json"), status_code=201 if created else 200
    )


# What an event recorded through an agent carries as its source, then the
# agent key's id: the mark that tells it from one the owner's app recorded.
AGENT_SOURCE = "agent:"

# The verbs that say what the owner asserted or decided, or did to an item:
# the brain's own and the hand made entry's, never an agent's to record.
OWNERS_VERBS = frozenset(
    {
        "asserted",
        "decided",
        "edited",
        "retired",
        "restored",
        "confirmed",
        "contradicted",
    }
)


def through_an_agent(new: events.NewEvent, claims: Claims) -> events.NewEvent:
    """`new` as an agent records it: its source the key the token names,
    written here from the verified token, so an agent can neither leave the
    mark off nor forge another; never about an item, nor with a verb that
    says what the owner asserted, decided or did to one, since what the brain
    says about the owner is not an agent's to support or contradict."""
    if new.item is not None:
        raise Refused("an event recorded through an agent names no item")
    if new.verb in OWNERS_VERBS:
        raise Refused(f"the verb {new.verb} is the owner's, never an agent's to record")
    return replace(
        new,
        source=f"{AGENT_SOURCE}{claims.agent_key_id}",
        agent_key_id=claims.agent_key_id,
    )


def recorded(body: NewEvent) -> events.NewEvent:
    """The event `body` sends, as `brain.events.record` takes it: what the
    route records, and what the evaluation's seed is loaded through."""
    return events.NewEvent(
        verb=body.verb,
        topic=body.topic,
        entity=body.entity,
        item=body.item,
        origin=body.origin,
        source=body.source,
        run=body.run,
        occurred_at=body.occurred_at,
        occurred_precision=body.occurred_precision,
        evidence=body.evidence,
        payload=body.payload,
        payload_version=body.payload_version,
        idempotency_key=body.idempotency_key,
    )


# The timeline's page size, by default and at most.
PAGE = 50
PAGE_MAX = 200


class TimelineQuery(BaseModel):
    # Only events recorded before this time, with a zone: the last one's
    # recorded_at, for the next page.
    before: AwareDatetime | None = None
    # With before, the last one's id as well, so the events recorded at the
    # same time that come after it are on the next page too.
    before_id: UUID | None = None
    limit: Annotated[int, Field(ge=1, le=PAGE_MAX)] = PAGE
    # An agent key by id: only the events recorded through it.
    agent_key: UUID | None = None
    # Who it came from: any, the default; agent, through an agent key; owner,
    # in the app with no agent key; feature, another origin than the brain's.
    by: Literal["any", "agent", "owner", "feature"] = "any"
    # Only the events recorded at this time or later, with a zone.
    since: AwareDatetime | None = None

    @model_validator(mode="after")
    def place(self) -> Self:
        if self.before_id is not None and self.before is None:
            raise ValueError("before_id is given with before")
        return self


@router.get(
    "/events",
    response_model=list[Event],
    responses={**UNAUTHORIZED, **REFUSED},
    openapi_extra=documented(query=TimelineQuery),
)
@open_to_agents_at(Level.READ)
async def list_events(request: Request, claims: Claims) -> Response:
    """The timeline: the user's events, newest recorded first, 50 at a time
    unless limit says otherwise, at most 200. The next page is the one after
    the last event: before its recorded_at, and before_id its id, since
    events recorded together share a time. Each names the item it made. With
    agent_key, only those recorded through that agent key, each event
    carrying the key it came through as agent_key_id. With by, only those
    from one kind of caller: agent, through any agent key; owner, the app's
    own with no agent key; feature, from another origin than the brain; any,
    all of them. With since, only those recorded at it or later."""
    query = query_as(request, TimelineQuery)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        found = await events.timeline(
            conn,
            before=query.before,
            before_id=query.before_id,
            limit=query.limit,
            agent_key=query.agent_key,
            by=query.by,
            since=query.since,
        )
    return JSONResponse([Event.of(event).model_dump(mode="json") for event in found])
