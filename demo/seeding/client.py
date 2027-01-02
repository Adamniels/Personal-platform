"""The seed's way into the platform: plain HTTP with the standard library, as a
program reaches it, never a browser and never a database.

A `Session` is the made up account logged in: it posts the core's login form
from the platform's origin and keeps the access cookie itself, since the
cookie is `Secure` and the seed may reach the platform over plain http on
localhost. Every change carries `Origin`, as the platform's own pages send it.
A `Key` is a machine or a worker of Dev flow's, which sends its key and no
cookie."""

import json
import ssl
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass, field
from typing import Any

# How long one request may take. The first requests after a start can be slow
# while a service warms up.
TIMEOUT_SECONDS = 60


class Refused(Exception):
    """The platform answered something the seed did not expect."""

    def __init__(self, method: str, path: str, status: int, body: str) -> None:
        super().__init__(f"{method} {path} answered {status}: {body[:600]}")
        self.status = status
        self.body = body


@dataclass
class Answer:
    status: int
    headers: dict[str, str]
    body: bytes
    set_cookies: list[str] = field(default_factory=list)

    def json(self) -> Any:
        return json.loads(self.body) if self.body else None


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def _opener() -> urllib.request.OpenerDirector:
    # The platform's certificate is Caddy's own, or there is none on localhost;
    # the seed only ever talks to the copy it was started beside.
    context = ssl.create_default_context()
    context.check_hostname = False
    context.verify_mode = ssl.CERT_NONE
    return urllib.request.build_opener(
        _NoRedirect(), urllib.request.HTTPSHandler(context=context)
    )


OPENER = _opener()


def send(
    url: str,
    method: str,
    path: str,
    *,
    data: Any = None,
    form: dict[str, str] | None = None,
    headers: dict[str, str] | None = None,
) -> Answer:
    """One request, its answer whatever its status."""
    headers = dict(headers or {})
    body: bytes | None = None
    if form is not None:
        body = urllib.parse.urlencode(form).encode()
        headers["Content-Type"] = "application/x-www-form-urlencoded"
    elif data is not None:
        body = json.dumps(data).encode()
        headers["Content-Type"] = "application/json"
    request = urllib.request.Request(
        url + path, data=body, method=method, headers=headers
    )
    try:
        with OPENER.open(request, timeout=TIMEOUT_SECONDS) as response:
            return Answer(
                response.status,
                dict(response.headers),
                response.read(),
                response.headers.get_all("Set-Cookie") or [],
            )
    except urllib.error.HTTPError as error:
        return Answer(
            error.code,
            dict(error.headers),
            error.read(),
            error.headers.get_all("Set-Cookie") or [],
        )


@dataclass
class Session:
    """The made up account, logged in."""

    url: str
    origin: str
    user: str
    password: str
    cookies: dict[str, str] = field(default_factory=dict)

    def log_in(self) -> None:
        answer = send(
            self.url,
            "POST",
            "/login",
            form={"email": self.user, "password": self.password},
            headers={"Origin": self.origin},
        )
        self._keep(answer)
        if answer.status != 303 or "__Host-access" not in self.cookies:
            raise Refused("POST", "/login", answer.status, "the login was refused")

    def _keep(self, answer: Answer) -> None:
        for line in answer.set_cookies:
            pair = line.split(";", 1)[0].strip()
            if "=" in pair:
                key, value = pair.split("=", 1)
                if value:
                    self.cookies[key] = value
                else:
                    self.cookies.pop(key, None)

    def request(
        self,
        method: str,
        path: str,
        data: Any = None,
        *,
        form: dict[str, str] | None = None,
        expect: tuple[int, ...] = (200, 201, 204),
    ) -> Answer:
        """A request as the account. A `401` logs in again once, since an
        access token is short lived; any status outside `expect` raises."""
        for attempt in range(2):
            headers = {
                "Cookie": "; ".join(f"{k}={v}" for k, v in self.cookies.items()),
            }
            if method != "GET":
                headers["Origin"] = self.origin
            answer = send(self.url, method, path, data=data, form=form, headers=headers)
            if answer.status == 401 and attempt == 0:
                self.log_in()
                continue
            if answer.status not in expect:
                raise Refused(
                    method, path, answer.status, answer.body.decode(errors="replace")
                )
            return answer
        raise AssertionError("unreachable")

    def get(self, path: str, **kwargs: Any) -> Any:
        return self.request("GET", path, **kwargs).json()

    def post(self, path: str, data: Any = None, **kwargs: Any) -> Any:
        return self.request("POST", path, data, **kwargs).json()

    def put(self, path: str, data: Any = None, **kwargs: Any) -> Any:
        return self.request("PUT", path, data, **kwargs).json()


@dataclass
class Key:
    """A machine or a worker of Dev flow's, or a source of the notification
    service's, calling with its key."""

    url: str
    key: str

    def post(
        self, path: str, data: Any, expect: tuple[int, ...] = (200, 201, 204)
    ) -> Any:
        return self.request("POST", path, data, expect)

    def put(
        self, path: str, data: Any, expect: tuple[int, ...] = (200, 201, 204)
    ) -> Any:
        return self.request("PUT", path, data, expect)

    def request(
        self, method: str, path: str, data: Any, expect: tuple[int, ...]
    ) -> Any:
        answer = send(
            self.url,
            method,
            path,
            data=data,
            headers={"Authorization": f"Bearer {self.key}"} if self.key else {},
        )
        if answer.status not in expect:
            raise Refused(
                method, path, answer.status, answer.body.decode(errors="replace")
            )
        return answer.json()
