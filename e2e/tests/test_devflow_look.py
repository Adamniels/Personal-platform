"""Dev flow's pages in the platform's look: the page marked in the menu, the page
header, the item as a card and the rows inside it as inset rows, the
screenshots' row, the Projects tab, a project's page with its cards first, a
project setting up, and the three look checks of look.py.
See "The pages" in devflow/README.md.

Colours and sizes are compared with the token as the page resolves it, as
test_review_look.py does, so no value is written here but those DESIGN.md
gives in pixels: an inset row's padding and the 1px borders."""

import json
import re
from datetime import UTC, datetime, timedelta
from itertools import pairwise

import pytest
from playwright.sync_api import Locator, Page, expect

from conftest import (
    VIEWPORTS,
    WIDE,
    capture,
    expect_menu_drawn,
    go_to_page,
    link_github,
    register_and_log_in,
    registered,
)
from devflow_worlds import (
    CHECK,
    INSTALLATION,
    REPOSITORY,
    add_activity,
    add_file,
    add_issue,
    check_run,
    one_repository,
    repository,
    with_setup,
)
from look import (
    assert_active_is_inverted,
    assert_headings_are_capitals,
    assert_nothing_scrolls_sideways,
)

THEMES = ["light", "dark"]
STORAGE_KEY = "platform-theme"
SLICE = 272
OWNER_LOGIN = "octo-owner"
LATER = "2026-11-15T10:00:00+00:00"

RESOLVE = """([token, property]) => {
    const probe = document.createElement("div");
    probe.style.setProperty(property, `var(${token})`);
    document.body.append(probe);
    const value = getComputedStyle(probe).getPropertyValue(property);
    probe.remove();
    return value;
}"""

STYLE = """element => {
    const style = getComputedStyle(element);
    return {
        listStyle: style.listStyleType,
        minHeight: style.minHeight,
        background: style.backgroundColor,
        color: style.color,
        fontSize: style.fontSize,
        lineHeight: style.lineHeight,
        boxShadow: style.boxShadow,
        borderColors: [style.borderTopColor, style.borderRightColor,
                       style.borderBottomColor, style.borderLeftColor],
        borderWidths: [style.borderTopWidth, style.borderRightWidth,
                       style.borderBottomWidth, style.borderLeftWidth],
        radii: [style.borderTopLeftRadius, style.borderTopRightRadius,
                style.borderBottomRightRadius, style.borderBottomLeftRadius],
        padding: [style.paddingTop, style.paddingRight,
                  style.paddingBottom, style.paddingLeft],
    };
}"""


def resolve(page: Page, token: str, prop: str) -> str:
    return page.evaluate(RESOLVE, [token, prop])


def px(page: Page, token: str) -> float:
    """A size token in pixels, as the page resolves it."""
    return float(resolve(page, token, "width").removesuffix("px"))


def style(locator: Locator) -> dict:
    return locator.evaluate(STYLE)


STOPPED = "Something landed on main that Dev flow did not put there"


def stop(page: Page, base_url: str, devflow_world, project: str) -> None:
    """Something Dev flow did not put there lands on main, so the project stops
    and waits for the owner, as test_devflow.py stages it."""
    staged = page.request.get("/devflow/api/fake/world").json()
    add_activity(staged, 1, after="ab12cd34" + "0" * 32, at=LATER)
    devflow_world(staged)
    read(page, base_url, project)


CARD = 21
CARD_TITLE = "Add the empty state"


