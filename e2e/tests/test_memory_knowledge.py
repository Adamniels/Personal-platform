"""The memory centre's Knowledge section: the topics the owner knows, each
with how well and his focus at a glance, a topic's own page with everything
about it and a link to study it in Review, and the vocabulary's changes, same
as, separate, placing under and promoting, from the topic's "⋯" menu. See
"The memory centre" in Brain/README.md, "How level is represented" in
Brain/docs/knowledge-model.md and "Topic vocabulary" in
Brain/docs/event-model.md."""

import re
import uuid
from pathlib import Path

import pytest
from playwright.sync_api import Locator, Page, expect

from conftest import capture, expect_menu_drawn, register_and_log_in

THEMES = ["light", "dark"]
AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
STORAGE_KEY = "platform-theme"
PROVISIONAL = "Topics that arrived on their own"
TOPIC_MENU = "Actions for this topic"
LEVEL_LINES = {
    "Shallow": "Knows the words",
    "Working": "Can use it with help",
    "Solid": "Can use it alone and explain it",
    "Deep": "Knows the insides and could teach it",
}
# A status label's fill, and a token's as a fill, to compare.
FILL = "e => getComputedStyle(e).backgroundColor"
TOKEN_FILL = """token => {
    const probe = document.createElement("div");
    probe.style.backgroundColor = `var(${token})`;
    document.body.append(probe);
    const fill = getComputedStyle(probe).backgroundColor;
    probe.remove();
    return fill;
}"""
# "13 Nov 2026", the form Last set is shown in.
DAY = re.compile(r"^\d{1,2} [A-Z][a-z]{2,3} \d{4}$")
# "13 Nov 2026, 09:41", the form a version's date is shown in.
WHEN = re.compile(r"\d{1,2} [A-Z][a-z]{2,3} \d{4}, \d{2}:\d{2}")


def open_knowledge(page: Page, invite_code: str, base_url: str) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto("/brain/knowledge")
    expect(knowledge(page)).to_be_visible()


def knowledge(page: Page) -> Locator:
    return page.get_by_role("main")


def table(page: Page) -> Locator:
    return knowledge(page).get_by_role("table", name="Topics")


def row(page: Page, topic: str) -> Locator:
    return (
        table(page)
        .get_by_role("row")
        .filter(has=page.get_by_role("link", name=topic, exact=True))
    )


def cell(page: Page, topic: str, index: int) -> Locator:
    return row(page, topic).get_by_role("cell").nth(index)


def filters(page: Page) -> Locator:
    return knowledge(page).get_by_role("search", name="Filter topics")


def focus_filter(page: Page, name: str) -> None:
    knowledge(page).get_by_role("tablist", name="Focus").get_by_role(
        "tab", name=name, exact=True
    ).click()


def card(page: Page, title: str) -> Locator:
    return knowledge(page).get_by_role("article", name=title)


def item(scope: Locator, text: str) -> Locator:
    return scope.get_by_role("listitem").filter(has_text=text)


def part(page: Page, label: str) -> Locator:
    """One part of the line of links under a topic's header."""
    return knowledge(page).get_by_role("group", name=label, exact=True)


def how_well(page: Page) -> Locator:
    return knowledge(page).get_by_role("group", name="How well", exact=True)


def focus(page: Page) -> Locator:
    return knowledge(page).get_by_role("group", name="Focus", exact=True)


def add_topic(
    page: Page, name: str, level: str | None = None, focus: str | None = None
) -> None:
    """Adds a topic through the section's primary button, with a level and a
    focus when given."""
    panel = knowledge(page)
    panel.get_by_role("button", name="Add topic", exact=True).click()
    form = panel.get_by_role("form", name="Add topic")
    form.get_by_label("Name", exact=True).fill(name)
    if level:
        form.get_by_label("Level", exact=True).select_option(label=level)
    if focus:
        form.get_by_label("Focus", exact=True).select_option(label=focus)
    form.get_by_role("button", name="Save", exact=True).click()
    expect(form).to_be_hidden()
    expect(row(page, name)).to_be_visible()


def open_topic(page: Page, name: str) -> None:
    table(page).get_by_role("link", name=name, exact=True).click()
    expect(knowledge(page).get_by_role("heading", name=name, level=1)).to_be_visible()


