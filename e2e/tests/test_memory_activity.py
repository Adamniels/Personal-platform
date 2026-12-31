"""Activity, the memory centre's page of what happened: every event the brain
has recorded, newest recorded first, under the day each was recorded, each
what was done in plain words, its evidence, where it came from and when, and
a link to the entry it is about; filtered by who, Everyone, Through an agent,
You in the app or Features, kept in the address; and each event's technical
details folded. About you says quietly what came through an agent lately and
leads here. See "The memory centre" and "Events" in Brain/README.md, and "The
shape" in Brain/docs/event-model.md."""

import re
import uuid
from datetime import UTC, date, datetime, timedelta
from pathlib import Path

import pytest
from playwright.sync_api import Browser, Locator, Page, expect
from test_memory_add_and_menu import make_key, through_an_agent
from test_memory_add_and_menu import open_memory as open_about_you

from conftest import capture, expect_menu_drawn, register_and_log_in

THEMES = ["light", "dark"]
AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
STORAGE_KEY = "platform-theme"
MONTHS = [
    "Jan",
    "Feb",
    "Mar",
    "Apr",
    "May",
    "Jun",
    "Jul",
    "Aug",
    "Sep",
    "Oct",
    "Nov",
    "Dec",
]
# "14:05", the time an entry shows when it happened the day it was recorded.
CLOCK = re.compile(r"^\d{2}:\d{2}$")
WHO = ["Everyone", "Through an agent", "You in the app", "Features"]


def open_memory(page: Page, invite_code: str, base_url: str) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto("/brain/activity")
    expect(page.get_by_role("heading", level=1)).to_have_text("Activity")


def activity(page: Page) -> Locator:
    return page.get_by_role("main")


def entries(page: Page) -> Locator:
    return activity(page).get_by_role("tabpanel").get_by_role("listitem")


def lines(page: Page) -> Locator:
    """Each entry's line, its title: what was done, then its evidence."""
    return entries(page).locator("h3")


def entry(page: Page, text: str) -> Locator:
    return entries(page).filter(has=page.locator("h3", has_text=text))


def detail(found: Locator) -> Locator:
    """Where an entry came from, its subject and its Agent badge."""
    return found.locator("p").first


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


def sent(page: Page, **fields: object) -> dict:
    """An event a feature sends through the events endpoint."""
    body = {
        "verb": "exposed",
        "origin": "news",
        "evidence": "Shown the article 'Index only scans and when they stop working'.",
        "payload": {"rank": 3},
        "payload_version": 1,
        "idempotency_key": str(uuid.uuid4()),
    }
    body.update(fields)
    return call(page, "POST", "/events", body)


def today() -> str:
    """Today as an entry's recorded day is written, "13 Nov 2026"."""
    now = date.today()
    return f"{now.day} {MONTHS[now.month - 1]} {now.year}"


def enter_correct_and_retire(page: Page) -> dict:
    """A profile entry, entered, corrected and retired, as the Profile
    section does it, through the same routes. Returns the corrected one."""
    made = call(
        page,
        "POST",
        "/items",
        {"kind": "profile", "category": "identity", "content": "Lives in Uppsala"},
    )
    newer = call(
        page,
        "POST",
        f"/items/{made['id']}/edit",
        {"kind": "profile", "content": "Lives in Stockholm"},
    )
    call(page, "POST", f"/items/{newer['id']}/retire")
    return newer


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


def many_events(page: Page, count: int) -> None:
    """`count` events a feature sends, one after another, so each is recorded
    after the last."""
    page.evaluate(
        """async (count) => {
            for (let n = 0; n < count; n += 1) {
                const response = await fetch("/brain/api/events", {
                    method: "POST",
                    credentials: "same-origin",
                    headers: {"content-type": "application/json"},
                    body: JSON.stringify({
                        verb: "opened",
                        origin: "news",
                        evidence: `Opened article ${n}.`,
                        payload: {},
                        payload_version: 1,
                        idempotency_key: `article-${n}`,
                    }),
                });
                if (response.status !== 201) throw new Error(await response.text());
            }
        }""",
        count,
    )


