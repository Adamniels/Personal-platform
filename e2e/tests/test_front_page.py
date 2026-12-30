"""Home, composed by the core from every feature's display data: what needs
the person from Dev flow, "Needs you", and the review beside it, "Review".
See "What a feature exposes for the front page" in
Core/docs/core-architecture.md."""

import re
from collections.abc import Callable
from datetime import UTC, datetime, timedelta
from zoneinfo import ZoneInfo

import pytest
from playwright.sync_api import Locator, Page, expect
from test_devflow import _axe_violations, _reviewed_feature, _verdict

from conftest import (
    SCREENSHOTS,
    capture,
    link_github,
    open_home,
    register_and_log_in,
    registered,
)
from devflow_worlds import (
    INSTALLATION,
    NAME,
    OWNER,
    REPOSITORY,
    add_activity,
    add_file,
    add_issue,
    add_pull_request,
    one_repository,
    repository,
    with_setup,
)


def review(page: Page, method: str, path: str, body: dict) -> dict:
    """Calls review's API from the page, as its own page does, so the
    session's cookie and the platform's origin go with it."""
    status, answer = page.evaluate(
        """async ([method, path, body]) => {
            const response = await fetch(`/review/api${path}`, {
                method,
                credentials: "same-origin",
                headers: {"content-type": "application/json"},
                body: JSON.stringify(body),
            });
            return [response.status, await response.json()];
        }""",
        [method, path, body],
    )
    assert status in (200, 201), answer
    return answer


def add_card(page: Page, deck: str, front: str) -> str:
    topics = [{"slug": "home", "name": "Home"}]
    card = {"deck_id": deck, "front": front, "back": "Back", "topics": topics}
    return review(page, "POST", "/cards", card)["id"]


def add_deck(page: Page, name: str) -> str:
    return review(page, "POST", "/decks", {"name": name})["id"]


def review_card(page: Page) -> Locator:
    return page.get_by_role("article").filter(
        has=page.get_by_role("heading", name="Review", level=2)
    )


def needs_card(page: Page) -> Locator:
    return page.get_by_role("article").filter(
        has=page.get_by_role("heading", name="Needs you", level=2)
    )


def lede(page: Page) -> Locator:
    return page.locator("main > p.lede")


def no_sideways_scroll(page: Page) -> None:
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]


def test_the_home_page_shows_what_is_due_in_review(
    page: Page, invite_code: str, viewport: str, base_url: str
):
    """Review comes to the owner: Home, the first thing seen after logging
    in, says how many cards are due, beside what needs him."""
    register_and_log_in(page, invite_code, base_url)
    compilers = add_deck(page, "Compilers")
    databases = add_deck(page, "Databases")
    # A new card is due at once.
    add_card(page, compilers, "What does an LL(1) parser look ahead at?")
    add_card(page, compilers, "What does an LR parser build?")
    add_card(page, databases, "What does MVCC keep per row?")

    open_home(page)

    card = review_card(page)
    expect(card).to_have_count(1)
    expect(card.locator(".key-fact")).to_have_text("3 due now")
    # The list of decks has gone from Home.
    expect(card.get_by_role("listitem")).to_have_count(0)
    expect(card.get_by_text("Compilers")).to_have_count(0)
    expect(page.get_by_text("could not be reached")).to_have_count(0)
    no_sideways_scroll(page)
    capture(page, "home-review-due")

    card.get_by_role("link", name="Start review").click()
    expect(page).to_have_url(re.compile(r"/review$"))


