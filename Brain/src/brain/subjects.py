"""The API for the brain's subjects, what a user's memory can be about:
topics and named things, under `/brain/api/`. Every route needs a valid
token, and acts for the account it names, through `brain.db.transaction`.
What each does is in `brain.topics` and `brain.entities`; this module only
reads the request and shapes the answer. A feature is never a subject, so
nothing here names one.
The routes are listed in "What it serves" in Brain/README.md."""

import re
from datetime import UTC, datetime
from typing import Annotated, Any, Literal
from uuid import UUID

from fastapi import APIRouter, Request
from fastapi.responses import JSONResponse, Response
from platform_auth.verify import Claims, Level
from pydantic import BaseModel, StringConstraints

from brain import db, entities, topics
from brain.edge import (
    CONFLICT,
    FORBIDDEN,
    NOT_FOUND,
    REFUSED,
    UNAUTHORIZED,
    body_as,
    documented,
    open_to_agents_at,
    path_id,
)
from brain.errors import NotFound, Refused

router = APIRouter(prefix="/brain/api")

# A name as a person types it: surrounding space dropped, then 1 to 200
# characters.
Name = Annotated[
    str, StringConstraints(strip_whitespace=True, min_length=1, max_length=200)
]
Slug = Annotated[
    str, StringConstraints(pattern=topics.SLUG_PATTERN, max_length=topics.SLUG_MAX)
]


# A label, such as `project`: free text, surrounding space dropped, then 1 to
# 80 characters.
Label = Annotated[
    str, StringConstraints(strip_whitespace=True, min_length=1, max_length=80)
]


class NewTopic(BaseModel):
    name: Name
    # Without one, the slug is made from the name, see `topics.slug_from`.
    slug: Slug | None = None


class SameAs(BaseModel):
    target_id: UUID


class Topic(BaseModel):
    id: UUID
    slug: str
    name: str
    state: Literal["canonical", "provisional"]
    # The topic this one was marked the same as, or null.
    alias_of: UUID | None
    # The topic this one is read as: alias_of when it is an alias, else id.
    resolves_to: UUID
    created_at: datetime
    # When it was retired, or null. A retired topic is left out of every list
    # and search of topics, and read only by its id or its slug.
    retired_at: datetime | None
    # The agent key whose token retired it, or null when the owner's app did,
    # or it never was; kept when it comes back.
    retired_agent_key_id: UUID | None
    # Whether anything is about it: an item, active or inactive, a relation
    # that holds, an alias of it, or its being an alias. Only a topic not in
    # use may be retired.
    in_use: bool

    @classmethod
    def of(cls, topic: topics.Topic) -> Topic:
        return cls(
            id=topic.id,
            slug=topic.slug,
            name=topic.name,
            state=topic.state,
            alias_of=topic.alias_of,
            resolves_to=topic.resolves_to,
            created_at=topic.created_at,
            retired_at=topic.retired_at,
            retired_agent_key_id=topic.retired_agent_key_id,
            in_use=topic.in_use,
        )


class NewEntity(BaseModel):
    name: Name
    label: Label | None = None


class Entity(BaseModel):
    id: UUID
    name: str
    label: str | None
    created_at: datetime

    @classmethod
    def of(cls, entity: entities.Entity) -> Entity:
        return cls(
            id=entity.id,
            name=entity.name,
            label=entity.label,
            created_at=entity.created_at,
        )


def answer(
    model: BaseModel | list[Topic] | list[Entity] | list[TopicRelation],
    status: int = 200,
) -> Response:
    if isinstance(model, list):
        return JSONResponse([item.model_dump(mode="json") for item in model])
    return JSONResponse(model.model_dump(mode="json"), status_code=status)


@router.get("/topics", response_model=list[Topic], responses=UNAUTHORIZED)
@open_to_agents_at(Level.READ)
async def list_topics(request: Request, claims: Claims) -> Response:
    """Every topic the user has, aliases included, by slug. A retired topic
    is left out."""
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        found = await topics.everything(conn)
    return answer([Topic.of(topic) for topic in found])


@router.post(
    "/topics",
    status_code=201,
    response_model=Topic,
    responses={**UNAUTHORIZED, **FORBIDDEN, **REFUSED, **CONFLICT},
    openapi_extra=documented(body=NewTopic),
)
@open_to_agents_at(Level.CHANGE)
async def create_topic(request: Request, claims: Claims) -> Response:
    """A new canonical topic. A slug that is not given is made from the name;
    one the user already has is 409, unless its topic is retired: then that
    topic comes back, with its id and its own name, canonical, and nothing
    new is made."""
    body = await body_as(request, NewTopic)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        topic = await create(conn, body, now=now)
    return answer(Topic.of(topic), status=201)