def back_to_knowledge(page: Page) -> None:
    knowledge(page).get_by_role("navigation", name="Where you are").get_by_role(
        "link", name="Knowledge", exact=True
    ).click()
    expect(table(page)).to_be_visible()


def choose_level(page: Page, level: str) -> None:
    """Chooses the open topic's level, which is saved as it is chosen."""
    how_well(page).get_by_role("radio", name=level, exact=True).check()
    expect(page.get_by_text(f"Level set to {level}").first).to_be_visible()


def choose_focus(page: Page, word: str) -> None:
    # The radio is the segment's, drawn by its label, which is what is pressed.
    focus(page).locator("label").filter(has_text=re.compile(rf"^{word}$")).click()
    expect(focus(page).get_by_role("radio", name=word, exact=True)).to_be_checked()
    expect(page.get_by_text(f"Focus set to {word}").first).to_be_visible()


def menu_items(page: Page) -> list[str]:
    """Opens the topic's "⋯" menu, and returns what it holds."""
    knowledge(page).get_by_role("button", name=TOPIC_MENU, exact=True).click()
    items = page.get_by_role("menu", name=TOPIC_MENU).get_by_role("menuitem")
    expect(items.first).to_be_visible()
    return [text.strip() for text in items.all_inner_texts()]


def from_menu(page: Page, action: str) -> None:
    knowledge(page).get_by_role("button", name=TOPIC_MENU, exact=True).click()
    page.get_by_role("menu", name=TOPIC_MENU).get_by_role(
        "menuitem", name=action, exact=True
    ).click()


def choose_other(page: Page, action: str, label: str, other: str) -> None:
    """Chooses an action of the menu that asks for another topic, and
    chooses it."""
    from_menu(page, action)
    form = knowledge(page).get_by_role("form", name=action)
    form.get_by_label(label, exact=True).select_option(label=other)
    form.get_by_role("button", name="Save", exact=True).click()


def treat_as_one(page: Page, one: str, other: str) -> None:
    dialog = page.get_by_role("dialog", name="Treat these as one topic?")
    expect(dialog).to_be_visible()
    expect(dialog).to_contain_text(one)
    expect(dialog).to_contain_text(other)
    expect(dialog).to_contain_text("separate")
    dialog.get_by_role("button", name="Treat as one", exact=True).click()
    expect(dialog).to_be_hidden()


def add_misconception(page: Page, believed: str, correct: str) -> None:
    got_wrong = card(page, "Got wrong before")
    got_wrong.get_by_role("button", name="Add misconception", exact=True).click()
    form = got_wrong.get_by_role("form", name="Add misconception")
    form.get_by_label("What I believed", exact=True).fill(believed)
    form.get_by_label("What is right", exact=True).fill(correct)
    form.get_by_role("button", name="Save", exact=True).click()
    expect(form).to_be_hidden()


def call(page: Page, method: str, path: str, body: dict | None = None) -> dict:
    """Calls the brain from the page, as the memory centre does, so the
    session's cookie and the platform's origin go with it."""
    status, answer = page.evaluate(
        """async ([method, path, body]) => {
            const response = await fetch(`/brain/api${path}`, {
                method,
                credentials: "same-origin",
                headers: {"content-type": "application/json"},
                body: body === null ? undefined : JSON.stringify(body),
            });
            return [response.status, await response.json()];
        }""",
        [method, path, body],
    )
    assert status in (200, 201), answer
    return answer


def record_event(page: Page, topic: str) -> None:
    """Sends an event about a topic, as a feature would, from the page, so
    the session's cookie and the platform's origin go with it."""
    call(
        page,
        "POST",
        "/events",
        {
            "verb": "opened",
            "origin": "e2e",
            "evidence": f"Opened a page about {topic}",
            "topic": topic,
            "payload": {},
            "payload_version": 1,
            "idempotency_key": str(uuid.uuid4()),
        },
    )


def assert_no_sideways_scroll(page: Page) -> None:
    assert page.evaluate(
        "() => document.documentElement.scrollWidth <= window.innerWidth"
    ), "the page scrolls sideways"


