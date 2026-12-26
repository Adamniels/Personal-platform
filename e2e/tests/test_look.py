"""Every page of the platform against the look: the checks of look.py on each
page, at desktop and phone width and in both themes, and design/DESIGN.md
describing only what is applied. See "The look checks" in README.md.

The pages are written out below, one entry per page with how it is opened,
so a page added later is added to PAGES by the slice that adds it. The tests
of each page's own look stay beside the page's other tests; these hold the
rules every page shares."""

import re
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path

import pytest
from playwright.sync_api import Locator, Page, expect

from conftest import capture, register_and_log_in
from look import (
    assert_active_is_inverted,
    assert_headings_are_capitals,
    assert_nothing_active_is_amber,
    assert_nothing_scrolls_sideways,
)

THEMES = ["light", "dark"]
STORAGE_KEY = "platform-theme"
DESIGN = Path(__file__).parents[2] / "design"


@dataclass(frozen=True)
class Entry:
    """A page: where it is, whether it needs a logged in account, what shows
    once it has drawn, and the name of its screenshot, if it has one."""

    name: str
    path: str
    signed_in: bool
    drawn: Callable[[Page], Locator]
    shot: str | None = None


def heading(name: str) -> Callable[[Page], Locator]:
    return lambda page: page.get_by_role("heading", name=name, level=1)


def text(words: str) -> Callable[[Page], Locator]:
    return lambda page: page.get_by_text(words, exact=True)


def account(page: Page) -> Locator:
    """The bar's account pill, drawn once the bar has the account."""
    return page.get_by_role("button", name=re.compile("@"))


# Every page of the platform. A page that needs an account is opened as a
# fresh one, with one Review card due, so the front page has a card that
# needs the person and Review's sections are not empty. The states each page
# can be in are checked by its own look test, test_style.py,
# test_memory_look.py, test_review_look.py and test_devflow_look.py.
PAGES = [
    Entry("login", "/login", False, heading("Log in")),
    Entry("register", "/register", False, heading("Create your account")),
    Entry("reset", "/reset", False, heading("Choose a new password")),
    Entry(
        "gallery",
        "/design/gallery/",
        False,
        lambda page: page.get_by_role("region", name="Button"),
        shot="look-gallery",
    ),
    Entry(
        "front page",
        "/",
        True,
        lambda page: page.locator(".card.needs-you"),
        shot="look-front",
    ),
    # Drawn once the theme button from /design/nav.js is in its row.
    Entry(
        "settings",
        "/settings",
        True,
        lambda page: page.get_by_role("main").get_by_role(
            "button", name=re.compile("^(Light|Dark) mode$")
        ),
    ),
    Entry(
        "change password", "/settings/password", True, heading("Change your password")
    ),
    Entry("agent keys", "/settings/agents", True, heading("Agent keys")),
    Entry("log out", "/auth/logout", True, heading("Log out")),
    Entry("canary", "/canary", True, heading("Canary")),
    Entry(
        "memory: profile",
        "/brain",
        True,
        lambda page: page.get_by_role("button", name="Add entry"),
        shot="look-memory",
    ),
    Entry("memory: rules", "/brain/rules", True, text("No rules yet")),
    Entry("memory: knowledge", "/brain/knowledge", True, text("No topics yet")),
    Entry("memory: now", "/brain/now", True, text("Nothing going on yet")),
    Entry(
        "memory: history", "/brain/history", True, text("Nothing in your history yet")
    ),
    Entry(
        "memory: everything",
        "/brain/everything",
        True,
        text("Nothing in your memory yet"),
    ),
    Entry("memory: timeline", "/brain/timeline", True, text("Nothing recorded yet")),
    Entry("memory: ask", "/brain/ask", True, text("Nothing asked yet")),
    Entry(
        "review: study",
        "/review",
        True,
        lambda page: page.get_by_role("link", name="Start everything"),
        shot="look-review",
    ),
    Entry(
        "review: cards",
        "/review/cards",
        True,
        lambda page: page.get_by_role("table", name="Cards"),
    ),
    Entry(
        "review: decks",
        "/review/decks",
        True,
        lambda page: page.get_by_role("list", name="Decks"),
    ),
    Entry(
        "dev flow: waiting for you",
        "/devflow",
        True,
        text("Connect a repository under Projects to see what waits for you."),
        shot="look-devflow",
    ),
    # A fresh account runs nothing; the tab with two busy workers is held to
    # the look in test_devflow.py.
    Entry(
        "dev flow: running now",
        "/devflow/running",
        True,
        text("Your workers are waiting for work."),
    ),
    Entry(
        "dev flow: projects",
        "/devflow/projects",
        True,
        lambda page: page.get_by_role("button", name="Link GitHub"),
    ),
    # A fresh account has used nothing; the tab with a project open on its
    # feature and cards is held to the look in test_devflow.py.
    Entry(
        "dev flow: usage and history",
        "/devflow/usage",
        True,
        text("Nothing used in the last 30 days"),
    ),
    # A fresh account has no machine; the tab with two, one online, is held to
    # the look in test_devflow.py.
    Entry(
        "dev flow: machines",
        "/devflow/machines",
        True,
        text("No machine yet"),
    ),
    # A fresh account has no feature, so its page is opened in the state it
    # shows one it does not have; the page with a feature's cards and decisions
    # is held to the look in test_devflow.py.
    Entry(
        "dev flow: a feature",
        "/devflow/projects/00000000-0000-4000-8000-000000000000/features/1",
        True,
        text("There is no such feature"),
    ),
    # Likewise a project's settings, held to the look with a project's in
    # test_devflow_look.py.
    Entry(
        "dev flow: a project's settings",
        "/devflow/projects/00000000-0000-4000-8000-000000000000/settings",
        True,
        text("There is no such project"),
    ),
]