def fake_job(page: Page, base_url: str, project: str, kind: str, report: dict, **extra):
    """The fake worker takes the project's next job, which must be of `kind`,
    and ends it with `report`, as test_devflow.py's fakes do."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": report,
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {"num_turns": 4},
                "duration_ms": 41000,
                "stderr": "",
                **extra,
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    assert ran.json()["kind"] == kind, ran.text()


def build_a_card(page: Page, base_url: str, devflow_world, project: str) -> None:
    """A card the owner labelled lands in the connected project, Dev flow reads
    and builds it, its developer marking two decisions for the owner, and the
    reviewer approves it, so it waits for the owner under Pull requests
    waiting, as test_devflow.py's _built_card stages one."""
    staged = page.request.get("/devflow/api/fake/world").json()
    add_issue(staged, CARD, CARD_TITLE, labels=["devflow"])
    add_file(
        staged,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    devflow_world(staged)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    read(page, base_url, project)
    fake_job(
        page,
        base_url,
        project,
        "read",
        {
            "cards": [
                {"number": CARD, "outcome": "ready", "questions": [], "missing": []}
            ],
            "touches": "web/src/list.tsx: the habits list the card changes.",
        },
    )
    decision = {"alternative": "Only on habits", "why": "The lists look the same"}
    fake_job(
        page,
        base_url,
        project,
        "build",
        {
            "outcome": "done",
            "stopped_reason": "",
            "summary": "Added the empty state to the habits list.",
            "tasks": [{"text": "Add the empty state", "done": True}],
            "decisions": [
                {
                    "question": "Should every list say when it is empty?",
                    "chosen": "Show it on every list",
                    "for_owner": True,
                    **decision,
                },
                {
                    "question": "Should the empty list say so in words?",
                    "chosen": "A plain sentence",
                    "for_owner": True,
                    **decision,
                },
                {
                    "question": "Should the empty list show a picture?",
                    "chosen": "No picture",
                    "for_owner": False,
                    **decision,
                },
            ],
            "tests": [{"what": "list.test.tsx", "result": "passed"}],
            "pages": [],
            "pictures": [],
            "installed": [],
            "follow_ups": [],
            "replies": [],
            "handover": "The empty state is in list.tsx.",
        },
        check={"exit_code": 0, "output": "Tests: 12 passed"},
    )
    # CI passed on the head the build pushed, so the approved card comes to
    # the owner with its Merge rather than staying Dev flow's to check.
    staged = page.request.get("/devflow/api/fake/world").json()
    heads = [pull["head_commit"] for pull in repository(staged)["pull_requests"]]
    repository(staged)["commits"] = [
        each for each in repository(staged)["commits"] if each["id"] not in heads
    ] + [
        {"id": head, "statuses": [], "check_runs": [check_run("test")]}
        for head in heads
    ]
    devflow_world(staged)
    fake_job(
        page,
        base_url,
        project,
        "review",
        {
            "verdict": "approve",
            "summary": "The empty state is there and tested.",
            "findings": [],
            "for_owner": [],
        },
    )


def connect_and_read(page: Page, base_url: str) -> str:
    """Links GitHub, connects the staged repository and reads it now. Answers
    the project's id."""
    page.goto("/devflow/projects")
    link_github(page, base_url)
    connected = page.request.post(
        "/devflow/api/projects",
        data={"installation_id": INSTALLATION, "repository_id": REPOSITORY},
        headers={"Origin": base_url},
    )
    assert connected.status == 201, connected.text()
    project = connected.json()["id"]
    read(page, base_url, project)
    return project


def read(page: Page, base_url: str, project: str) -> None:
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()


def open_devflow(page: Page, invite_code: str, base_url: str) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow")
    expect(page.get_by_role("heading", level=1)).to_have_text("Needs you")
    # The fake's banner comes with its own read, GET /devflow/api/status, and
    # moves the page down when it answers: wait for it, so what is measured
    # is the settled page.
    expect(page.get_by_text("Fake GitHub. Nothing here is real.")).to_be_visible()


def assert_inset_rows(page: Page, entries: Locator, count: int, where: str) -> None:
    """Each row an inset row of "Inset list row" in section 4 of DESIGN.md,
    --inset-gap apart with no line between them."""
    expect(entries).to_have_count(count)
    fill = resolve(page, "--surface-2", "background-color")
    radius = resolve(page, "--radius-md", "border-top-left-radius")
    row_h = resolve(page, "--row-h", "min-height")
    for row in entries.all():
        look = style(row)
        assert look["background"] == fill, where
        assert look["radii"] == [radius] * 4, where
        assert look["padding"] == ["8px", "12px", "8px", "12px"], where
        assert look["minHeight"] == row_h, where
        assert look["borderWidths"] == ["0px"] * 4, where
        assert look["listStyle"] == "none", where
    gap = px(page, "--inset-gap")
    boxes = [row.bounding_box() for row in entries.all()]
    for above, below in pairwise(boxes):
        between = below["y"] - (above["y"] + above["height"])
        assert abs(between - gap) < 0.5, f"{where}: {between}px between rows"


def test_the_page_names_itself_and_the_menu_marks_it(
    page: Page, invite_code: str, base_url: str
):
    open_devflow(page, invite_code, base_url)
    nav = page.locator("platform-nav")
    # The title says where the page is, and the menu marks it: no crumb.
    expect(page.get_by_role("heading", level=1)).to_have_text("Needs you")
    expect(nav).to_have_attribute("section", "/devflow")

    # Going to another page from the menu moves the mark with it, without a
    # reload: the mark set on the window survives.
    page.evaluate("window.notReloaded = true")
    go_to_page(page, "Projects")
    expect(page).to_have_url(f"{base_url}/devflow/projects")
    expect(nav).to_have_attribute("section", "/devflow/projects")
    go_to_page(page, "Needs you")
    expect(nav).to_have_attribute("section", "/devflow")
    assert page.evaluate("window.notReloaded === true")
    assert nav.get_attribute("crumb") is None


def test_the_page_header_follows_the_layout(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_devflow(page, invite_code, base_url)
    # The page's own name in the heading font at the page size, no line under
    # it and no tabs.
    title = page.get_by_role("heading", level=1)
    look = style(title)
    assert look["fontSize"] == resolve(page, "--text-display-size", "font-size")
    expect(
        page.get_by_text("What your agents built, and what waits for you.")
    ).to_have_count(0)
    expect(page.get_by_role("tablist")).to_have_count(0)

    # The banner above the header, and the content --space-4 under it.
    header = page.locator("main > header")
    banner = page.get_by_text("Fake GitHub. Nothing here is real.")
    header_box = header.bounding_box()
    banner_box = banner.bounding_box()
    assert banner_box["y"] + banner_box["height"] <= header_box["y"], (
        banner_box,
        header_box,
    )
    content_box = page.locator("main > header + *").bounding_box()
    gap = content_box["y"] - (header_box["y"] + header_box["height"])
    assert abs(gap - px(page, "--space-4")) < 0.5, gap


def choose(page: Page, title: str) -> Locator:
    """Opens the item titled `title` from the list, as the owner does, and
    answers its card, alone on its own page."""
    if not page.get_by_role("navigation", name="The queue").is_visible():
        page.goto("/devflow")
    row = page.get_by_role("navigation", name="The queue").get_by_role(
        "link", name=re.compile(re.escape(title))
    )
    row.click()
    expect(page.get_by_role("navigation", name="The queue")).to_have_count(0)
    item = page.get_by_role("article", name=title)
    expect(item).to_be_visible()
    return item


def test_an_item_follows_the_card_rule(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    project = connect_and_read(page, base_url)
    build_a_card(page, base_url, devflow_world, project)
    stop(page, base_url, devflow_world, project)

    page.goto("/devflow")

    surface = resolve(page, "--surface", "background-color")
    radius = resolve(page, "--radius-lg", "border-top-left-radius")
    pad = resolve(page, "--card-pad", "padding-top")
    accent = resolve(page, "--accent-border", "border-top-color")
    border = resolve(page, "--border", "border-top-color")

    # The list is a card of its own, its rows plain, with no item beside it.
    queue = page.get_by_role("navigation", name="The queue")
    look = style(queue)
    assert look["background"] == surface
    assert look["borderWidths"] == ["1px"] * 4
    assert look["borderColors"] == [border] * 4
    assert look["radii"] == [radius] * 4
    assert look["boxShadow"] == "none"
    expect(page.get_by_role("article")).to_have_count(0)
    for row in queue.get_by_role("link").all():
        look = style(row)
        assert look["background"] == "rgba(0, 0, 0, 0)"
        assert look["borderWidths"] == ["1px"] * 4

    # A card waiting for the owner is outlined in the accent; a stopped
    # project keeps the plain --border. Each is alone on its page.
    for name, outline in ((CARD_TITLE, accent), (STOPPED, border)):
        item = choose(page, name)
        look = style(item)
        assert look["background"] == surface, name
        assert look["borderWidths"] == ["1px"] * 4, name
        assert look["radii"] == [radius] * 4, name
        assert look["padding"] == [pad] * 4, name
        assert look["borderColors"] == [outline] * 4, name
        assert look["boxShadow"] == "none", name
        expect(page.get_by_role("article")).to_have_count(1)


def test_rows_inside_an_item_are_inset_rows(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    project = connect_and_read(page, base_url)
    build_a_card(page, base_url, devflow_world, project)

    page.goto("/devflow")

    card = choose(page, CARD_TITLE)
    decided = card.get_by_role("list", name="The agent decided")
    assert_inset_rows(page, decided.locator(":scope > li"), 2, "the decisions")


# The Projects tab's world: fodr, set up and running, and Personal-platform,
# connected and nothing more. The shape of a setup token, never a real one.
CLAUDE_TOKEN = "sk-ant-oat01-ZTJlLXRlc3RzLW9ubHktbm90LWEtcmVhbC10b2tlbg_AAAAAA"
FODR = 1002


def two_repositories() -> dict:
    """fodr, with a recipe and a card on its own, and Personal-platform, empty,
    on the one installation."""
    world = one_repository(name="fodr")
    fodr = world["installations"][0]["repositories"][0]
    fodr["id"] = FODR
    add_issue(world, 21, "Check the hay analysis units", labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps(
            {"version": 1, "check": "npm test", "start": "", "url": ""}
        ).encode(),
    )
    world["installations"][0]["repositories"].append(repository(one_repository()))
    return world


def fake_run(page: Page, base_url: str, project: str, result: dict, **extra) -> dict:
    """The fake worker takes the project's next job and ends it with `result`."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "result": result, **extra},
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    return ran.json()


def stage_two_projects(page: Page, base_url: str, devflow_world) -> None:
    """Connects both of two_repositories(). fodr is checked, so registered, by
    the fake worker, which says hello as it does; its card is read as too thin,
    so it needs me; and a feature of two cards is labelled after, so they wait
    for their reading. Personal-platform has no worker."""
    devflow_world(two_repositories())
    page.goto("/devflow/projects")
    link_github(page, base_url)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    ids = {}
    for repository_id in (FODR, REPOSITORY):
        connected = page.request.post(
            "/devflow/api/projects",
            data={"installation_id": INSTALLATION, "repository_id": repository_id},
            headers={"Origin": base_url},
        )
        assert connected.status == 201, connected.text()
        ids[repository_id] = connected.json()["id"]
    fodr = ids[FODR]
    read(page, base_url, fodr)
    checked = fake_run(
        page,
        base_url,
        fodr,
        {
            "outcome": "succeeded",
            "report": None,
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests  1 passed"},
            "auth_method": None,
            "usage": {},
            "duration_ms": 61000,
            "stderr": "",
        },
        for_check=True,
    )
    assert checked["kind"] == "check", checked
    read(page, base_url, fodr)
    reading = fake_run(
        page,
        base_url,
        fodr,
        {
            "outcome": "succeeded",
            "report": {
                "cards": [
                    {
                        "number": 21,
                        "outcome": "too_thin",
                        "questions": [],
                        "missing": ["Which units the analysis is in"],
                    }
                ],
                "touches": "web/src/hay.tsx: the analysis the card checks.",
            },
            "failure": None,
            "check": None,
            "auth_method": "oauth_token",
            "usage": {"num_turns": 4},
            "duration_ms": 41000,
            "stderr": "",
        },
    )
    assert reading["kind"] == "read", reading
    world = page.request.get("/devflow/api/fake/world").json()
    add_issue(
        world, 40, "Export the feeding plan", labels=["devflow"], sub_issues=[41, 42]
    )
    add_issue(world, 41, "Write the plan as a file")
    add_issue(world, 42, "Offer the file on the plan's page")
    devflow_world(world)
    read(page, base_url, fodr)


def test_the_projects_tab_follows_the_look(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    page.goto("/devflow/projects")
    connections = page.get_by_role("region", name="Connections")
    github = connections.get_by_role("article", name="GitHub")
    login = connections.get_by_role("article", name="Claude login")
    key = connections.get_by_role("article", name="Anthropic API key")
    border = resolve(page, "--border", "border-top-color")
    accent = resolve(page, "--accent-border", "border-top-color")
    surface = resolve(page, "--surface", "background-color")

    # Not linked: the state in words, on a plain item, one line 64px high on a
    # wide desktop, where the room beside the menu holds GitHub's line; on
    # phone its status and action take a line of their own.
    expect(github.get_by_text("Not linked", exact=True)).to_be_visible()
    assert style(github)["borderColors"] == [border] * 4
    if viewport == "desktop":
        page.set_viewport_size(WIDE)
    for item in (github, login, key):
        look = style(item)
        assert look["background"] == surface, look
        assert look["boxShadow"] == "none", look
        if viewport == "desktop":
            assert round(item.bounding_box()["height"]) == 64
    if viewport == "desktop":
        page.set_viewport_size(VIEWPORTS["desktop"])

    stage_two_projects(page, base_url, devflow_world)
    page.goto("/devflow/projects")

    # Linked, and the login given: each its state in words, on a plain item.
    expect(github.get_by_text("linked as @octo-owner")).to_be_visible()
    expect(login.get_by_text("Given", exact=True)).to_be_visible()
    for item in (github, login):
        assert style(item)["borderColors"] == [border] * 4
        if viewport == "desktop":
            assert round(item.bounding_box()["height"]) == 64

    # Connections, then the heading with Connect a repository, then the cards.
    projects = page.get_by_role("region", name="Projects")
    heading = projects.get_by_role("heading", name="Projects", level=2)
    connect = projects.get_by_role("button", name="Connect a repository")
    fodr = projects.get_by_role("article", name="Adamniels/fodr")
    platform = projects.get_by_role("article", name="Adamniels/Personal-platform")
    expect(fodr).to_be_visible()
    expect(platform).to_be_visible()
    tops = [each.bounding_box()["y"] for each in (connections, heading, fodr, platform)]
    assert tops == sorted(tops), tops
    assert (
        connections.bounding_box()["y"] + connections.bounding_box()["height"]
        <= heading.bounding_box()["y"]
    )
    assert connect.bounding_box()["y"] < fodr.bounding_box()["y"]
    # Connect a repository is the view's one primary: the one amber button.
    fill = resolve(page, "--accent", "background-color")
    amber = [
        button.inner_text()
        for button in page.get_by_role("button").all()
        if button.is_visible() and style(button)["background"] == fill
    ]
    assert amber == ["Connect a repository"], amber

    # fodr needs me: the accent outline, its count in thin numerals, a tick a
    # card with the one that needs me in --accent, and its inset rows.
    assert style(fodr)["borderColors"] == [accent] * 4
    count = fodr.get_by_text("1", exact=True)
    weight = count.evaluate("e => getComputedStyle(e).fontWeight")
    assert weight == "300", weight
    assert count.evaluate("e => getComputedStyle(e).fontSize") == resolve(
        page, "--text-num-l-size", "font-size"
    )
    ticks = fodr.get_by_role("img", name="1 of 3 cards needs you")
    colours = ticks.locator(":scope > *").evaluate_all(
        "ticks => ticks.map(t => getComputedStyle(t).backgroundColor)"
    )
    assert colours == [
        resolve(page, "--accent", "background-color"),
        resolve(page, "--text-2", "background-color"),
        resolve(page, "--text-2", "background-color"),
    ], colours
    assert_inset_rows(page, fodr.get_by_role("listitem"), 3, "fodr's rows")
    expect(fodr.get_by_role("listitem").nth(0)).to_contain_text("Building")
    expect(fodr.get_by_role("listitem").nth(1)).to_contain_text(
        "Export the feeding plan"
    )
    expect(fodr.get_by_role("listitem").nth(2)).to_contain_text("Worker")

    # Personal-platform cannot run yet: a Needs you banner and its one action,
    # in place of the count and the ticks.
    assert style(platform)["borderColors"] == [accent] * 4
    expect(platform.get_by_text("No worker yet, so no card can run.")).to_be_visible()
    expect(platform.get_by_role("img")).to_have_count(0)
    expect(platform.get_by_role("link", name="Set up a worker")).to_be_visible()

    # On phone the cards stack, and each Connections item is full width.
    if viewport == "phone":
        width = connections.bounding_box()["width"]
        for item in (github, login, key):
            assert abs(item.bounding_box()["width"] - width) < 1
        assert fodr.bounding_box()["x"] == platform.bounding_box()["x"]

    assert_the_look(page, "/devflow/projects with two projects")
    capture(page, "devflow-projects")

    # Expired: the state in words, with the needs you outline and the words
    # "Needs you" for assistive technology, never the colour alone.
    revoked = page.request.post(
        "/devflow/api/fake/revoke-token", headers={"Origin": base_url}
    )
    assert revoked.status == 204, revoked.text()
    assert page.request.get("/devflow/api/github/repositories").status == 409
    page.goto("/devflow/projects")
    expect(github.get_by_text("your link has expired")).to_be_visible()
    expect(github.get_by_text("Needs you")).to_be_attached()
    assert style(github)["borderColors"] == [accent] * 4


def _project_with_a_worker(page: Page, base_url: str, devflow_world) -> str:
    """A feature of three cards and five cards on their own, and, once the
    fake worker has passed the setup's check, a worker; answers the
    project's id, read."""
    world = one_repository()
    add_issue(
        world,
        40,
        "Export the feeding plan",
        labels=["devflow"],
        sub_issues=[41, 42, 43],
    )
    add_issue(world, 41, "Print layout for the plan")
    add_issue(world, 42, "Export the feeding plan as PDF")
    add_issue(world, 43, "Email the plan to the owner")
    for number, title in (
        (50, "Show the plan's date in the header"),
        (51, "Chart colours in dark mode"),
        (52, "Check the hay analysis units"),
        (53, "Translate the plan to English"),
        (54, "Remove the hackathon banner"),
    ):
        add_issue(world, number, title, labels=["devflow"])
    with_setup(world)
    devflow_world(world)
    project = connect_and_read(page, base_url)
    registered(page, base_url, project)
    read(page, base_url, project)
    return project


def _tab(page: Page, name: str) -> Locator:
    """A tab of the project's page, Board, Workers or Settings."""
    return page.get_by_role("tablist", name="Project").get_by_role(
        "tab", name=name, exact=True
    )


def _selected(page: Page, name: str) -> None:
    """The project's page shows its tab `name`, and only it."""
    for each in ("Board", "Workers", "Settings"):
        expect(_tab(page, each)).to_have_attribute(
            "aria-selected", "true" if each == name else "false"
        )
    expect(page.get_by_role("tabpanel", name=name, exact=True)).to_be_visible()


def test_a_project_page_follows_the_look(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _project_with_a_worker(page, base_url, devflow_world)

    # It opens on its board, under the header and its three tabs.
    page.goto(f"/devflow/projects/{project}")
    _selected(page, "Board")
    board = page.get_by_role("region", name="Board", exact=True)
    expect(board.get_by_role("region", name="Feature #40", exact=True)).to_be_visible()
    own = board.get_by_role("region", name="On their own", exact=True)
    expect(own.get_by_role("listitem", include_hidden=True)).to_have_count(5)
    # The feature's three cards, the whole feature and the five on their own,
    # in the header's line; the stat pills are gone.
    expect(page.get_by_text("9 cards: 9 queued.")).to_be_visible()
    expect(page.get_by_role("list", name="Cards by group")).to_have_count(0)
    # Workers and the settings are one press away, not under the board.
    expect(page.get_by_role("article", name="Workers", exact=True)).to_have_count(0)
    expect(page.get_by_role("article", name="When it runs", exact=True)).to_have_count(
        0
    )
    header = page.locator("main > header").first
    tabs = page.get_by_role("tablist", name="Project")
    assert (
        tabs.bounding_box()["y"]
        >= header.bounding_box()["y"] + header.bounding_box()["height"]
    )
    assert board.bounding_box()["y"] > tabs.bounding_box()["y"]
    assert_the_look(page, "a project's board")
    capture(page, "project-board")

    # Workers: the card, each worker's machine and what it does; the header
    # the same.
    _tab(page, "Workers").click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/workers")
    _selected(page, "Workers")
    workers = page.get_by_role("article", name="Workers", exact=True)
    listed = workers.get_by_role("list", name="Workers", exact=True)
    expect(listed.get_by_role("listitem")).to_have_count(1)
    expect(listed.get_by_text(re.compile(r"^On .+, worker \d+$"))).to_be_visible()
    expect(workers.get_by_role("region", name="Where its workers run")).to_be_visible()
    technical = workers.locator("details").first
    expect(technical.locator(":scope > summary")).to_have_text("Technical details")
    expect(technical).not_to_have_attribute("open", "")
    expect(page.get_by_text("9 cards: 9 queued.")).to_be_visible()
    assert_the_look(page, "a project's workers")
    capture(page, "project-workers")

    # Settings: the settings page as it is, under the same header.
    _tab(page, "Settings").click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/settings")
    _selected(page, "Settings")
    expect(page.get_by_role("form", name="Settings")).to_be_visible()
    expect(page.get_by_role("article", name="When it runs", exact=True)).to_be_visible()
    expect(page.get_by_role("heading", level=1)).to_have_text("Personal-platform")
    assert_the_look(page, "a project's settings")
    capture(page, "project-settings")

    # A worker quiet for an hour and two not seen for days beside the running
    # one, as the machine program's rebuilds leave them: the route's own
    # answer with three copies of its worker, seen earlier. No route ages a
    # worker, and the card is the page's alone.
    def with_old_workers(route):
        answer = route.fetch().json()
        running = answer["workers"][0]
        now = datetime.now(UTC)
        for name, ago in (
            ("fodr-quiet", timedelta(hours=1)),
            ("fodr-old-2", timedelta(days=2)),
            ("fodr-old-3", timedelta(days=3)),
        ):
            answer["workers"].append(
                {
                    **running,
                    "id": f"{running['id'][: -len(name)]}{name}",
                    "name": name,
                    "last_seen_at": (now - ago).isoformat(),
                    # Unheard past two minutes, WorkerStates calls it a problem.
                    "doing": {
                        "state": "problem",
                        "reason": "not_heard",
                        "since": (now - ago).isoformat(),
                    },
                }
            )
        route.fulfill(json=answer)

    page.route(f"**/devflow/api/projects/{project}/workers", with_old_workers)
    page.goto(f"/devflow/projects/{project}/workers")
    expect(workers.get_by_text("worker running", exact=True)).to_be_visible()
    expect(listed.get_by_role("listitem")).to_have_count(2)
    expect(listed.get_by_text("Not seen since", exact=False)).to_have_count(1)
    # The old workers are folded in "Technical details", closed.
    technical.locator(":scope > summary").click()
    expect(technical.get_by_role("list", name="Each worker's details")).to_contain_text(
        "fodr-quiet"
    )
    old = technical.locator("details")
    expect(old.locator("summary")).to_have_text("Old workers (2)")
    expect(old).not_to_have_attribute("open", "")
    expect(old.get_by_role("list", name="Old workers")).to_be_hidden()
    assert_the_look(page, "a project's workers with old workers")
    capture(page, "workers-old-folded")
    page.unroute(f"**/devflow/api/projects/{project}/workers")


def test_a_project_is_moved_around_in(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 50, "Show the plan's date in the header", labels=["devflow"])
    with_setup(world)
    devflow_world(world)
    project = connect_and_read(page, base_url)
    registered(page, base_url, project)
    read(page, base_url, project)
    at = f"{base_url}/devflow/projects/{project}"

    # Each tab has its own address, which a reload opens again.
    page.goto(f"/devflow/projects/{project}")
    _selected(page, "Board")
    page.reload()
    _selected(page, "Board")
    for name, address in (("Workers", f"{at}/workers"), ("Settings", f"{at}/settings")):
        _tab(page, name).click()
        expect(page).to_have_url(address)
        _selected(page, name)
        page.reload()
        expect(page).to_have_url(address)
        _selected(page, name)
        # The header is the same on each: the project's name, its path to
        # Projects, Pause and Stop now.
        expect(page.get_by_role("heading", level=1)).to_have_text("Personal-platform")
        expect(page.get_by_role("button", name="Pause", exact=True)).to_be_visible()

    # Back goes to the tab before, and then to the board.
    page.go_back()
    expect(page).to_have_url(f"{at}/workers")
    _selected(page, "Workers")
    page.go_back()
    expect(page).to_have_url(at)
    _selected(page, "Board")


def test_changed_settings_are_not_lost_by_a_tab(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    with_setup(world)
    devflow_world(world)
    project = connect_and_read(page, base_url)
    registered(page, base_url, project)
    settings = f"{base_url}/devflow/projects/{project}/settings"
    page.goto(f"/devflow/projects/{project}/settings")
    field = page.get_by_label("Pick-up label")
    expect(field).to_have_value("devflow")
    field.fill("agent: go")
    asked = page.get_by_role("dialog", name="Leave without saving?")

    # A tab asks first, and Cancel keeps the change.
    _tab(page, "Board").click()
    expect(asked).to_be_visible()
    expect(asked).to_contain_text("1 change to the settings is not saved")
    asked.get_by_role("button", name="Cancel").click()
    expect(asked).to_be_hidden()
    expect(page).to_have_url(settings)
    expect(field).to_have_value("agent: go")

    # So does the path.
    page.get_by_role("navigation", name="Where you are").get_by_role(
        "link", name="Projects"
    ).click()
    expect(asked).to_be_visible()
    asked.get_by_role("button", name="Cancel").click()
    expect(page).to_have_url(settings)

    # And the menu; Leave goes where it pointed, and nothing was saved.
    if viewport == "desktop":
        page.locator("platform-nav .side ul.pages").get_by_role(
            "link", name="Running now", exact=True
        ).click()
    else:
        page.locator("platform-nav").get_by_label("Page", exact=True).select_option(
            label="Running now"
        )
    expect(asked).to_be_visible()
    expect(page).to_have_url(settings)
    asked.get_by_role("button", name="Leave").click()
    expect(page).to_have_url(f"{base_url}/devflow/running")
    saved = page.request.get(f"/devflow/api/projects/{project}/settings").json()
    assert saved["pickup_label"] == "devflow"

    # Saved, a tab goes at once.
    page.goto(f"/devflow/projects/{project}/settings")
    page.get_by_label("Pick-up label").fill("agent: go")
    page.get_by_role("button", name="Save", exact=True).click()
    expect(page.get_by_text("Saved.")).to_be_visible()
    _tab(page, "Board").click()
    expect(asked).to_have_count(0)
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}")


def setup_result(report: dict) -> dict:
    """A setup job's result, or its review's, as its worker sends one:
    `report`, and no check."""
    return {
        "outcome": "succeeded",
        "report": report,
        "failure": None,
        "check": None,
        "auth_method": "oauth_token",
        "usage": {},
        "duration_ms": 61000,
        "stderr": "",
    }


SETUP_REPORT = {
    "summary": "Wrote a recipe with Postgres, and a check that starts it.",
    "proposed": {
        "preset": "guided",
        "why": "Its migrations are worth a look before they merge.",
        "paths": ["migrations/**", ".github/"],
        "check_minutes": 45,
    },
    "variables": [{"name": "STRIPE_TEST_KEY", "why": "The payment tests call Stripe."}],
    "unsettled": [
        {
            "kind": "containers_in_tests",
            "detail": "The integration tests start Redis with Testcontainers.",
        }
    ],
    "decisions": [],
    "replies": [],
    "handover": "The check starts Postgres before the tests.",
}

SETUP_VERDICT = {
    "verdict": "approve",
    "summary": "The recipe installs only Postgres.",
    "findings": [],
    "for_owner": [],
}

CLAUDE_TOKEN = "sk-ant-oat01-ZTJlLXRlc3RzLW9ubHktbm90LWEtcmVhbC10b2tlbg_AAAAAA"


def test_a_project_setting_up_follows_the_look(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A repository with no .devflow/; what its setup run writes is staged on
    # the setup's branch. Its run proposes guided and lists a value, and is
    # approved, leaving the settings for me; I merge it, so two steps are done
    # and the settings step is open.
    world = one_repository()
    add_file(
        world,
        ".devflow/Dockerfile",
        b"ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get update\n",
        branch="devflow/setup",
    )
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch="devflow/setup",
    )
    devflow_world(world)
    project = connect_and_read(page, base_url)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    read(page, base_url, project)
    for report, kind in ((SETUP_REPORT, "setup"), (SETUP_VERDICT, "review")):
        ran = page.request.post(
            "/devflow/api/fake/worker/run",
            data={
                "project_id": project,
                "setup": True,
                "settings_wait": True,
                "result": setup_result(report),
            },
            headers={"Origin": base_url},
        )
        assert ran.status == 200, ran.text()
        assert ran.json()["kind"] == kind

    page.goto(f"/devflow/projects/{project}")
    card = page.get_by_role("article", name="Setting it up", exact=True)
    steps = card.get_by_role("list", name="Setup steps").locator(":scope > li")
    expect(steps).to_have_count(6)
    steps.nth(0).get_by_role("button", name="Merge").click()
    expect(steps.nth(2)).to_have_attribute("aria-current", "step")
    expect(
        page.get_by_text(
            "No card runs until setup is done: 2 of 6 steps, and the next one is yours"
        )
    ).to_be_visible()
    expect(steps.nth(2).get_by_role("region", name="The settings")).to_be_visible()

    # The steps card where the board would be, in the Board tab: no board.
    expect(page.get_by_role("region", name="Board", exact=True)).to_have_count(0)
    expect(
        page.get_by_role("tabpanel", name="Board", exact=True).get_by_role(
            "article", name="Setting it up"
        )
    ).to_be_visible()

    # It needs me: the accent border.
    accent_border = resolve(page, "--accent-border", "border-top-color")
    assert style(card)["borderColors"] == [accent_border] * 4

    # Its step bar: one 8px pill per step, 4px apart; the done ones accent,
    # the current one no fill with an accent border, the rest surface-3.
    bar = card.get_by_role("img", name="2 of 6 steps done")
    pills = bar.locator(":scope > span")
    expect(pills).to_have_count(6)
    accent = resolve(page, "--accent", "background-color")
    surface_3 = resolve(page, "--surface-3", "background-color")
    looks = [style(pill) for pill in pills.all()]
    assert [look["background"] for look in looks] == [
        accent,
        accent,
        "rgba(0, 0, 0, 0)",
        surface_3,
        surface_3,
        surface_3,
    ], looks
    assert looks[2]["borderColors"] == [accent_border] * 4
    boxes = [pill.bounding_box() for pill in pills.all()]
    for box in boxes:
        assert abs(box["height"] - 8) < 0.5, box
    for left, right in pairwise(boxes):
        assert abs(right["x"] - (left["x"] + left["width"]) - 4) < 0.5, boxes

    # Each step's 32px circle: ok-soft when done, accent when current,
    # surface-3 to come.
    fills = {
        "done": resolve(page, "--ok-soft", "background-color"),
        "current": accent,
        "to-come": surface_3,
    }
    for at, state in enumerate(
        ["done", "done", "current", "to-come", "to-come", "to-come"]
    ):
        step = steps.nth(at)
        expect(step).to_have_attribute("data-state", state)
        mark = step.locator(":scope > [aria-hidden='true']").first
        box = mark.bounding_box()
        assert abs(box["width"] - 32) < 0.5 and abs(box["height"] - 32) < 0.5, box
        assert style(mark)["background"] == fills[state], (at, state)

    # One primary on the page: the current step's Accept.
    primaries = [
        button
        for button in page.get_by_role("button").all()
        if button.is_visible() and style(button)["background"] == accent
    ]
    assert [button.inner_text() for button in primaries] == ["Accept"]

    assert_the_look(page, "a project setting up")
    capture(page, "devflow-project-setting-up")

    # On to the check: I accept the settings and give the value its setup
    # listed, and a worker on the recipe takes the check and is still at it.
    steps.nth(2).get_by_role("button", name="Accept").click()
    expect(steps.nth(3)).to_have_attribute("aria-current", "step")
    given = page.request.put(
        f"/devflow/api/projects/{project}/values/STRIPE_TEST_KEY",
        data={"value": "throwaway"},
        headers={"Origin": base_url},
    )
    assert given.status == 204, given.text()
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True, "for_check": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert taken.json()["kind"] == "check"

    # The check step says it runs, on which worker, since when and for how
    # long, the time ticking.
    page.reload()
    check = steps.nth(5)
    expect(check).to_have_attribute("aria-current", "step")
    expect(check.get_by_text("Running", exact=True)).to_be_visible()
    line = check.get_by_text(
        re.compile(r"^Running on devflow-fake-worker since \d{2}:\d{2}, \d+ s$")
    )
    expect(line).to_be_visible()
    before = line.inner_text()
    expect(line).not_to_have_text(before, timeout=3000)
    assert_the_look(page, "a project setting up with its check running")
    capture(page, "setup-check-running")


def test_the_settings_page_follows_the_look(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    project = connect_and_read(page, base_url)
    # Guided, with a second trusted account and a path, and one value.
    headers = {"Origin": base_url}
    current = page.request.get(f"/devflow/api/projects/{project}/settings").json()
    saved = page.request.put(
        f"/devflow/api/projects/{project}/settings",
        data={
            **current,
            "trusted_logins": ["octo-owner", "a-collaborator"],
            "questions": False,
            "waits_for_owner": "sometimes",
            "wait_when_marked": True,
            "wait_when_paths": True,
            "wait_when_decision": True,
            "wait_paths": ["src/calc/**", "migrations/"],
        },
        headers=headers,
    )
    assert saved.status == 200, saved.text()
    given = page.request.put(
        f"/devflow/api/projects/{project}/values/FODR_TEST_SMTP_PASSWORD",
        data={"value": "throwaway"},
        headers=headers,
    )
    assert given.status == 204, given.text()

    page.goto(f"/devflow/projects/{project}/settings")
    form = page.get_by_role("article", name="How much happens alone")
    expect(form.get_by_role("radio", name="Guided")).to_be_checked()
    expect(
        page.get_by_role("list", name="Trusted accounts").get_by_role("listitem")
    ).to_have_count(2)
    expect(
        page.get_by_role("list", name="Values").get_by_text("FODR_TEST_SMTP_PASSWORD")
    ).to_be_visible()
    summary = page.get_by_role("article", name="These settings")
    expect(summary.get_by_text("Guided", exact=True)).to_be_visible()
    # The menu marks Projects, the section the project is under.
    expect(page.locator("platform-nav")).to_have_attribute(
        "section", "/devflow/projects"
    )

    # The selected preset is inverted, as a selected segment is (hard rule
    # 11), on a track like the Tabs'.
    segment = form.locator("label").filter(has=page.get_by_role("radio", name="Guided"))
    assert style(segment)["background"] == resolve(page, "--text", "background-color")

    # The form first; on desktop the side column beside it with its links to
    # the four sections, on phone under it without them, where the Save bar
    # sticks to the bottom.
    main = form.bounding_box()
    side = summary.bounding_box()
    sections_nav = page.get_by_role("navigation", name="Sections")
    bar = page.get_by_role("region", name="Save the settings")
    if viewport == "desktop":
        assert side["x"] >= main["x"] + main["width"], (main, side)
        assert abs(side["y"] - main["y"]) < 1, (main, side)
        expect(sections_nav).to_be_visible()
    else:
        assert side["y"] >= main["y"] + main["height"], (main, side)
        expect(sections_nav).to_be_hidden()
        assert bar.evaluate("el => getComputedStyle(el).position") == "sticky"

    assert_the_look(page, "a project's settings page")
    capture(page, "devflow-settings-page")


def assert_the_look(page: Page, where: str) -> None:
    # The menu has drawn with /api/nav's answer.
    expect_menu_drawn(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
    ):
        try:
            check(page)
        except AssertionError as error:
            raise AssertionError(f"{where}: {error}") from None


@pytest.mark.parametrize("theme", THEMES)
def test_devflow_follows_the_look(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    theme: str,
    devflow_world,
):
    open_devflow(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")

    # Nothing connected yet: the frame alone.
    page.goto("/devflow")
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    expect(page.get_by_text("Connect a repository under Projects")).to_be_visible()
    assert_the_look(page, "/devflow with nothing connected")
    capture(page, f"devflow-shell-{theme}")

    page.goto("/devflow/projects")
    expect(page.get_by_role("button", name="Link GitHub")).to_be_visible()
    assert_the_look(page, "/devflow/projects not linked")
    capture(page, f"devflow-projects-unlinked-{theme}")

    # Connected, with nothing waiting.
    devflow_world(one_repository())
    project = connect_and_read(page, base_url)
    page.goto("/devflow")
    expect(
        page.get_by_text("Your agents have nothing for you to decide.")
    ).to_be_visible()
    assert_the_look(page, "/devflow with nothing waiting")
    capture(page, f"devflow-nothing-waiting-{theme}")

    page.goto("/devflow/projects")
    expect(
        page.get_by_role("region", name="Projects").get_by_text(
            "Adamniels/Personal-platform"
        )
    ).to_be_visible()
    assert_the_look(page, "/devflow/projects linked with a project")
    capture(page, f"devflow-projects-{theme}")

    # A card waits with its decisions, and a stopped project.
    build_a_card(page, base_url, devflow_world, project)
    stop(page, base_url, devflow_world, project)
    page.goto("/devflow")
    queue = page.get_by_role("navigation", name="The queue")
    expect(queue.get_by_role("link")).to_have_count(2)
    assert_the_look(page, "/devflow with a waiting card and a stopped project")
    capture(page, f"devflow-waiting-{theme}")