def test_i_can_add_a_topic_and_set_its_level_and_focus(
    page: Page, invite_code: str, base_url: str
):
    open_knowledge(page, invite_code, base_url)
    expect(knowledge(page).get_by_text("No topics yet", exact=True)).to_be_visible()

    add_topic(page, "Postgres", level="Working", focus="Learning")
    add_topic(page, "Rust")

    expect(cell(page, "Postgres", 1)).to_have_text("Working")
    expect(cell(page, "Postgres", 2)).to_have_text("Learning")
    expect(cell(page, "Rust", 1)).to_have_text("Not set")
    expect(filters(page)).to_contain_text("2 topics")

    page.reload()
    expect(cell(page, "Postgres", 1)).to_have_text("Working")
    expect(cell(page, "Postgres", 2)).to_have_text("Learning")

    # A level and a focus are set on the topic's page.
    open_topic(page, "Rust")
    choose_level(page, "Shallow")
    choose_focus(page, "Steady")
    back_to_knowledge(page)
    expect(cell(page, "Rust", 1)).to_have_text("Shallow")
    expect(cell(page, "Rust", 2)).to_have_text("Steady")
    page.reload()
    expect(cell(page, "Rust", 1)).to_have_text("Shallow")


def test_knowledge_shows_level_and_focus_at_a_glance(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres", level="Working", focus="Learning")
    add_topic(page, "Rust", level="Solid", focus="Steady")
    add_topic(page, "Haskell", level="Shallow", focus="Not pursuing")
    add_topic(page, "Distributed systems", level="Deep", focus="Learning")
    add_topic(page, "Elixir")

    if viewport == "desktop":
        headers = table(page).get_by_role("columnheader")
        expect(headers).to_have_text(["Topic", "How well", "Focus", "Last set"])
        # How well is four steps, filled up to the level, beside its word.
        for name, level, filled in [
            ("Haskell", "Shallow", 1),
            ("Postgres", "Working", 2),
            ("Rust", "Solid", 3),
            ("Distributed systems", "Deep", 4),
            ("Elixir", "Not set", 0),
        ]:
            how = cell(page, name, 1)
            expect(how).to_have_text(level)
            bars = how.locator("[data-filled]")
            expect(bars).to_have_attribute("data-filled", str(filled))
            expect(bars.locator(":scope > span")).to_have_count(4)
            expect(bars.locator(":scope > span[data-on]")).to_have_count(filled)
        # Focus is a status label: Learning as Running, Steady as Done, Not
        # pursuing as Idle, each on its status's soft fill.
        for name, fill in [
            ("Postgres", "--info-soft"),
            ("Rust", "--ok-soft"),
            ("Haskell", "--surface-3"),
        ]:
            label = cell(page, name, 2).locator("span").first
            assert label.evaluate(FILL) == page.evaluate(TOKEN_FILL, fill), name
        expect(cell(page, "Postgres", 3)).to_have_text(DAY)
        expect(cell(page, "Elixir", 3)).to_have_text("Never")
    else:
        # On phone How well and Focus fold under the topic.
        expect(row(page, "Postgres").get_by_role("cell").first).to_contain_text(
            "Working · Learning"
        )
    expect(page.get_by_role("status").filter(has_text=re.compile("."))).to_have_count(
        0, timeout=10_000
    )
    capture(page, "knowledge")

    focus_filter(page, "Learning")
    expect(table(page).get_by_role("link")).to_have_text(
        ["Distributed systems", "Postgres"]
    )
    expect(filters(page)).to_contain_text("2 topics")
    focus_filter(page, "Steady")
    expect(table(page).get_by_role("link")).to_have_text(["Rust"])
    focus_filter(page, "Not pursuing")
    expect(table(page).get_by_role("link")).to_have_text(["Haskell"])
    expect(filters(page)).to_contain_text("1 topic")
    focus_filter(page, "All")
    expect(table(page).get_by_role("link")).to_have_count(5)

    filters(page).get_by_label("Search topics", exact=True).fill("has")
    expect(table(page).get_by_role("link")).to_have_text(["Haskell"])
    filters(page).get_by_label("Search topics", exact=True).fill("nothing like it")
    expect(table(page).get_by_role("link")).to_have_count(0)
    expect(knowledge(page).get_by_text("No topics match", exact=True)).to_be_visible()


def test_a_topics_page_sets_its_level_among_four(
    page: Page, invite_code: str, base_url: str
):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres", level="Working")
    open_topic(page, "Postgres")
    expect(page).to_have_url(f"{base_url}/brain/knowledge/postgres")

    levels = how_well(page).get_by_role("radio")
    expect(levels).to_have_count(4)
    for word, line in LEVEL_LINES.items():
        radio = how_well(page).get_by_role("radio", name=word, exact=True)
        expect(radio).to_have_accessible_description(line)
        expect(how_well(page).get_by_text(line, exact=True)).to_be_visible()
        if word == "Working":
            expect(radio).to_be_checked()
        else:
            expect(radio).not_to_be_checked()

    choose_level(page, "Solid")
    expect(how_well(page).get_by_role("radio", name="Solid")).to_be_checked()

    # The earlier level is kept: both are in what happened, newest first.
    happened = card(page, "What happened with it").get_by_role("listitem")
    expect(happened).to_have_count(2)
    expect(happened.nth(0)).to_contain_text("Level set to Solid")
    expect(happened.nth(1)).to_contain_text("Level set to Working")
    for index in range(2):
        date = happened.nth(index).get_by_text(WHEN)
        expect(date).to_be_visible()
        expect(date).to_have_css("font-family", re.compile("JetBrains Mono"))

    # The address alone opens the page, and the table shows the new level.
    page.reload()
    expect(how_well(page).get_by_role("radio", name="Solid")).to_be_checked()
    expect(card(page, "What happened with it").get_by_role("listitem")).to_have_count(2)
    back_to_knowledge(page)
    expect(cell(page, "Postgres", 1)).to_have_text("Solid")


def test_a_topics_page_shows_what_happened_and_got_wrong(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Databases", level="Solid", focus="Steady")
    add_topic(page, "Postgres", level="Working", focus="Learning")
    add_topic(page, "Postgres indexing")
    for name in ["PostgreSQL", "Postgres SQL"]:
        add_topic(page, name)
    topics = {each["slug"]: each for each in call(page, "GET", "/topics")}
    call(
        page,
        "POST",
        f"/topics/{topics['postgres']['id']}/broader",
        {"broader_id": topics["databases"]["id"]},
    )
    call(
        page,
        "POST",
        f"/topics/{topics['postgres-indexing']['id']}/broader",
        {"broader_id": topics["postgres"]["id"]},
    )
    for slug in ["postgresql", "postgres-sql"]:
        call(
            page,
            "POST",
            f"/topics/{topics[slug]['id']}/same-as",
            {"target_id": topics["postgres"]["id"]},
        )
    call(
        page,
        "POST",
        "/items",
        {
            "kind": "history",
            "content": "Tuned the planner on the reading list service",
            "occurred_at": "2026-12-01T00:00:00Z",
            "occurred_precision": "day",
            "topics": ["postgres"],
        },
    )
    page.reload()
    open_topic(page, "Postgres")

    got_wrong = card(page, "Got wrong before")
    expect(got_wrong.get_by_text("Nothing here yet.", exact=True)).to_be_visible()
    got_wrong.get_by_role("button", name="Add misconception", exact=True).click()
    form = got_wrong.get_by_role("form", name="Add misconception")
    form.get_by_role("button", name="Save", exact=True).click()
    expect(form.get_by_text("Error: Write what you believed")).to_be_visible()
    form.get_by_role("button", name="Cancel", exact=True).click()
    add_misconception(
        page,
        "An index is always used when it exists",
        "The planner skips an index when a scan is cheaper",
    )
    add_misconception(
        page, "VACUUM locks the table", "Only VACUUM FULL takes the exclusive lock"
    )
    entry = item(got_wrong, "An index is always used")
    expect(entry).to_contain_text("What I believed")
    expect(entry).to_contain_text("The planner skips an index when a scan is cheaper")
    choose_level(page, "Solid")

    # What happened, newest first: the misconceptions, the level set again,
    # the record about it, and its first level and focus.
    happened = card(page, "What happened with it").get_by_role("listitem")
    expect(happened.nth(0)).to_contain_text("Level set to Solid")
    expect(happened.nth(1)).to_contain_text("Got wrong: VACUUM locks the table")
    expect(happened.nth(2)).to_contain_text("Got wrong: An index is always used")
    expect(happened.nth(3)).to_contain_text(
        "Tuned the planner on the reading list service"
    )
    expect(happened).to_have_count(6)

    # Under, Includes and Also called are one line of links under it.
    expect(part(page, "Under").get_by_role("link")).to_have_text(["Databases"])
    expect(part(page, "Includes").get_by_role("link")).to_have_text(
        ["Postgres indexing"]
    )
    expect(part(page, "Also called")).to_contain_text("PostgreSQL")
    expect(part(page, "Also called")).to_contain_text("Postgres SQL")
    assert_no_sideways_scroll(page)
    expect(page.get_by_role("status").filter(has_text=re.compile("."))).to_have_count(
        0, timeout=10_000
    )
    capture(page, "topic-page")

    page.reload()
    expect(
        item(card(page, "Got wrong before"), "An index is always used")
    ).to_be_visible()
    # A record links to its entry's page under Activity.
    card(page, "What happened with it").get_by_role(
        "link", name="Tuned the planner on the reading list service"
    ).click()
    expect(page).to_have_url(re.compile(r"/brain/activity/[0-9a-f-]+$"))
    page.go_back()
    part(page, "Under").get_by_role("link", name="Databases", exact=True).click()
    expect(
        knowledge(page).get_by_role("heading", name="Databases", level=1)
    ).to_be_visible()


def test_a_topic_links_to_review(page: Page, invite_code: str, base_url: str):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Distributed systems", level="Shallow")
    open_topic(page, "Distributed systems")

    study = knowledge(page).get_by_role("link", name="Study it in Review", exact=True)
    expect(study).to_have_attribute("href", "/review/study?topic=distributed-systems")
    study.click()
    expect(page).to_have_url(f"{base_url}/review/study?topic=distributed-systems")


def test_a_topics_actions_are_in_its_menu(page: Page, invite_code: str, base_url: str):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Databases")
    add_topic(page, "Postgres")
    open_topic(page, "Postgres")
    # Nothing is about it yet, so it may be retired. There is no rename.
    assert menu_items(page) == ["Place under…", "Same as…", "Retire topic"]
    page.keyboard.press("Escape")

    choose_other(page, "Place under…", "Place under", "Databases")
    expect(part(page, "Under").get_by_role("link")).to_have_text(["Databases"])
    # Placed, something is about it, and the menu takes the relation back.
    assert menu_items(page) == ["Place under…", "Same as…", "Take out of Databases"]
    page.keyboard.press("Escape")

    part(page, "Under").get_by_role("link", name="Databases", exact=True).click()
    expect(
        knowledge(page).get_by_role("heading", name="Databases", level=1)
    ).to_be_visible()
    expect(part(page, "Includes").get_by_role("link")).to_have_text(["Postgres"])
    part(page, "Includes").get_by_role("link", name="Postgres", exact=True).click()
    expect(
        knowledge(page).get_by_role("heading", name="Postgres", level=1)
    ).to_be_visible()

    from_menu(page, "Take out of Databases")
    expect(part(page, "Under")).to_have_count(0)
    page.reload()
    expect(how_well(page)).to_be_visible()
    expect(part(page, "Under")).to_have_count(0)
    back_to_knowledge(page)
    open_topic(page, "Databases")
    expect(part(page, "Includes")).to_have_count(0)


def test_i_can_mark_two_topics_as_the_same_and_separate_them_again(
    page: Page, invite_code: str, base_url: str
):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres", level="Solid")
    add_topic(page, "PostgreSQL")
    open_topic(page, "PostgreSQL")

    choose_other(page, "Same as…", "Same as", "Postgres")
    treat_as_one(page, "PostgreSQL", "Postgres")

    # An alias answers under its target: its page is the target's.
    expect(
        knowledge(page).get_by_role("heading", name="Postgres", level=1)
    ).to_be_visible()
    expect(part(page, "Also called")).to_contain_text("PostgreSQL")
    back_to_knowledge(page)
    expect(table(page).get_by_role("link")).to_have_text(["Postgres"])

    open_topic(page, "Postgres")
    from_menu(page, "Separate PostgreSQL")
    expect(part(page, "Also called")).to_have_count(0)
    back_to_knowledge(page)
    expect(table(page).get_by_role("link")).to_have_text(["Postgres", "PostgreSQL"])
    page.reload()
    expect(table(page).get_by_role("link")).to_have_text(["Postgres", "PostgreSQL"])


def test_provisional_topics_have_their_own_list(
    page: Page, invite_code: str, base_url: str
):
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres")
    expect(card(page, PROVISIONAL)).to_have_count(0)

    record_event(page, "rust")
    record_event(page, "postgresql")
    page.reload()

    provisional = card(page, PROVISIONAL)
    expect(provisional).to_contain_text(
        "Features create these when they send something about a topic"
    )
    expect(provisional.get_by_role("listitem")).to_have_count(2)
    # They are not in the table until they are promoted.
    expect(table(page).get_by_role("link")).to_have_text(["Postgres"])

    item(provisional, "rust").get_by_role("button", name="Promote", exact=True).click()
    expect(table(page).get_by_role("link")).to_have_text(["Postgres", "rust"])
    expect(provisional.get_by_role("listitem")).to_have_count(1)

    entry = item(provisional, "postgresql")
    entry.get_by_role("button", name="Same as…", exact=True).click()
    form = entry.get_by_role("form", name="Same as…")
    form.get_by_label("Same as", exact=True).select_option(label="Postgres")
    form.get_by_role("button", name="Save", exact=True).click()
    treat_as_one(page, "postgresql", "Postgres")

    # The last one gone, the card goes with it.
    expect(card(page, PROVISIONAL)).to_have_count(0)
    open_topic(page, "Postgres")
    expect(part(page, "Also called")).to_contain_text("postgresql")


def test_a_provisional_topics_page_offers_promote_and_no_level(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    # Only canonical topics carry a level, "Topic vocabulary" in
    # Brain/docs/event-model.md, so the page offers Promote in the levels'
    # place.
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres")
    record_event(page, "rust")
    page.reload()
    card(page, PROVISIONAL).get_by_role("link", name="rust", exact=True).click()
    panel = knowledge(page)
    expect(panel.get_by_role("heading", name="rust", level=1)).to_be_visible()
    expect(how_well(page)).to_have_count(0)
    expect(panel).to_contain_text("Promote it to give it a level and a focus.")
    capture(page, "memory-provisional-topic")

    panel.get_by_role("button", name="Promote", exact=True).click()
    expect(how_well(page)).to_be_visible()
    expect(panel.get_by_role("button", name="Promote", exact=True)).to_have_count(0)


def test_i_retire_a_topic_nothing_is_about(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    # A topic a test made, with nothing about it, can be retired from its
    # menu: it leaves Knowledge, and is kept, to come back when named again.
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres", level="Working")
    add_topic(page, "test1")

    # Something is about Postgres, its level, so it offers no Retire topic.
    open_topic(page, "Postgres")
    assert "Retire topic" not in menu_items(page)
    page.keyboard.press("Escape")
    back_to_knowledge(page)

    open_topic(page, "test1")
    from_menu(page, "Retire topic")
    dialog = page.get_by_role("dialog", name="Retire test1?")
    expect(dialog).to_be_visible()
    expect(dialog).to_contain_text(
        "Nothing is about it. It comes back if anything names it again."
    )
    expect(dialog.get_by_role("button", name="Cancel", exact=True)).to_be_visible()
    capture(page, "retire-topic")

    dialog.get_by_role("button", name="Retire", exact=True).click()
    expect(dialog).to_be_hidden()
    expect(page).to_have_url(re.compile(r"/brain/knowledge$"))
    expect(row(page, "Postgres")).to_be_visible()
    expect(row(page, "test1")).to_have_count(0)


def test_on_phone_knowledge_folds_and_does_not_scroll_sideways(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size({"width": 390, "height": 844})
    open_knowledge(page, invite_code, base_url)
    add_topic(page, "Postgres", level="Working", focus="Learning")
    add_topic(page, "Distributed systems and consensus", level="Shallow")

    first = row(page, "Postgres").get_by_role("cell").first
    expect(first).to_contain_text("Working · Learning")
    expect(
        row(page, "Distributed systems and consensus").get_by_role("cell").first
    ).to_contain_text("Shallow · Not set")
    # Only the topic is a column on phone.
    expect(table(page).get_by_role("columnheader", name="How well")).to_be_hidden()
    expect(table(page).get_by_role("columnheader", name="Last set")).to_be_hidden()
    assert_no_sideways_scroll(page)
    assert table(page).evaluate(
        "e => e.closest('section').scrollWidth <= e.closest('section').clientWidth"
    ), "the table scrolls sideways"
    # The focus filter is the full width, and fits, each tab's word whole:
    # a word cut with an ellipsis is wider than the room it shows in.
    tabs = knowledge(page).get_by_role("tablist", name="Focus")
    width = tabs.evaluate("e => [e.scrollWidth, e.clientWidth]")
    assert width[0] <= width[1], f"the focus filter is {width[0]}px in {width[1]}px"
    expect(tabs.get_by_role("tab")).to_have_text(
        ["All", "Learning", "Steady", "Not pursuing"]
    )
    cut = tabs.evaluate(
        """e => [...e.querySelectorAll('[role=tab] span')]
            .filter(label => label.scrollWidth > label.clientWidth)
            .map(label => label.textContent)"""
    )
    assert cut == [], f"the focus filter cuts {cut}"

    # A topic's page stacks its levels and keeps its focus on one line.
    open_topic(page, "Distributed systems and consensus")
    expect(how_well(page).get_by_role("radio")).to_have_count(4)
    segments = focus(page).locator("label")
    expect(segments).to_have_count(3)
    tops = {round(box["y"]) for box in (s.bounding_box() for s in segments.all())}
    assert len(tops) == 1, f"the focus control wraps: {tops}"
    assert_no_sideways_scroll(page)


def violations(page: Page) -> list[dict]:
    page.evaluate("document.fonts.ready.then(() => null)")
    if not page.evaluate("typeof axe !== 'undefined'"):
        page.add_script_tag(path=str(AXE))
    return page.evaluate(
        """() => axe.run().then(result => result.violations.map(v => ({
            id: v.id,
            targets: v.nodes.map(node => node.target.join(" ")),
        })))"""
    )


def rested(page: Page) -> None:
    """Waits for the bar to draw with the account and the toasts to leave,
    so the page is checked and captured as it rests."""
    expect_menu_drawn(page)
    expect(page.get_by_role("status").filter(has_text=re.compile("."))).to_have_count(
        0, timeout=10_000
    )


@pytest.mark.parametrize("theme", THEMES)
def test_knowledge_passes_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    open_knowledge(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    add_topic(page, "Databases", level="Solid", focus="Steady")
    add_topic(page, "Postgres", level="Working", focus="Learning")
    add_topic(page, "Distributed systems", level="Shallow", focus="Not pursuing")
    add_topic(page, "Rust")

    rested(page)
    assert violations(page) == []
    capture(page, f"memory-knowledge-{theme}")

    open_topic(page, "Postgres")
    choose_level(page, "Solid")
    choose_other(page, "Place under…", "Place under", "Databases")
    expect(part(page, "Under").get_by_role("link")).to_have_text(["Databases"])
    add_misconception(
        page,
        "An index is always used when it exists",
        "The planner skips an index when a scan is cheaper",
    )

    rested(page)
    assert violations(page) == []
    capture(page, f"memory-topic-{theme}")

    # The menu open, and a form it opens.
    knowledge(page).get_by_role("button", name=TOPIC_MENU, exact=True).click()
    expect(page.get_by_role("menu", name=TOPIC_MENU)).to_be_visible()
    assert violations(page) == []
    page.get_by_role("menuitem", name="Same as…", exact=True).click()
    expect(knowledge(page).get_by_role("form", name="Same as…")).to_be_visible()
    assert violations(page) == []

    back_to_knowledge(page)
    record_event(page, "kubernetes")
    record_event(page, "postgresql")
    page.reload()
    expect(card(page, PROVISIONAL).get_by_role("listitem")).to_have_count(2)
    item(card(page, PROVISIONAL), "postgresql").get_by_role(
        "button", name="Same as…", exact=True
    ).click()

    rested(page)
    assert violations(page) == []
    capture(page, f"memory-provisional-{theme}")
