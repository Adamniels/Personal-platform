"""Dev flow, filled from data/devflow.json through its own routes as the made
up account: the fake code host's world staged with `PUT /devflow/api/fake/world`,
GitHub linked through the fake's sign in, each project connected, and its
cards and features carried to their states by the fake worker, as the end to
end tests do, see "Staging a world" in devflow/README.md. Then the made up
machines enrol and the workers say hello, with the machine's and the
worker's keys as the machine program and a worker would, and one worker takes
the card being built; `keepalive.py` keeps them heard from after the seed.

Every step checks what it was answered, so a change to Dev flow that moves a
card elsewhere fails the seed, saying where, rather than filling a copy with
something else."""

import base64
import json
import urllib.parse
from datetime import datetime, timedelta
from typing import Any

from seeding.client import Key, Session

INSTALLATION = 1
# The project.json each made up repository has on its default branch.
PROJECT_FILE = {"version": 1, "check": "npm ci && npm test", "start": "", "url": ""}
APP_LOGIN = "devflow-fake[bot]"
# The recipe each has, so its workers are built from it.
RECIPE = (
    "ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\n"
    "RUN apt-get update && apt-get install -y --no-install-recommends nodejs npm\n"
)
# The machine the fake worker runs on, one per account.
FAKE_MACHINE = "devflow-fake-machine"
# The made up machine program's version, before it hears the release.
PROGRAM_VERSION = "seed-0000000"


class Unexpected(Exception):
    """Dev flow did something else than the seed carries a card through."""


def _when(now: datetime, days_ago: float) -> str:
    return (now - timedelta(days=days_ago)).isoformat(timespec="seconds")