def who(page: Page) -> Locator:
    return activity(page).get_by_role("tablist", name="Who")


def test_activity_shows_what_happened_by_day(
    page: Page, invite_code: str, base_url: str
):
    open_memory(page, invite_code, base_url)
    enter_correct_and_retire(page)
    rule = call(page, "POST", "/items", {"kind": "rule", "content": "Answer briefly"})
    call(page, "POST", f"/items/{rule['id']}/retire")
    page.reload()

    # Newest first, in plain words. A correction is a new version, so it
    # records two events, that it was corrected and the new version entered,
    # at the same time.
    expect(lines(page)).to_have_text(
        [
            'You retired this Retired by hand: "Answer briefly"',
            'You entered this Entered by hand as rule: "Answer briefly"',
            'You retired this Retired by hand: "Lives in Stockholm"',
            'You entered this Entered by hand as profile: "Lives in Stockholm"',
            (
                'You corrected this Corrected by hand from "Lives in Uppsala"'
                ' to "Lives in Stockholm"'
            ),
            'You entered this Entered by hand as profile: "Lives in Uppsala"',
        ]
    )
    # Grouped under the day each was recorded.
    today_heading = activity(page).get_by_role("heading", name="Today", level=2)
    expect(today_heading).to_be_visible()
    expect(activity(page).get_by_role("list", name="Today")).to_be_visible()
    for n in range(6):
        found = entries(page).nth(n)
        expect(found.locator("span[class*='time']")).to_have_text(CLOCK)
        expect(detail(found)).to_have_text("Memory")
    # Nothing on the page changes an event.
    expect(activity(page).get_by_role("button")).to_have_count(0)

    # Each links to its entry, the event that made it as well.
    retired = activity(page).get_by_role(
        "link", name='You retired this Retired by hand: "Answer briefly"'
    )
    expect(retired).to_have_attribute("href", f"/brain/activity/{rule['id']}")
    entered = activity(page).get_by_role(
        "link", name=re.compile("You entered this Entered by hand as rule")
    )
    expect(entered).to_have_attribute("href", f"/brain/activity/{rule['id']}")
    retired.click()
    expect(page).to_have_url(f"{base_url}/brain/activity/{rule['id']}")
    expect(
        page.get_by_role("main").get_by_role("heading", name="Answer briefly", level=1)
    ).to_be_visible()

    # Older events on request: sixty more, fifty to a page.
    many_events(page, 60)
    page.goto("/brain/activity")
    expect(entries(page)).to_have_count(50)
    expect(entries(page).first).to_contain_text("Opened article 59.")
    expect(entries(page).last).to_contain_text("Opened article 10.")
    more = activity(page).get_by_role("button", name="Show earlier", exact=True)
    more.scroll_into_view_if_needed()
    scrolled = page.evaluate("window.scrollY")

    more.click()

    expect(entries(page)).to_have_count(66)
    # The place is kept: what was shown stays, the page does not move, and
    # focus is on the first of the earlier ones.
    expect(entries(page).first).to_contain_text("Opened article 59.")
    expect(entries(page).nth(50)).to_contain_text("Opened article 9.")
    expect(entries(page).nth(50)).to_be_focused()
    expect(entries(page).last).to_contain_text("Lives in Uppsala")
    assert page.evaluate("window.scrollY") == scrolled
    # Fewer than fifty came back, so there is nothing earlier.
    expect(more).to_have_count(0)