def add_due_review_card(page: Page, base_url: str) -> None:
    """A deck and a card due now, through Review's API with the page's
    session, as test_style.py adds one."""
    headers = {"Origin": base_url}
    deck = page.request.post(
        "/review/api/decks", data={"name": "Compilers"}, headers=headers
    )
    assert deck.status in (200, 201), deck.text()
    card = page.request.post(
        "/review/api/cards",
        data={
            "deck_id": deck.json()["id"],
            "front": "What does an LR parser build?",
            "back": "A rightmost derivation in reverse",
            "topics": [{"slug": "parsing", "name": "Parsing"}],
        },
        headers=headers,
    )
    assert card.status in (200, 201), card.text()


def open_entry(page: Page, entry: Entry, theme: str) -> None:
    response = page.goto(entry.path)
    assert response is not None and response.status == 200, entry.name
    if entry.path.startswith("/design/gallery/"):
        # The gallery picks its theme with its own control.
        page.get_by_label("Theme").select_option(label=theme.capitalize())
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    expect(entry.drawn(page).first).to_be_visible()
    if entry.signed_in:
        expect(account(page)).to_be_visible()
    page.evaluate("document.fonts.ready.then(() => null)")


def visit_every_page(
    page: Page,
    invite_code: str,
    base_url: str,
    theme: str,
    check: Callable[[Page, Entry], None],
) -> None:
    """Opens each entry of PAGES in `theme`, those without an account first,
    and calls `check` on it once it has drawn."""
    page.goto("/login")
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    for entry in PAGES:
        if not entry.signed_in:
            open_entry(page, entry, theme)
            check(page, entry)

    register_and_log_in(page, invite_code, base_url)
    add_due_review_card(page, base_url)
    for entry in PAGES:
        if entry.signed_in:
            open_entry(page, entry, theme)
            check(page, entry)


def checked(page: Page, entry: Entry, *checks: Callable[[Page], None]) -> None:
    for check in checks:
        try:
            check(page)
        except AssertionError as error:
            raise AssertionError(f"{entry.name} ({entry.path}): {error}") from None


