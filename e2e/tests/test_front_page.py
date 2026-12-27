"""Home, composed by the core from every feature's display data: what needs
the person from Dev flow, "Needs you", and the review beside it, "Review".
See "What a feature exposes for the front page" in
Core/docs/core-architecture.md."""

import re
from collections.abc import Callable
from datetime import UTC, datetime, timedelta

import pytest
from playwright.sync_api import Locator, Page, expect

from conftest import capture, link_github, register_and_log_in
from devflow_worlds import (
    INSTALLATION,
    NAME,
    OWNER,
    REPOSITORY,
    add_activity,
    add_pull_request,
    one_repository,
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

    page.goto("/")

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
    page.goto("/")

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
    page.goto("/")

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

    page.goto("/")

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
    page.goto("/")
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
    page.goto("/")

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
    page.goto("/")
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
