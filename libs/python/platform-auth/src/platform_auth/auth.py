"""Who is asking, at a service's edge: the token read from the request,
verified against the core's keys, and what a request without a valid one
gets. The rules are in "How a feature authenticates" in
`High-level/docs/feature-contract.md`.

A route takes one of two requirements. `page` sends a request without a valid
token to the core's refresh endpoint with the way back, and `api` answers it
401 with an empty body, since a script cannot follow a redirect. A missing
token, an expired one and one that fails verification are the same to both:
the service never decides between refreshing and logging in, the core does.
Both take only a user's token: an agent's is answered as no token, so a route
is closed to agents unless it names the level it requires. `api_at(level)` is
that route: `api` that also takes an agent token at `level` or above, and
answers one below it 403.

Both find the key cache at `request.app.state.keys`, which the service sets
when it starts.
"""

import time
from collections.abc import Awaitable, Callable
from functools import wraps
from urllib.parse import quote

import jwt
from starlette.requests import Request
from starlette.responses import PlainTextResponse, RedirectResponse, Response
from starlette.types import Scope

from platform_auth.keys import KeyCache
from platform_auth.verify import Claims, Level, Refused, verify

# Set by the core at login and refresh, see "The session" in
# Core/docs/core-architecture.md.
ACCESS_COOKIE = "__Host-access"

# The core's deciding endpoint. Relative, since every service sits on the
# platform's one origin.
REFRESH_PATH = "/auth/refresh"

Endpoint = Callable[[Request, Claims], Awaitable[Response]]


def _carried(request: Request) -> tuple[str, bool] | None:
    """The token the request carries and whether it came in the
    `Authorization` header, or None if it carries none that could be valid.
    The header, when there is one, is the only place looked: a header that is
    present but malformed is a refusal, never a reason to fall back to the
    cookie."""
    headers = request.headers.getlist("authorization")
    if headers:
        if len(headers) != 1:
            return None
        scheme, _, token = headers[0].partition(" ")
        if scheme.lower() != "bearer" or not token or " " in token:
            return None
        return token, True
    if cookie := request.cookies.get(ACCESS_COOKIE):
        return cookie, False
    return None


def bearer_token(request: Request) -> str | None:
    """The token the request carries, from the header or else the cookie, or
    None if it carries none that could be valid."""
    carried = _carried(request)
    return None if carried is None else carried[0]


async def authenticate(request: Request, keys: KeyCache, now: int) -> Claims | None:
    """The claims of the request's token if it is valid at `now`, otherwise
    None. A core that cannot be reached, with the key not cached, is one more
    way of having no valid token. An agent's token is taken only from the
    `Authorization` header: one in the cookie, where only a browser session
    puts a token, is no token. The claims may still be an agent's, which only
    a route naming a level accepts."""
    carried = _carried(request)
    if carried is None:
        return None
    token, from_header = carried
    # Reading the `kid` here only picks which key to fetch, so a token with no
    # usable one costs no key set request. It is not a second rule: `verify`
    # makes the same check and is the one that decides.
    try:
        key_id = jwt.get_unverified_header(token).get("kid")
    except jwt.PyJWTError:
        return None
    if not isinstance(key_id, str):
        return None
    key = await keys.find(key_id, now)
    try:
        claims = verify(token, {key_id: key} if key is not None else {}, now)
    except Refused:
        return None
    if claims.is_agent and not from_header:
        return None
    return claims


def refresh_location(request: Request) -> str:
    """`/auth/refresh` with the path and query exactly as the browser sent
    them, encoded once more as `return_to`. The service does not judge the
    path; the core checks it once, after decoding."""
    path = request.scope.get("raw_path") or request.scope["path"].encode()
    if query := request.scope["query_string"]:
        path += b"?" + query
    return f"{REFRESH_PATH}?return_to={quote(path, safe='')}"


async def _claims(request: Request) -> Claims | None:
    # The time is read once here, at the edge, and passed down.
    return await authenticate(request, request.app.state.keys, int(time.time()))


async def _users_claims(request: Request) -> Claims | None:
    """The claims of a user's valid token. Closed by default: an agent's
    token, on a route that names no level, is answered as no token."""
    claims = await _claims(request)
    return None if claims is None or claims.is_agent else claims


def page(endpoint: Endpoint) -> Callable[[Request], Awaitable[Response]]:
    """For a page a browser loads: without a valid token, a 303 to the core's
    refresh endpoint, which refreshes or sends the browser to log in, and
    back here either way."""

    @wraps(endpoint)
    async def required(request: Request) -> Response:
        if (claims := await _users_claims(request)) is None:
            return RedirectResponse(refresh_location(request), status_code=303)
        return await endpoint(request, claims)

    return required


def api(endpoint: Endpoint) -> Callable[[Request], Awaitable[Response]]:
    """For a route a script calls: without a valid token, 401 with an empty
    body, the same whatever the reason, and the frontend refreshes and
    retries."""

    @wraps(endpoint)
    async def required(request: Request) -> Response:
        if (claims := await _users_claims(request)) is None:
            return Response(status_code=401)
        return await endpoint(request, claims)

    return required


def api_at(
    level: Level,
) -> Callable[[Endpoint], Callable[[Request], Awaitable[Response]]]:
    """For a route a script or an agent calls, open to agents at `level` and
    above: `api` with an agent token at that level as well as a user's token.
    An agent token below it is valid, so it gets 403 with a body naming the
    level required, rather than the 401 that would send a caller to refresh.

    ```python
    @auth.api_at(Level.READ)
    async def list_items(request: Request, claims: Claims) -> Response: ...
    ```
    """

    def wrap(endpoint: Endpoint) -> Callable[[Request], Awaitable[Response]]:
        @wraps(endpoint)
        async def required(request: Request) -> Response:
            if (claims := await _claims(request)) is None:
                return Response(status_code=401)
            if claims.level is not None and not claims.level.includes(level):
                return PlainTextResponse(
                    f"Forbidden: this route requires an agent token at level"
                    f" {level.value} or above.\n",
                    status_code=403,
                )
            return await endpoint(request, claims)

        return required

    return wrap


async def carries_an_agent_token(scope: Scope) -> bool:
    """Whether the request is authenticated by a valid agent token in its
    `Authorization` header, by the key cache of the app the scope is for.
    False for every other request, and for an app with no key cache."""
    keys = getattr(getattr(scope.get("app"), "state", None), "keys", None)
    if not isinstance(keys, KeyCache):
        return False
    claims = await authenticate(Request(scope), keys, int(time.time()))
    # `authenticate` takes an agent token only from the header.
    return claims is not None and claims.is_agent