def test_the_home_page_says_when_nothing_is_due_in_review(
    page: Page, invite_code: str, viewport: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    open_home(page)

    # With no cards at all, Start review is there, disabled.
    card = review_card(page)
    expect(card.locator(".key-fact")).to_have_text("Nothing due")
    expect(card.get_by_text("No cards yet")).to_be_visible()
    expect(card.get_by_role("button", name="Start review")).to_be_disabled()
    expect(card.get_by_role("link")).to_have_count(0)

    # A card graded Good comes back in minutes, so nothing is due until then.
    deck = add_deck(page, "Databases")
    graded = add_card(page, deck, "What does MVCC keep per row?")
    review(page, "POST", f"/cards/{graded}/grades", {"rating": 3, "version": 1})
    open_home(page)

    card = review_card(page)
    expect(card.locator(".key-fact")).to_have_text("Nothing due")
    expect(card.get_by_text(re.compile(r"^Next in \d+ minutes?$"))).to_be_visible()
    expect(card.get_by_role("button", name="Start review")).to_be_disabled()
    expect(card.get_by_role("link", name="Start review")).to_have_count(0)
    capture(page, "home-review-nothing")


def connect_and_read(page: Page, base_url: str, world: dict, devflow_world) -> str:
    """Stages `world` in Dev flow's fake, links GitHub, connects the world's
    repository and reads it now, as the Projects tab and its refresh do,
    through the page's own session. Answers the project's id."""
    devflow_world(world)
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
    """Reads the project now, as its refresh does."""
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()


def stop(page: Page, base_url: str, project: str, devflow_world) -> None:
    """Something Dev flow did not put there lands on main, and the project
    stops: one thing that needs the owner."""
    staged = page.request.get("/devflow/api/fake/world").json()
    add_activity(staged, 1, after="ab12cd34" + "0" * 32, at="2026-11-15T10:00:00+00:00")
    devflow_world(staged)
    read(page, base_url, project)


def test_home_leads_to_an_item_and_to_the_whole_list(
    page: Page, invite_code: str, viewport: str, base_url: str, devflow_world
):
    """Home starts with what needs the owner: the item by name, a link to its
    page under Needs you, and a link to the whole list."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    # The retired runner's pull request waits for nobody now.
    add_pull_request(world, 304, title="The vault", labels=["owner-merge"])
    project = connect_and_read(page, base_url, world, devflow_world)
    stop(page, base_url, project, devflow_world)

    open_home(page)

    expect(page.get_by_role("heading", name="Home", level=1)).to_be_visible()
    expect(lede(page)).to_have_text("1 thing needs you.")
    card = needs_card(page)
    expect(card).to_have_count(1)
    expect(card).to_have_class(re.compile(r"\bneeds-you\b"))
    rows = card.get_by_role("listitem")
    expect(rows).to_have_count(1)
    item = rows.get_by_role("link")
    expect(item).to_have_attribute("href", f"/devflow?item=stopped/{project}")
    expect(item.locator(".title")).to_have_text(f"{OWNER}/{NAME}")
    expect(item.locator(".what")).to_have_text(
        "Something landed that Dev flow did not put there"
    )
    expect(item.locator(".word")).to_have_text("Stopped")
    # The row: its title in the interface font at 500, what and where under it
    # in secondary text, and the word on the right, the whole row at least
    # 56px high.
    look = item.evaluate(
        """row => {
            const style = part => getComputedStyle(row.querySelector(part));
            const box = part => row.querySelector(part).getBoundingClientRect();
            return {
                height: row.getBoundingClientRect().height,
                title: style(".title").fontWeight,
                what: style(".what").color,
                secondary: getComputedStyle(row.closest("article").querySelector("header h2")).color,
                wordRight: box(".word").right > box(".title").right,
            };
        }"""
    )
    assert look["height"] >= 56, look
    assert look["title"] == "500", look
    assert look["what"] == look["secondary"], look
    assert look["wordRight"], look
    expect(card.get_by_text("Everything is done")).to_have_count(0)
    # Review beside it, and nothing could not be reached.
    expect(review_card(page)).to_have_count(1)
    expect(page.get_by_text("could not be reached")).to_have_count(0)
    # Needs you is the wide one, beside Review on desktop and above it on a
    # phone.
    needs_box = card.bounding_box()
    review_box = review_card(page).bounding_box()
    if viewport == "desktop":
        assert needs_box["width"] > review_box["width"] * 1.5
        assert abs(needs_box["y"] - review_box["y"]) <= 1
    else:
        assert needs_box["y"] + needs_box["height"] <= review_box["y"]
    no_sideways_scroll(page)
    capture(page, "home-needs-you")

    # The row opens the item's own page.
    item.click()
    expect(page).to_have_url(f"{base_url}/devflow?item=stopped/{project}")
    expect(
        page.get_by_role("heading", name=re.compile("Something landed on"), level=1)
    ).to_be_visible()

    # And the whole list is one press away.
    open_home(page)
    needs_card(page).get_by_role("link", name="Open the whole list").click()
    expect(page).to_have_url(f"{base_url}/devflow")


def test_home_says_when_nothing_needs_you(
    page: Page, invite_code: str, viewport: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)

    # With no project, Needs you says so and where to connect one.
    card = needs_card(page)
    expect(card.get_by_text("No project connected yet", exact=False)).to_be_visible()
    expect(card.get_by_role("link", name="Connect a repository")).to_have_attribute(
        "href", "/devflow/projects"
    )

    # Connected and read, with a pull request the retired runner left for him:
    # nothing is his turn.
    world = one_repository()
    add_pull_request(world, 306, labels=["owner-merge"])
    connect_and_read(page, base_url, world, devflow_world)
    open_home(page)

    expect(lede(page)).to_have_text("Nothing needs you right now.")
    card = needs_card(page)
    expect(
        card.get_by_text(
            "Everything is done. New things show up here and as a number in the menu."
        )
    ).to_be_visible()
    expect(card).not_to_have_class(re.compile(r"\bneeds-you\b"))
    expect(card.get_by_role("listitem")).to_have_count(0)
    expect(card.get_by_role("link")).to_have_count(0)
    expect(card.get_by_text("Not updated for a while")).to_have_count(0)
    no_sideways_scroll(page)
    capture(page, "home-nothing")


def come_back(page: Page) -> None:
    """The person leaves Home's tab and comes back to it: the page is hidden,
    then visible again, as the browser says it when a tab is switched."""
    page.evaluate(
        """() => {
            for (const state of ["hidden", "visible"]) {
                Object.defineProperty(document, "visibilityState",
                    {value: state, configurable: true});
                document.dispatchEvent(new Event("visibilitychange"));
            }
        }"""
    )


def test_home_is_read_again_when_the_person_comes_back(
    page: Page, invite_code: str, base_url: str
):
    """Home is drawn on the server, so /assets/home.js loads it anew when the
    person comes back to it more than a minute after it was drawn, and never
    while they look at it."""
    register_and_log_in(page, invite_code, base_url)
    page.clock.install()
    open_home(page)
    expect(review_card(page).locator(".key-fact")).to_have_text("Nothing due")
    page.evaluate("window.drawnBefore = true")

    # Something comes due while the person is away.
    add_card(page, add_deck(page, "Databases"), "What does MVCC keep per row?")

    # Back within a minute: the page stays as it was drawn.
    page.clock.fast_forward("00:30")
    come_back(page)
    page.wait_for_timeout(500)
    assert page.evaluate("window.drawnBefore === true")
    expect(review_card(page).locator(".key-fact")).to_have_text("Nothing due")

    # Nor does it move while they look at it, however long.
    page.clock.fast_forward("05:00")
    page.wait_for_timeout(500)
    assert page.evaluate("window.drawnBefore === true")

    # Back after more than a minute: Home is read again.
    with page.expect_navigation():
        come_back(page)
    expect(review_card(page).locator(".key-fact")).to_have_text("1 due now")
    assert page.evaluate("window.drawnBefore === undefined")


# The backup line. On the dev stack CORE_BACKUP_STATUS_FILE is unset, as on
# the laptop and in CI; the hosted copy sets it and mounts the backup job's
# status. See "The backup line on the front page" in
# Core/docs/core-architecture.md.

UTC_TITLE = re.compile(r"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} UTC$")


def status_dot(line: Locator) -> dict:
    """The width and colour of the line's ::before, the status dot."""
    return line.evaluate(
        """element => {
            const dot = getComputedStyle(element, "::before");
            return {content: dot.content, width: dot.width, colour: dot.backgroundColor};
        }"""
    )


@pytest.mark.dev_stack_only(
    reason="the hosted copy sets CORE_BACKUP_STATUS_FILE, so its home page has the line"
)
def test_the_home_page_says_nothing_about_backups_without_the_setting(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)

    expect(page.locator(".backup")).to_have_count(0)
    expect(page.get_by_text(re.compile("backup", re.IGNORECASE))).to_have_count(0)


@pytest.mark.hosted_only
# Both read the one backup status file, which the second replaces.
@pytest.mark.serial
def test_home_leaves_a_backup_that_is_fine_to_settings(
    page: Page, invite_code: str, viewport: str, base_url: str
):
    """check.sh runs `backup now` before the suite, so the real status file
    holds a success from minutes ago: Home says nothing of it, and Settings
    says it."""
    register_and_log_in(page, invite_code, base_url)
    expect(page.get_by_role("heading", name="Home", level=1)).to_be_visible()
    expect(page.locator("main p.backup")).to_have_count(0)

    page.goto("/settings")
    line = page.locator("main p.backup")
    expect(line).to_have_count(1)
    expect(line).to_have_text(
        re.compile(r"^Last backup (just now|\d+ (minute|hour)s? ago)$")
    )
    expect(line).not_to_have_class(re.compile(r"\battention\b"))
    expect(line.locator("time")).to_have_attribute("title", UTC_TITLE)
    assert status_dot(line)["content"] == "none"
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]

    capture(page, "settings-backup-fine")