@pytest.mark.parametrize("theme", THEMES)
def test_every_page_follows_the_look(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    def check(page: Page, entry: Entry) -> None:
        checked(
            page,
            entry,
            assert_headings_are_capitals,
            assert_nothing_scrolls_sideways,
            assert_active_is_inverted,
            assert_one_h1,
        )
        if entry.shot:
            capture(page, f"{entry.shot}-{theme}")

    visit_every_page(page, invite_code, base_url, theme, check)


@pytest.mark.parametrize("theme", THEMES)
def test_no_page_marks_what_is_active_with_amber(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    def check(page: Page, entry: Entry) -> None:
        checked(page, entry, assert_nothing_active_is_amber)

    visit_every_page(page, invite_code, base_url, theme, check)


def assert_one_h1(page: Page) -> None:
    """A page has exactly one h1, its own name: "Page header" in section 2 of
    design/DESIGN.md."""
    count = page.locator("h1").count()
    assert count == 1, f"the page has {count} h1s, not one"


def brain(page: Page, base_url: str, path: str, body: dict) -> dict:
    """Adds something to the brain through its API, with the page's session."""
    response = page.request.post(
        f"/brain/api{path}", data=body, headers={"Origin": base_url}
    )
    assert response.status in (200, 201), response.text()
    return response.json()


def menu_page(page: Page, name: str) -> None:
    """Presses a page of the part one is in, in the menu on desktop."""
    page.locator("platform-nav .side ul.pages").get_by_role(
        "link", name=name, exact=True
    ).click()


def expect_arrived(page: Page, title: str, site: str) -> None:
    """The page's one h1 is its title, the browser tab says it first, and
    the focus is on the title, without a ring, at the top of the window."""
    heading = page.get_by_role("heading", name=title, level=1, exact=True)
    expect(heading).to_be_visible()
    expect(page).to_have_title(f"{title} · {site}")
    expect(heading).to_be_focused()
    assert heading.evaluate("e => getComputedStyle(e).outlineStyle") == "none"
    assert page.evaluate("window.scrollY") == 0


def test_moving_between_pages_names_the_tab_and_moves_the_focus(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size({"width": 1280, "height": 800})
    register_and_log_in(page, invite_code, base_url)
    brain(page, base_url, "/topics", {"name": "Postgres"})

    page.goto("/brain")
    heading = page.get_by_role("heading", name="Profile", level=1)
    expect(heading).to_be_visible()
    expect(page).to_have_title("Profile · Memory · Platform")
    # Where the page first opens the focus is left where the browser puts it.
    expect(heading).not_to_be_focused()

    menu_page(page, "Rules")
    expect_arrived(page, "Rules", "Memory · Platform")

    menu_page(page, "Knowledge")
    expect_arrived(page, "Knowledge", "Memory · Platform")
    page.get_by_role("main").get_by_role("link", name="Postgres", exact=True).click()
    expect(page).to_have_url(f"{base_url}/brain/knowledge/postgres")
    expect_arrived(page, "Postgres", "Memory · Platform")

    # Back returns, and the focus with it.
    page.go_back()
    expect(page).to_have_url(f"{base_url}/brain/knowledge")
    expect_arrived(page, "Knowledge", "Memory · Platform")
    page.go_back()
    expect(page).to_have_url(f"{base_url}/brain/rules")
    expect_arrived(page, "Rules", "Memory · Platform")

    page.goto("/review")
    expect(page).to_have_title("Study · Review · Platform")
    menu_page(page, "Cards")
    expect_arrived(page, "Cards", "Review · Platform")
    menu_page(page, "Decks")
    expect_arrived(page, "Decks", "Review · Platform")
    page.go_back()
    expect(page).to_have_url(f"{base_url}/review/cards")
    expect_arrived(page, "Cards", "Review · Platform")


def content_top(page: Page) -> float:
    """Where the page's content starts: the top of what follows its header."""
    box = page.locator("main > header + *").first.bounding_box()
    assert box is not None, "the page has nothing under its header"
    return box["y"]


def test_a_page_starts_with_its_content(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    add_due_review_card(page, base_url)

    def check(name: str, path: str, drawn: Locator, shot: str | None) -> None:
        page.goto(path)
        expect(drawn.first).to_be_visible()
        expect(account(page)).to_be_visible()
        page.evaluate("document.fonts.ready.then(() => null)")
        assert_one_h1(page)
        if viewport == "desktop":
            top = content_top(page)
            assert top < 200, f"{name} ({path}): its content starts at {top}px"
        if shot:
            capture(page, shot)

    shots = {"memory: profile": "memory-profile", "review: study": "review-study"}
    shots["review: cards"] = "review-cards"
    for entry in PAGES:
        if entry.name.startswith(("memory:", "review:")):
            check(entry.name, entry.path, entry.drawn(page), shots.get(entry.name))

    # The pages deeper than the menu, a topic, a decision and an item, with
    # the path above the title.
    topic = brain(page, base_url, "/topics", {"name": "Postgres"})
    decision = brain(
        page,
        base_url,
        "/items",
        {
            "kind": "decision",
            "content": "Keep one Postgres with a database per service",
            "details": {"reasoning": "Fewer moving parts"},
        },
    )
    item = brain(page, base_url, "/items", {"kind": "rule", "content": "Be concise"})
    for name, path, title, shot in [
        ("a topic", f"/brain/knowledge/{topic['slug']}", "Postgres", "memory-topic"),
        (
            "a decision",
            f"/brain/history/{decision['id']}",
            "Keep one Postgres with a database per service",
            None,
        ),
        ("an item", f"/brain/everything/{item['id']}", "Be concise", None),
    ]:
        title_of = page.get_by_role("heading", name=title, level=1, exact=True)
        check(name, path, title_of, shot)
        expect(page.get_by_role("navigation", name="Where you are")).to_be_visible()


def test_the_amber_check_names_what_breaks_it(page: Page):
    """assert_nothing_active_is_amber fails on each way an active element
    can be marked in amber, naming it, so a page that passes it passes for a
    reason."""
    page.goto("/login")
    expect(page.get_by_role("heading", name="Log in", level=1)).to_be_visible()
    assert_nothing_active_is_amber(page)

    page.locator("main").evaluate(
        """main => main.insertAdjacentHTML("beforeend",
            '<a id="bordered" href="/" aria-current="page"'
            + ' style="border: 1px solid var(--accent-border)">Bordered</a>'
            + '<button id="outlined" aria-selected="true"'
            + ' style="outline: 2px solid var(--accent)">Outlined</button>'
            + '<table><tr id="shadowed" aria-selected="true"'
            + ' style="box-shadow: inset 0 0 0 2px var(--accent)">'
            + '<td>Shadowed</td></tr></table>')"""
    )
    for offender in ("a#bordered", "button#outlined", "tr#shadowed"):
        with pytest.raises(AssertionError, match=offender):
            assert_nothing_active_is_amber(page)


def test_the_design_file_has_nothing_in_transition():
    design = (DESIGN / "DESIGN.md").read_text()
    tokens = (DESIGN / "tokens.css").read_text()
    headings = [line for line in design.splitlines() if line.startswith("#")]
    assert not [line for line in headings if "in transition" in line.lower()], headings
    assert "--nav-h" not in design
    assert "--nav-h" not in tokens
