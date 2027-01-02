"""Notifications: what Dev flow told the made up account, sent with Dev flow's
own key, as Dev flow sends them, then some of them marked read as the account,
as opening one does. See "What it holds" in demo/README.md."""

import sys
import time
from typing import Any

from seeding.client import Key, Refused, Session

# How long the seed waits for the notification service's loop to send what it
# was given; it looks at once when something is accepted, and every 5 seconds.
SENT_WITHIN_SECONDS = 30


def _path(template: str, projects: dict[str, str]) -> str:
    """A path of data/notifications.json with each {project} its id here."""
    path = template
    for name, project_id in projects.items():
        path = path.replace("{" + name + "}", project_id)
    if "{" in path:
        raise ValueError(f"{template} names a project the copy does not have")
    return path


def _listed(session: Session) -> dict[str, dict[str, Any]]:
    """The account's list, by title and path, the first page, which holds
    every one the seed sends."""
    page = session.get("/notifications/api/notifications")
    return {(n["title"], n["path"]): n for n in page["notifications"]}


def fill_notifications(session: Session, data: dict, key: str | None) -> None:
    """Dev flow's groups and its notifications to the account, each sent once:
    its id is the same on every run, so a second run sends nothing new. Those
    marked read in the data are then read."""
    if not key:
        print(
            "demo/seed: no DEMO_NOTIFICATIONS_KEY, so no notifications",
            file=sys.stderr,
        )
        return
    source = Key(session.url, key)
    account = session.get("/notifications/api/whoami")["account_id"]
    listed_projects = session.get("/devflow/api/projects")
    if isinstance(listed_projects, dict):
        listed_projects = listed_projects["projects"]
    projects = {p["name"]: p["id"] for p in listed_projects}

    source.put("/notifications/api/source/groups", data["source"], expect=(204,))
    wanted = []
    for one in data["notifications"]:
        path = _path(one["path"], projects)
        source.post(
            "/notifications/api/source/notifications",
            {
                "id": one["id"],
                "group": one["group"],
                "to": account,
                "title": one["title"],
                "body": one["body"],
                "path": path,
            },
            expect=(202,),
        )
        wanted.append((one, (one["title"], path)))

    deadline = time.monotonic() + SENT_WITHIN_SECONDS
    listed = _listed(session)
    while any(shown not in listed for _, shown in wanted):
        if time.monotonic() > deadline:
            missing = [one["id"] for one, shown in wanted if shown not in listed]
            raise Refused(
                "GET",
                "/notifications/api/notifications",
                200,
                f"not sent within {SENT_WITHIN_SECONDS} s: {', '.join(missing)}",
            )
        time.sleep(0.5)
        listed = _listed(session)

    for one, shown in wanted:
        if one["read"]:
            session.post(f"/notifications/api/notifications/{listed[shown]['id']}/read")