@pytest.mark.hosted_only
# Both read the one backup status file, which the second replaces.
@pytest.mark.serial
def test_the_home_page_warns_when_the_backup_is_stale(
    page: Page,
    invite_code: str,
    viewport: str,
    base_url: str,
    backup_status: Callable[[dict], None],
):
    two_days_ago = (datetime.now(UTC) - timedelta(days=2)).replace(microsecond=0)
    stamp = two_days_ago.strftime("%Y-%m-%dT%H:%M:%SZ")
    backup_status(
        {
            "last_attempt_at": stamp,
            "last_attempt_ok": True,
            "last_success_at": stamp,
            "last_error": None,
        }
    )
    register_and_log_in(page, invite_code, base_url)

    line = page.locator("main p.backup")
    expect(line).to_have_class(re.compile(r"\battention\b"))
    expect(line).to_have_text("Last backup 2 days ago, none since")
    expect(line.locator("time")).to_have_attribute(
        "title", two_days_ago.strftime("%Y-%m-%d %H:%M:%S UTC")
    )
    # A dot and words, never colour alone: the 6px dot in the line's own
    # amber.
    dot = status_dot(line)
    assert dot["width"] == "6px", dot
    assert dot["colour"] == line.evaluate("element => getComputedStyle(element).color")
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]

    capture(page, "home-backup-stale")