async def create(
    conn: topics.Connection, body: NewTopic, *, now: datetime
) -> topics.Topic:
    """The topic `body` asks for, created canonical at `now`: what the route
    does inside its transaction, and what the evaluation's seed is loaded
    through."""
    slug = body.slug or topics.slug_from(body.name)
    if slug is None:
        raise Refused("the name has no letters or digits to make a slug from")
    return await topics.create(conn, body.name, slug, now=now)


@router.get(
    "/topics/{id}",
    response_model=Topic,
    responses={**UNAUTHORIZED, **NOT_FOUND},
    openapi_extra=documented(path=("id",)),
)
@open_to_agents_at(Level.READ)
async def read_topic(request: Request, claims: Claims) -> Response:
    """One topic by its id, a retired one included, which says when it was
    retired."""
    topic_id = path_id(request)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        topic = await topics.get(conn, topic_id)
    if topic is None:
        raise NotFound
    return answer(Topic.of(topic))


@router.get(
    "/topics/slug/{slug}",
    response_model=Topic,
    responses={**UNAUTHORIZED, **NOT_FOUND},
    openapi_extra=documented(
        path=("slug",),
        path_schemas={
            "slug": {
                "type": "string",
                "pattern": topics.SLUG_PATTERN,
                "maxLength": topics.SLUG_MAX,
            }
        },
    ),
)
@open_to_agents_at(Level.READ)
async def read_topic_by_slug(request: Request, claims: Claims) -> Response:
    """One topic by its slug, a retired one included, which says when it was
    retired. A slug that is not one is 404, as one the user has no topic
    by."""
    slug = request.path_params["slug"]
    if re.fullmatch(topics.SLUG_PATTERN, slug) is None:
        raise NotFound
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        topic = await topics.by_slug(conn, slug)
    if topic is None:
        raise NotFound
    return answer(Topic.of(topic))


# Retiring's 409, which is not the shared CONFLICT: nothing would be a second
# of anything, something is still about the topic.
IN_USE: dict[int | str, dict[str, Any]] = {
    409: {
        "description": (
            "Something is about the topic, so it is not retired: an item,"
            " active or inactive, a relation that holds, an alias of it, or"
            " its being an alias. The body says which."
        )
    }
}