def test_activity_filters_by_who(page: Page, invite_code: str, base_url: str):
    password = open_about_you(page, invite_code, base_url)
    key = make_key(page, password)
    through_an_agent(page, key, {"kind": "rule", "text": "Answer in English"})
    page.goto("/brain/activity")
    call(page, "POST", "/items", {"kind": "rule", "content": "Answer briefly"})
    sent(page, topic="postgres-indexing")
    page.reload()

    expect(who(page).get_by_role("tab")).to_have_text(WHO)
    expect(who(page).get_by_role("tab", selected=True)).to_have_text("Everyone")
    expect(entries(page)).to_have_count(3)

    through = entry(page, "Answer in English")
    mine = entry(page, "Answer briefly")
    article = entry(page, "Index only scans")
    for word, path, shown in [
        ("Through an agent", "/brain/activity?by=agent", [through]),
        ("You in the app", "/brain/activity?by=owner", [mine]),
        ("Features", "/brain/activity?by=feature", [article]),
        ("Everyone", "/brain/activity", [through, mine, article]),
    ]:
        who(page).get_by_role("tab", name=word, exact=True).click()
        expect(page).to_have_url(f"{base_url}{path}")
        expect(who(page).get_by_role("tab", selected=True)).to_have_text(word)
        expect(entries(page)).to_have_count(len(shown))
        for each in shown:
            expect(each).to_be_visible()
    # What came through an agent carries its badge, and nothing else does.
    expect(through.get_by_title("Came through an agent key")).to_be_visible()
    expect(mine.get_by_title("Came through an agent key")).to_have_count(0)

    # The address alone opens the same choice, and Back returns to the last.
    page.goto("/brain/activity?by=owner")
    expect(who(page).get_by_role("tab", selected=True)).to_have_text("You in the app")
    expect(entries(page)).to_have_count(1)
    expect(entry(page, "Answer briefly")).to_be_visible()
    page.go_back()
    expect(page).to_have_url(f"{base_url}/brain/activity")
    expect(entries(page)).to_have_count(3)


def facts(found: Locator) -> Locator:
    return found.locator("details dl > div")