CLAUDE_TOKEN = "sk-ant-oat01-ZTJlLXRlc3RzLW9ubHktbm90LWEtcmVhbC10b2tlbg_AAAAAA"
RECIPE = b"ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get update\n"
WORKING_CARD = "Show the habits list"


def workers_card(page: Page) -> Locator:
    return page.get_by_role("article", name="Workers", exact=True)


def worker_box(page: Page, project: str) -> Locator:
    return workers_card(page).get_by_role("region", name=project, exact=True)


def _repository(name: str, number: int, recipe: bool = False) -> dict:
    """A repository of its own with a setup, as with_setup stages one, and
    with a recipe when `recipe`."""
    world = one_repository(name=name)
    with_setup(world)
    if recipe:
        add_file(world, ".devflow/Dockerfile", RECIPE)
    staged = repository(world)
    staged["id"] = number
    return staged


def _connect(page: Page, base_url: str, number: int) -> str:
    connected = page.request.post(
        "/devflow/api/projects",
        data={"installation_id": INSTALLATION, "repository_id": number},
        headers={"Origin": base_url},
    )
    assert connected.status == 201, connected.text()
    project = connected.json()["id"]
    read(page, base_url, project)
    return project


def _not_heard(page: Page, playwright, base_url: str, project: str) -> None:
    """The project is placed on a machine that enrolled and has never started
    its worker: a worker it should have and that was never heard from."""
    code = page.request.post(
        "/devflow/api/machines/enrollment", headers={"Origin": base_url}
    )
    assert code.status == 200, code.text()
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        enrolled = machine.post(
            "/devflow/api/machine/enroll",
            data={
                "code": code.json()["code"],
                "name": "mac-mini",
                "os": "macos",
                "arch": "arm64",
            },
        )
        assert enrolled.status == 200, enrolled.text()
        machine_id = enrolled.json()["machine_id"]
    finally:
        machine.dispose()
    placed = page.request.put(
        f"/devflow/api/projects/{project}/placements",
        data=[{"machine_id": machine_id, "workers": 1}],
        headers={"Origin": base_url},
    )
    assert placed.status == 200, placed.text()