class DevFlow:
    def __init__(self, session: Session, data: dict[str, Any], now: datetime) -> None:
        self.s = session
        self.data = data
        self.now = now
        self.owner = data["user"]["login"]

    # --- The fake code host's world ---------------------------------------------------------

    def world(self) -> dict[str, Any]:
        return self.s.get("/devflow/api/fake/world")

    def stage(self, world: dict[str, Any]) -> None:
        self.s.request("PUT", "/devflow/api/fake/world", world, expect=(204,))

    def repo(self, world: dict[str, Any], repository_id: int) -> dict[str, Any]:
        for each in world["installations"][0]["repositories"]:
            if each["id"] == repository_id:
                return each
        raise Unexpected(f"the world holds no repository {repository_id}")

    def first_world(self) -> None:
        """One installation holding both repositories, each with its
        project.json and no issue yet."""
        files = [
            {
                "path": path,
                "branch": "main",
                "content": base64.b64encode(text.encode()).decode(),
            }
            for path, text in (
                (".devflow/project.json", json.dumps(PROJECT_FILE)),
                (".devflow/Dockerfile", RECIPE),
            )
        ]
        repositories = []
        for project in self.data["projects"]:
            repository = project["repository"]
            repositories.append(
                {
                    "id": repository["id"],
                    "owner": repository["owner"],
                    "name": repository["name"],
                    "pull_requests": [],
                    "conversations": [],
                    "commits": [],
                    "files": files,
                    "issues": [
                        self.issue(repository, issue)
                        for issue in self.issues_of(project)
                    ],
                }
            )
        self.stage(
            {
                "user": self.data["user"],
                "installations": [
                    {
                        "id": INSTALLATION,
                        "account": self.owner,
                        "repositories": repositories,
                    }
                ],
            }
        )

    def issues_of(self, project: dict[str, Any]) -> list[dict[str, Any]]:
        """Every issue of the project, none labelled for Dev flow yet: the
        label is put on each feature and card in its turn, so they are handed
        out in the order the seed carries them. All are there from the start,
        since a pull request the app opens takes the next number."""
        issues: list[dict[str, Any]] = []
        for feature in project["features"]:
            cards, steps = feature["cards"], feature.get("steps", [])
            issues.append(
                {
                    **feature,
                    "sub_issues": [c["number"] for c in cards]
                    + [s["number"] for s in steps],
                    "days_ago": 9,
                }
            )
            issues += [{**c, "days_ago": 9} for c in cards]
            issues += [{**s, "labels": ["owner-task"], "days_ago": 9} for s in steps]
        issues += [{**c, "days_ago": 5} for c in project["own"]]
        issues += [
            {**s, "labels": ["owner-task"], "days_ago": 2} for s in project["steps"]
        ]
        return issues

    def issue(
        self, repository: dict[str, Any], issue: dict[str, Any]
    ) -> dict[str, Any]:
        made = {
            "number": issue["number"],
            "title": issue["title"],
            "author": self.owner,
            "labels": issue.get("labels", []),
            "body": issue.get("body") or f"{issue['title']}.",
            "url": f"https://github.com/{repository['owner']}/"
            f"{repository['name']}/issues/{issue['number']}",
            "created_at": _when(self.now, issue["days_ago"]),
            "open": True,
            "blocked_by": [],
            "edits": [],
        }
        if "sub_issues" in issue:
            made["sub_issues"] = [
                {"number": n, "repository": None} for n in issue["sub_issues"]
            ]
        return made

    def label(self, repository: dict[str, Any], number: int) -> None:
        """Puts the label that picks it on the issue, as the owner does."""
        world = self.world()
        for issue in self.repo(world, repository["id"])["issues"]:
            if issue["number"] == number:
                issue["labels"] = [*issue["labels"], "devflow"]
        self.stage(world)

    def green(self, repository: dict[str, Any], commit: str) -> None:
        """CI passed on the commit, as GitHub would hold it."""
        world = self.world()
        repo = self.repo(world, repository["id"])
        repo["commits"] = [c for c in repo["commits"] if c["id"] != commit] + [
            {
                "id": commit,
                "statuses": [],
                "check_runs": [
                    {
                        "name": "ci-ok",
                        "status": "completed",
                        "conclusion": "success",
                        "app": "github-actions",
                    }
                ],
            }
        ]
        self.stage(world)

    # --- The account ------------------------------------------------------------------------

    def link_github(self) -> None:
        """Links GitHub through the fake's sign in page, as a person does."""
        started = self.s.post("/devflow/api/github/link")
        address = urllib.parse.urlsplit(started["authorize_url"])
        query = dict(urllib.parse.parse_qsl(address.query))
        answer = self.s.request(
            "POST",
            address.path,
            form={
                "redirect_uri": query["redirect_uri"],
                "state": query["state"],
                "code_challenge": query["code_challenge"],
                "decision": "authorize",
            },
            expect=(303,),
        )
        back = urllib.parse.urlsplit(answer.headers["Location"])
        linked = self.s.request("GET", f"{back.path}?{back.query}", expect=(303,))
        if "link=failed" in linked.headers.get("Location", ""):
            raise Unexpected("linking the fake GitHub failed")

    def connect(self, repository: dict[str, Any]) -> str:
        made = self.s.post(
            "/devflow/api/projects",
            {"installation_id": INSTALLATION, "repository_id": repository["id"]},
        )
        return made["id"]

    def settings(self, project: str, **changes: Any) -> None:
        current = self.s.get(f"/devflow/api/projects/{project}/settings")
        self.s.put(
            f"/devflow/api/projects/{project}/settings",
            {
                **current,
                "trusted_logins": [e["login"] for e in current["trusted_logins"]],
                **changes,
            },
        )

    def refresh(self, project: str) -> None:
        self.s.request(
            "POST", f"/devflow/api/projects/{project}/refresh", expect=(204,)
        )

    # --- The fake worker --------------------------------------------------------------------

    def run(self, project: str, result: dict[str, Any] | None, **extra: Any) -> Any:
        body: dict[str, Any] = {"project_id": project, **extra}
        if result is not None:
            body["result"] = result
        return self.s.request(
            "POST", "/devflow/api/fake/worker/run", body, expect=(200, 204)
        ).json()

    def expect(self, ran: Any, kind: str, number: int | None) -> Any:
        if (
            not ran
            or ran["kind"] != kind
            or (number is not None and ran["card"] != number)
        ):
            raise Unexpected(
                f"the fake worker was handed {ran and ran['kind']} of "
                f"{ran and ran['card']}, not {kind} of {number}"
            )
        return ran

    @staticmethod
    def succeeded(
        report: dict[str, Any], check: bool, tokens: int = 6113
    ) -> dict[str, Any]:
        return {
            "outcome": "succeeded",
            "report": report,
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests: 48 passed"} if check else None,
            "auth_method": "oauth_token",
            "usage": {
                "usage": {"input_tokens": 52, "output_tokens": tokens},
                "num_turns": 31,
            },
            "duration_ms": 412000,
            "stderr": "",
        }

    @staticmethod
    def report(card: dict[str, Any]) -> dict[str, Any]:
        decisions = []
        if "decision" in card:
            decisions.append({**card["decision"], "for_owner": True})
        return {
            "outcome": "done",
            "stopped_reason": "",
            "summary": card["summary"],
            "tasks": [{"text": card["title"], "done": True}],
            "decisions": decisions,
            "tests": [{"what": "npm test", "result": "passed"}],
            "pages": [],
            "pictures": [],
            "installed": [],
            "follow_ups": [],
            "replies": [],
            "handover": card["summary"],
        }

    @staticmethod
    def approve(summary: str) -> dict[str, Any]:
        return {
            "verdict": "approve",
            "summary": summary,
            "findings": [],
            "for_owner": [],
        }

    def read(self, project: str, number: int, cards: list[int]) -> None:
        self.refresh(project)
        reading = {
            "cards": [
                {"number": n, "outcome": "ready", "questions": [], "missing": []}
                for n in cards
            ],
            "touches": "src/: the pages and the code the cards change.",
        }
        self.expect(
            self.run(project, self.succeeded(reading, False, 900)), "read", number
        )

    def build_and_land(
        self,
        project: str,
        repository: dict[str, Any],
        card: dict[str, Any],
        last_of_feature: bool = False,
    ) -> None:
        """The fake worker builds the card with a passing check, CI passes on
        its commit and the reviewer approves, so Dev flow merges it itself."""
        built = self.expect(
            self.run(project, self.succeeded(self.report(card), True)),
            "build",
            card["number"],
        )
        if last_of_feature:
            # Main moves on while the last card is built, so the feature's end
            # brings it in, as it does on GitHub.
            self.s.post(
                "/devflow/api/fake/push",
                {
                    "repository": repository["id"],
                    "branch": "main",
                    "message": "Update the dependencies",
                },
            )
        self.refresh(project)
        self.green(repository, built["head_commit"])
        self.expect(
            self.run(
                project, self.succeeded(self.approve(card["summary"]), False, 840)
            ),
            "review",
            card["number"],
        )
        self.refresh(project)

    def feature(
        self, project: str, repository: dict[str, Any], feature: dict[str, Any]
    ) -> None:
        cards = feature["cards"]
        self.label(repository, feature["number"])
        self.read(project, feature["number"], [c["number"] for c in cards])
        if feature["state"] == "building":
            # The first card lands; the next is the one a worker takes.
            self.build_and_land(project, repository, cards[0])
            return
        for at, card in enumerate(cards):
            self.build_and_land(project, repository, card, at == len(cards) - 1)
        # The whole feature's review approves its head, CI passes there, and
        # the next minute finds it ready.
        reviewed = self.expect(
            self.run(
                project,
                self.succeeded(
                    self.approve(
                        f"{feature['title']}: every card is in and the branch "
                        "passes its check."
                    ),
                    False,
                    2100,
                ),
            ),
            "feature_review",
            None,
        )
        self.green(repository, reviewed["head_commit"])
        self.run(project, None, keep_running=True)
        if feature["state"] == "merged":
            path = f"/devflow/api/projects/{project}/features/{feature['number']}/merge"
            offer = self.s.get(path)
            self.s.request(
                "POST", path, {"head_commit": offer["head_commit"]}, expect=(204,)
            )
            self.refresh(project)

    def own(
        self, project: str, repository: dict[str, Any], card: dict[str, Any]
    ) -> None:
        state = card["state"]
        if state == "backlog":
            return
        self.label(repository, card["number"])
        self.read(project, card["number"], [card["number"]])
        if state == "merged":
            self.build_and_land(project, repository, card)
            return
        # Stopped: it failed in the card twice, so it waits for the owner.
        for _ in range(2):
            self.expect(
                self.run(
                    project,
                    {
                        "outcome": "failed",
                        "report": None,
                        "failure": {"reason": card["failure"], "in_card": True},
                        "check": None,
                        "auth_method": "oauth_token",
                        "usage": {"usage": {"input_tokens": 40, "output_tokens": 9200}},
                        "duration_ms": 1800000,
                        "stderr": "",
                    },
                    leave_no_commit=True,
                ),
                "build",
                card["number"],
            )

    # --- The whole ---------------------------------------------------------------------------

    def filled(self) -> bool:
        listed = self.s.get("/devflow/api/projects")
        projects = listed["projects"] if isinstance(listed, dict) else listed
        return bool(projects)

    def fill(self) -> dict[str, Any]:
        """Everything, and what the keep-alive needs to keep it heard from."""
        self.s.put("/devflow/api/time-zone", {"time_zone": self.data["time_zone"]})
        self.first_world()
        self.link_github()
        self.s.put("/devflow/api/claude-login", {"token": self.data["claude_token"]})
        ids = {}
        for project in self.data["projects"]:
            ids[project["repository"]["name"]] = self.connect(project["repository"])
        for project in self.data["projects"]:
            pid = ids[project["repository"]["name"]]
            repository = project["repository"]
            # Approved cards merge by themselves, so a feature's cards land.
            self.settings(pid, waits_for_owner="never")
            features = sorted(
                project["features"],
                key=lambda f: ["merged", "ready", "building"].index(f["state"]),
            )
            # What lands on the default branch first, the ready feature's end
            # last of all, so nothing moves main on under it after its review.
            for card in project["own"]:
                self.own(pid, repository, card)
            for feature in features:
                self.feature(pid, repository, feature)
            self.refresh(pid)
            self.s.request(
                "POST",
                "/devflow/api/fake/usage-history",
                {
                    "project_id": pid,
                    "days": [
                        {"days_ago": d, "tokens": t} for d, t in project["usage_days"]
                    ],
                },
                expect=(204,),
            )
        return self.machines(ids)

    def machines(self, ids: dict[str, str]) -> dict[str, Any]:
        """The made up machines enrolled and placed, each slot's worker saying
        hello, and the working one holding the card being built."""
        url = self.s.url
        machines = {}
        for machine in self.data["machines"]:
            code = self.s.post("/devflow/api/machines/enrollment")["code"]
            enrolled = Key(url, "").post(
                "/devflow/api/machine/enroll",
                {
                    "code": code,
                    "name": machine["name"],
                    "os": machine["os"],
                    "arch": machine["arch"],
                },
            )
            key = Key(url, enrolled["key"])
            hello = machine_hello(machine, PROGRAM_VERSION)
            # Said again on the release Dev flow answers, so it reads up to date.
            release = key.post("/devflow/api/machine/hello", hello)["release"]
            hello = machine_hello(machine, release)
            key.post("/devflow/api/machine/hello", hello)
            machines[machine["name"]] = {
                "id": enrolled["machine_id"],
                "key": enrolled["key"],
                "hello": hello,
                "slots": [],
            }
        for project in self.data["projects"]:
            pid = ids[project["repository"]["name"]]
            self.s.put(
                f"/devflow/api/projects/{pid}/placements",
                [
                    {
                        "machine_id": machines[project["machine"]]["id"],
                        "workers": len(project["workers"]),
                    }
                ],
            )
        workers = []
        for project in self.data["projects"]:
            pid = ids[project["repository"]["name"]]
            machine = machines[project["machine"]]
            key = Key(url, machine["key"])
            answer = key.post(
                "/devflow/api/machine/sync", {"listed": True, "containers": []}
            )
            slots = sorted(
                (
                    s
                    for s in answer["slots"]
                    if s["wanted"] and s["project_id"] == pid and s["kind"] == "worker"
                ),
                key=lambda s: s["number"],
            )
            if len(slots) != len(project["workers"]):
                raise Unexpected(
                    f"{project['repository']['name']} has slots {slots} of {answer}"
                )
            for slot, worker in zip(slots, project["workers"], strict=True):
                made = key.post(f"/devflow/api/machine/slots/{slot['id']}/key", {})
                machine["slots"].append(
                    {
                        "slot_id": slot["id"],
                        "recipe_version": slot["recipe_version"],
                        "base_image": answer["base_image"],
                    }
                )
                workers.append(
                    {
                        "key": made["key"],
                        "hello": {
                            "worker_id": worker["id"],
                            "name": worker["name"],
                            # One on an older recipe, which its machine rebuilds,
                            # so it is on hold.
                            "recipe_version": "0" * 40
                            if worker["does"] == "rebuilds"
                            else slot["recipe_version"],
                            "base_image": answer["base_image"],
                        },
                        "does": worker["does"],
                        "project": pid,
                    }
                )
        # The fake worker's machine did the seeding; the made up ones are the
        # account's machines from now on.
        for listed in self.s.get("/devflow/api/machines"):
            if listed["name"] == FAKE_MACHINE:
                self.s.request(
                    "DELETE", f"/devflow/api/machines/{listed['id']}", expect=(204,)
                )
        state = {"url": url, "machines": list(machines.values()), "workers": workers}
        for machine in state["machines"]:
            sync(machine, url)
        for worker in workers:
            Key(url, worker["key"]).post("/devflow/api/worker/hello", worker["hello"])
            if worker["does"] != "works":
                continue
            self.refresh(worker["project"])
            job = Key(url, worker["key"]).post(
                "/devflow/api/worker/jobs/next",
                {"worker_id": worker["hello"]["worker_id"]},
                expect=(200,),
            )
            building = next(
                c["number"]
                for p in self.data["projects"]
                for f in p["features"]
                if f["state"] == "building"
                for c in f["cards"][1:2]
            )
            if (job["card"] or {}).get("number") != building:
                raise Unexpected(f"the working worker was handed {job['card']}")
            worker["job"] = job["job_id"]
            worker["seq"] = 0
        state["log"] = self.data["working_log"]
        return state


def machine_hello(machine: dict[str, Any], version: str) -> dict[str, Any]:
    return {
        "name": machine["name"],
        "os": machine["os"],
        "arch": machine["arch"],
        "program_version": version,
        "docker": "running",
        "docker_memory_bytes": machine["memory_gb"] * 1024**3,
    }


def sync(machine: dict[str, Any], url: str) -> None:
    """The machine's sync, each of its slots' containers running."""
    Key(url, machine["key"]).post(
        "/devflow/api/machine/sync",
        {
            "listed": True,
            "containers": [
                {
                    "slot_id": slot["slot_id"],
                    "state": "running",
                    "recipe_version": slot["recipe_version"],
                    "base_image": slot["base_image"],
                }
                for slot in machine["slots"]
            ],
            "slots": [
                {"slot_id": slot["slot_id"], "state": "running", "problem": None}
                for slot in machine["slots"]
            ],
        },
    )


def fill_devflow(
    session: Session, data: dict[str, Any], now: datetime
) -> dict[str, Any] | None:
    """Dev flow's part, or nothing when the account has a project already. What
    the keep-alive needs, or None when nothing was made."""
    devflow = DevFlow(session, data, now)
    if devflow.filled():
        return None
    return devflow.fill()