def test_an_events_technical_details_fold(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    password = open_about_you(page, invite_code, base_url)
    key = make_key(page, password)
    through_an_agent(page, key, {"kind": "rule", "text": "Answer in English"})
    through_an_agent(
        page,
        key,
        {"kind": "profile", "category": "values", "text": "Say it plainly"},
    )
    page.goto("/brain/activity")
    sent(
        page,
        verb="asserted",
        source="course-import",
        evidence="Says he took a distributed systems course in 2021.",
        occurred_at="2021-01-01T00:00:00Z",
        occurred_precision="year",
    )
    page.reload()

    course = entry(page, "distributed systems course")
    details = course.locator("details")
    summary = details.locator("summary")
    expect(summary).to_have_text("Technical details")
    # Closed until opened.
    expect(details).not_to_have_attribute("open", "")
    expect(facts(course).first).to_be_hidden()

    summary.click()

    expect(facts(course).locator("dt")).to_have_text(
        ["Verb", "Origin", "Source", "Happened", "Recorded", "Evidence"]
    )
    dd = facts(course).locator("dd")
    expect(dd.nth(0)).to_have_text("asserted")
    expect(dd.nth(1)).to_have_text("news")
    expect(dd.nth(2)).to_have_text("course-import")
    expect(dd.nth(3)).to_have_text("2021")
    expect(dd.nth(4)).to_have_text(re.compile(rf"^{today()}, \d{{2}}:\d{{2}}$"))
    expect(dd.nth(5)).to_have_text("Says he took a distributed systems course in 2021.")
    # Happened long before it was recorded, so both times show on the line.
    expect(course.locator("span[class*='time']")).to_have_text(
        f"Happened 2021 · Recorded {today()}"
    )

    # Filtered to an agent, with one event's details open, for the picture.
    who(page).get_by_role("tab", name="Through an agent", exact=True).click()
    expect(entries(page)).to_have_count(2)
    first = entries(page).first
    first.locator("summary").click()
    expect(facts(first).locator("dd").nth(1)).to_have_text("brain")
    expect(first.get_by_title("Came through an agent key")).to_be_visible()
    expect_menu_drawn(page)
    assert page.evaluate(
        "document.documentElement.scrollWidth <= document.documentElement.clientWidth"
    ), "Activity scrolls sideways"
    capture(page, "activity")


def test_about_you_says_what_came_through_an_agent(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    password = open_about_you(page, invite_code, base_url)
    main = page.get_by_role("main")
    expect(main.get_by_role("region", name="Identity")).to_be_visible()
    # None came through an agent, so the line is not there.
    expect(main.get_by_text("came through an agent")).to_have_count(0)

    key = make_key(page, password)
    through_an_agent(page, key, {"kind": "rule", "text": "Answer in English"})
    through_an_agent(
        page,
        key,
        {"kind": "profile", "category": "values", "text": "Say it plainly"},
    )
    # A correction through the agent is one change, though the brain records
    # it as two events, `edited` against the old version and `asserted` for
    # the new one.
    (rule,) = call(page, "GET", "/items?kind=rule&status=active")
    through_an_agent(
        page,
        key,
        {"action": "edit", "item": rule["id"], "text": "Answer in British English"},
    )
    page.goto("/brain")
    since = (datetime.now(UTC) - timedelta(days=7)).isoformat()
    lately = call(
        page, "GET", f"/events?by=agent&since={since.replace('+', '%2B')}&limit=200"
    )
    changes = [event for event in lately if event["verb"] != "edited"]
    assert any(event["verb"] == "edited" for event in lately)
    assert len(changes) >= 2

    line = main.get_by_text("came through an agent in the last 7 days")
    expect(line).to_have_text(
        f"{len(changes)} changes came through an agent in the last 7 days · See them"
    )
    expect_menu_drawn(page)
    capture(page, "about-you-through-an-agent")
    line.get_by_role("link", name="See them", exact=True).click()

    expect(page).to_have_url(f"{base_url}/brain/activity?by=agent")
    expect(page.get_by_role("heading", level=1)).to_have_text("Activity")
    expect(who(page).get_by_role("tab", selected=True)).to_have_text("Through an agent")
    expect(entries(page)).to_have_count(len(lately))


def test_timeline_is_no_longer_a_page(page: Page, invite_code: str, base_url: str):
    open_memory(page, invite_code, base_url)

    page.goto("/brain/timeline")

    expect(page).to_have_url(f"{base_url}/brain/timeline")
    expect(page.get_by_role("heading", level=1)).to_have_text("Not found")
    expect(page.get_by_text("There is no such section", exact=True)).to_be_visible()
    # Activity is the menu's last page of Memory.
    pages = page.locator("platform-nav .side ul.pages").get_by_role("link")
    expect(pages.last).to_have_text("Activity")
    expect(pages.filter(has_text="Timeline")).to_have_count(0)
    pages.last.click()
    expect(page).to_have_url(f"{base_url}/brain/activity")
    expect(page.get_by_role("heading", level=1)).to_have_text("Activity")


def test_another_account_sees_none_of_it(
    page: Page,
    browser: Browser,
    base_url: str,
    invite_code: str,
    another_invite_code: str,
):
    open_memory(page, invite_code, base_url)
    enter_correct_and_retire(page)
    sent(page)
    page.reload()
    expect(entries(page)).to_have_count(5)

    other = browser.new_context(ignore_https_errors=True, base_url=base_url)
    try:
        stranger = other.new_page()
        open_memory(stranger, another_invite_code, base_url)
        expect(
            activity(stranger).get_by_text("Nothing recorded yet", exact=True)
        ).to_be_visible()
        expect(
            activity(stranger).get_by_text(
                "What you enter and correct shows here.", exact=True
            )
        ).to_be_visible()
        expect(entries(stranger)).to_have_count(0)
        assert call(stranger, "GET", "/events") == []
    finally:
        other.close()


@pytest.mark.parametrize("theme", THEMES)
def test_activity_passes_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    open_memory(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    enter_correct_and_retire(page)
    sent(page, topic="postgres-indexing")
    sent(
        page,
        verb="asserted",
        evidence="Says he took a distributed systems course in 2021.",
        occurred_at="2021-01-01T00:00:00Z",
        occurred_precision="year",
    )
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    expect(entries(page)).to_have_count(6)
    entries(page).first.locator("summary").click()
    expect_menu_drawn(page)

    assert violations(page) == []
    # On phone too, nothing makes the page scroll sideways.
    assert page.evaluate(
        "document.documentElement.scrollWidth <= document.documentElement.clientWidth"
    ), "Activity scrolls sideways"
    capture(page, f"memory-activity-{theme}")