def test_home_shows_the_workers(
    page: Page,
    invite_code: str,
    viewport: str,
    base_url: str,
    devflow_world,
    playwright,
):
    """Home shows every project's workers: one working on a card, one free,
    one paused, and one that was never heard from, a problem's first."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    habits, fodr, plan, mini = (
        _repository("habits", 2001),
        _repository("fodr", 2002),
        _repository("feeding-plan", 2003),
        _repository("hay-analysis", 2004, recipe=True),
    )
    world["installations"][0]["repositories"] = [habits, fodr, plan, mini]
    # habits, first, has a card.
    add_issue(world, 7, WORKING_CARD, labels=["devflow"])
    devflow_world(world)
    page.goto("/devflow/projects")
    link_github(page, base_url)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    ids = {
        number: _connect(page, base_url, number) for number in (2001, 2002, 2003, 2004)
    }

    # habits' worker passes its check and takes its card, and is still at it.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": ids[2001], "result": None, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    # fodr's worker has nothing to take; feeding-plan's is paused.
    registered(page, base_url, ids[2002])
    registered(page, base_url, ids[2003])
    paused = page.request.put(
        f"/devflow/api/projects/{ids[2003]}/paused",
        data={"paused": True},
        headers={"Origin": base_url},
    )
    assert paused.status == 204, paused.text()
    # hay-analysis should have a worker on a machine that never started it.
    _not_heard(page, playwright, base_url, ids[2004])

    open_home(page)
    card = workers_card(page)
    expect(card).to_be_visible()
    expect(card.locator("header .sum")).to_have_text(
        "1 working, 1 free, 1 on hold, 1 with a problem"
    )
    # The problem's project first, then the one working, then the rest.
    expect(card.get_by_role("heading", level=3)).to_have_text(
        ["hay-analysis", "habits", "fodr", "feeding-plan"]
    )

    def row(project: str) -> Locator:
        return worker_box(page, project).get_by_role("listitem")

    expect(row("habits")).to_have_count(1)
    expect(row("habits").locator(".title")).to_have_text(WORKING_CARD)
    expect(row("habits").locator(".line")).to_have_text(re.compile(r"^Reading for "))
    expect(row("habits").locator(".status")).to_have_text("Working")
    expect(row("habits").get_by_role("link")).to_have_attribute(
        "href", "/devflow/running"
    )
    expect(row("fodr").locator(".title")).to_have_text("No cards to take")
    expect(row("fodr").locator(".status")).to_have_text("Free")
    expect(row("feeding-plan").locator(".title")).to_have_text("Paused")
    expect(row("feeding-plan").locator(".line")).to_have_text("Until you continue it")
    expect(row("feeding-plan").locator(".status")).to_have_text("On hold")
    expect(row("hay-analysis").locator(".title")).to_have_text("Not heard from yet")
    expect(row("hay-analysis").locator(".status")).to_have_text("Problem")
    # Each box names its project, links its board and says its cards next.
    name = worker_box(page, "habits").get_by_role("link", name="habits", exact=True)
    expect(name).to_have_attribute("href", f"/devflow/projects/{ids[2001]}")
    expect(worker_box(page, "fodr").locator(".next")).to_have_text("No cards next")
    # The colours: running, idle and failed, never amber.
    look = card.evaluate(
        """card => {
            const fill = selector => getComputedStyle(card.querySelector(selector)).backgroundColor;
            const token = name => {
                const probe = document.createElement("span");
                probe.style.background = `var(${name})`;
                document.body.append(probe);
                const colour = getComputedStyle(probe).backgroundColor;
                probe.remove();
                return colour;
            };
            return {
                working: fill(".status.running"), info: token("--info-soft"),
                idle: fill(".status.idle"), surface: token("--surface-3"),
                problem: fill(".status.failed"), danger: token("--danger-soft"),
                amber: token("--accent-soft"),
                border: getComputedStyle(card).borderColor, accent: token("--accent-border"),
            };
        }"""
    )
    assert look["working"] == look["info"], look
    assert look["idle"] == look["surface"], look
    assert look["problem"] == look["danger"], look
    assert look["amber"] not in (look["working"], look["idle"], look["problem"]), look
    no_sideways_scroll(page)
    page.evaluate("window.scrollTo(0, 0)")
    _capture_tall(page, "home-workers", viewport)

    # The working row leads to Running now.
    row("habits").get_by_role("link").click()
    expect(page).to_have_url(f"{base_url}/devflow/running")


def test_home_shows_one_project_with_a_free_worker(
    page: Page, invite_code: str, viewport: str, base_url: str, devflow_world
):
    """With one project and its one worker free, Home says so plainly."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    with_setup(world)
    project = connect_and_read(page, base_url, world, devflow_world)
    registered(page, base_url, project)

    open_home(page)
    card = workers_card(page)
    expect(card.locator("header .sum")).to_have_text("1 free")
    rows = worker_box(page, NAME).get_by_role("listitem")
    expect(rows).to_have_count(1)
    expect(rows.locator(".title")).to_have_text("No cards to take")
    expect(rows.locator(".status")).to_have_text("Free")
    expect(card.get_by_role("link", name="All projects")).to_have_attribute(
        "href", "/devflow/projects"
    )
    no_sideways_scroll(page)
    capture(page, "home-workers-one")