@router.post(
    "/topics/{id}/retire",
    status_code=204,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND, **IN_USE},
    openapi_extra=documented(path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def retire_topic(request: Request, claims: Claims) -> Response:
    """Retires a topic nothing is about: it is left out of every list and
    search of topics, and stays, read by its id or slug, until anything names
    its slug again and brings it back. Through an agent it is marked with the
    agent's key. 409 when anything is about it, saying what: an item, active
    or inactive, a relation that holds, an alias of it, or its being an
    alias. One already retired is answered the same, 204."""
    topic_id = path_id(request)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        await topics.retire(conn, topic_id, now=now, agent_key_id=claims.agent_key_id)
    return Response(status_code=204)


@router.post(
    "/topics/{id}/promote",
    response_model=Topic,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND, **REFUSED},
    openapi_extra=documented(path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def promote_topic(request: Request, claims: Claims) -> Response:
    """Makes a provisional topic canonical. An alias is 422."""
    topic_id = path_id(request)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        topic = await topics.promote(conn, topic_id)
    return answer(Topic.of(topic))


@router.post(
    "/topics/{id}/same-as",
    response_model=Topic,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND, **REFUSED},
    openapi_extra=documented(body=SameAs, path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def same_as_topic(request: Request, claims: Claims) -> Response:
    """Marks the topic the same as the target, making it an alias that is
    read as the target. Nothing that names it changes. 422 when the target
    is itself, is not there, is an alias or is provisional, or when the topic
    is an alias or has aliases of its own."""
    topic_id = path_id(request)
    body = await body_as(request, SameAs)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        topic = await topics.same_as(conn, topic_id, body.target_id)
    return answer(Topic.of(topic))


@router.post(
    "/topics/{id}/separate",
    response_model=Topic,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND},
    openapi_extra=documented(path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def separate_topic(request: Request, claims: Claims) -> Response:
    """Makes an alias its own topic again. A topic that is not an alias is
    answered as it is."""
    topic_id = path_id(request)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        topic = await topics.separate(conn, topic_id)
    return answer(Topic.of(topic))


class Broader(BaseModel):
    broader_id: UUID


class TopicRelation(BaseModel):
    id: UUID
    # Broader than to_topic, for kind broader_than.
    from_topic: UUID
    to_topic: UUID
    kind: str
    created_at: datetime
    # Null while it holds.
    ended_at: datetime | None

    @classmethod
    def of(cls, relation: topics.TopicRelation) -> TopicRelation:
        return cls(
            id=relation.id,
            from_topic=relation.from_topic,
            to_topic=relation.to_topic,
            kind=relation.kind,
            created_at=relation.created_at,
            ended_at=relation.ended_at,
        )


@router.post(
    "/topics/{id}/broader",
    status_code=201,
    response_model=TopicRelation,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND, **REFUSED, **CONFLICT},
    openapi_extra=documented(body=Broader, path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def add_broader(request: Request, claims: Claims) -> Response:
    """Places the topic under a broader one, a broader_than relation from the
    broader topic to this one. 422 when the broader topic is not there or the
    relation would close a loop, read through aliases; 409 when it already
    holds."""
    topic_id = path_id(request)
    body = await body_as(request, Broader)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        relation = await topics.add_broader(conn, topic_id, body.broader_id, now=now)
    return answer(TopicRelation.of(relation), status=201)


class Related(BaseModel):
    related_id: UUID


@router.post(
    "/topics/{id}/related",
    status_code=201,
    response_model=TopicRelation,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND, **REFUSED, **CONFLICT},
    openapi_extra=documented(body=Related, path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def add_related(request: Request, claims: Claims) -> Response:
    """Relates the topic to another, a related_to relation from this topic
    to it, read either way round. Asking about one lists the other by slug,
    without what is known about it. 422 when the other topic is not there or
    the two are one topic, read through aliases; 409 when it already holds,
    either way round."""
    topic_id = path_id(request)
    body = await body_as(request, Related)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        relation = await topics.add_related(conn, topic_id, body.related_id, now=now)
    return answer(TopicRelation.of(relation), status=201)


@router.get(
    "/topic-relations", response_model=list[TopicRelation], responses=UNAUTHORIZED
)
@open_to_agents_at(Level.READ)
async def list_relations(request: Request, claims: Claims) -> Response:
    """Every relation between the user's topics that holds, of every kind,
    in the order they were made. Each end is the topic as it was given, an
    alias included, to be read through `resolves_to` from the topics list.
    An ended relation is not listed."""
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        found = await topics.holding(conn)
    return answer([TopicRelation.of(relation) for relation in found])


@router.post(
    "/topic-relations/{id}/end",
    response_model=TopicRelation,
    responses={**UNAUTHORIZED, **FORBIDDEN, **NOT_FOUND},
    openapi_extra=documented(path=("id",)),
)
@open_to_agents_at(Level.CHANGE)
async def end_relation(request: Request, claims: Claims) -> Response:
    """Ends a relation, which stays, with the time it ended. One already
    ended is answered as it is."""
    relation_id = path_id(request)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        relation = await topics.end_relation(conn, relation_id, now=now)
    return answer(TopicRelation.of(relation))


@router.get("/entities", response_model=list[Entity], responses=UNAUTHORIZED)
@open_to_agents_at(Level.READ)
async def list_entities(request: Request, claims: Claims) -> Response:
    """Every named thing the user has, by name."""
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        found = await entities.everything(conn)
    return answer([Entity.of(entity) for entity in found])


@router.post(
    "/entities",
    status_code=201,
    response_model=Entity,
    responses={**UNAUTHORIZED, **FORBIDDEN, **REFUSED, **CONFLICT},
    openapi_extra=documented(body=NewEntity),
)
@open_to_agents_at(Level.CHANGE)
async def create_entity(request: Request, claims: Claims) -> Response:
    """A new named thing, with an optional label such as project. A name the
    user already has, in any letter case, is 409."""
    body = await body_as(request, NewEntity)
    now = datetime.now(UTC)
    async with db.transaction(request.app.state.pool, claims.account_id) as conn:
        entity = await entities.create(conn, body.name, body.label, now=now)
    return answer(Entity.of(entity), status=201)