@pytest.mark.dev_stack_only(
    reason="the hosted copy keeps the 500 ms deadline and has no fake to hold Dev flow"
)
def test_home_waits_for_a_slow_feature_on_the_test_stack(
    page: Page, invite_code: str, viewport: str, base_url: str, devflow_world
):
    """Dev flow answering Home about a second late still shows its tile on
    the stack the browser tests start, whose core waits 3000 ms for each
    feature rather than the product's 500, so a busy machine does not hide
    what these tests look at. Opened once, without open_home's tries, so
    the one late answer is the one shown."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    with_setup(world)
    project = connect_and_read(page, base_url, world, devflow_world)
    registered(page, base_url, project)
    held = page.request.put(
        "/devflow/api/fake/display-delay",
        data={"ms": 1000},
        headers={"Origin": base_url},
    )
    assert held.status == 204, held.text()

    started = datetime.now(UTC)
    page.goto("/")
    # The page came after the hold, so Dev flow's answer was the late one.
    assert datetime.now(UTC) - started >= timedelta(seconds=1)
    expect(workers_card(page)).to_be_visible()
    expect(workers_card(page).locator("header .sum")).to_have_text("1 free")
    expect(page.get_by_text("could not be reached")).to_have_count(0)


def test_home_leaves_the_workers_out_with_no_project(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    open_home(page)
    expect(page.get_by_role("heading", name="Home", level=1)).to_be_visible()
    expect(workers_card(page)).to_have_count(0)


def _capture_tall(page: Page, name: str, viewport: str) -> None:
    """A full page picture, as capture takes it, with the window as tall as
    the page, so the phone's fixed tab bar is at its foot in the picture
    rather than over a project's workers."""
    size = page.viewport_size
    assert size is not None
    tall = page.evaluate("() => document.documentElement.scrollHeight")
    page.set_viewport_size(
        {"width": size["width"], "height": max(size["height"], tall)}
    )
    SCREENSHOTS.mkdir(exist_ok=True)
    page.screenshot(path=str(SCREENSHOTS / f"{name}-{viewport}.png"), full_page=True)
    page.set_viewport_size(size)


FEATURE_CARDS = ("Settings is a page", "A menu with names", "The phone gets the menu")


def _token(page: Page, name: str) -> str:
    """The colour a design token resolves to, as the browser computes it."""
    return page.evaluate(
        """name => {
            const probe = document.createElement("span");
            probe.style.background = `var(${name})`;
            document.body.append(probe);
            const colour = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return colour;
        }""",
        name,
    )


def test_home_as_a_whole(
    page: Page, invite_code: str, viewport: str, base_url: str, devflow_world
):
    """Home with everything on it: what needs me, Review, the workers, and
    last what happened since yesterday beside the week's cards done. It
    passes the accessibility check in both themes, and scrolls nowhere
    sideways on a phone."""
    register_and_log_in(page, invite_code, base_url)
    # A feature of three cards, each landed in its branch, its whole review
    # approving it, and then merged into main by me.
    project, _pull, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve"), titles=FEATURE_CARDS
    )
    merged = page.request.post(
        f"/devflow/api/projects/{project}/features/60/merge",
        data={"head_commit": head},
        headers={"Origin": base_url},
    )
    assert merged.ok, merged.text()
    read(page, base_url, project)

    open_home(page)
    expect(page.get_by_role("heading", name="Home", level=1)).to_be_visible()
    expect(workers_card(page)).to_be_visible()

    # Since yesterday: newest first, each its time today and what happened,
    # leading to the feature's page.
    recent = page.get_by_role("article", name="Since yesterday", exact=True)
    lines = recent.get_by_role("listitem")
    expect(lines.locator(".line")).to_have_text(
        [
            "The feature's branch is in main",
            "The feature's branch was approved",
            "3 cards were merged in The feature's branch",
        ]
    )
    expect(lines.locator("time")).to_have_text([re.compile(r"^\d\d:\d\d$")] * 3)
    for at in range(3):
        expect(lines.nth(at).get_by_role("link")).to_have_attribute(
            "href", f"/devflow/projects/{project}/features/60"
        )

    # The week: its finding as its heading, seven bars, today last, each its
    # number over it and its day under it, and both in words.
    week = page.get_by_role("article", name="3 cards done in 7 days", exact=True)
    bars = week.get_by_role("listitem")
    expect(bars).to_have_count(7)
    expect(bars.locator(".number")).to_have_text(["0"] * 6 + ["3"])
    today = datetime.now(UTC).astimezone(ZoneInfo("Europe/Stockholm"))
    expect(bars.last.locator(".day")).to_have_text(today.strftime("%a")[:2])
    expect(bars.last.locator(".said")).to_have_text(
        re.compile(rf"^{today.strftime('%A')} \d+ \w+, 3 cards$")
    )
    # The bars in secondary text, never amber; today's the tallest, a day
    # with none a line.
    look = bars.evaluate_all(
        """bars => bars.map(bar => {
            const drawn = bar.querySelector(".bar");
            return {colour: getComputedStyle(drawn).backgroundColor,
                    height: drawn.getBoundingClientRect().height};
        })"""
    )
    assert {each["colour"] for each in look} == {_token(page, "--text-2")}, look
    assert look[-1]["height"] > look[0]["height"] > 0, look

    # The two side by side as the last row on desktop, stacked on a phone.
    recent_box = recent.bounding_box()
    week_box = week.bounding_box()
    workers_box = workers_card(page).bounding_box()
    assert recent_box["y"] >= workers_box["y"] + workers_box["height"]
    if viewport == "desktop":
        assert abs(recent_box["y"] - week_box["y"]) <= 1
        assert recent_box["x"] < week_box["x"]
    else:
        assert recent_box["y"] + recent_box["height"] <= week_box["y"]
    no_sideways_scroll(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    assert _axe_violations(page) == []
    page.evaluate("window.scrollTo(0, 0)")
    _capture_tall(page, "home", viewport)

    # And in the dark.
    page.evaluate("localStorage.setItem('platform-theme', 'dark')")
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", "dark")
    expect(week).to_be_visible()
    no_sideways_scroll(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    assert _axe_violations(page) == []
    _capture_tall(page, "home-dark", viewport)

    # A line opens its page.
    lines.first.get_by_role("link").click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/features/60")
