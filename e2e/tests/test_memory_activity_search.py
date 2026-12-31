"""Activity's search, and an entry's page under Activity: a search over every
entry the brain holds at Activity's top, by its words or its evidence, retired
and replaced ones when asked for, narrowed by kind and subject, its results in
place of the events; and each entry's page, at /brain/activity/<id>, saying
where it came from and why, where it is corrected, retired, brought back or
marked as contradicting another. Everything is no longer a page. See "The
memory centre" in Brain/README.md, and "Nothing is destroyed, and only the
owner retires" and "Editing changes provenance, and every edit records a
judgment" in Brain/docs/trust-model.md."""

import re
from datetime import UTC, datetime, timedelta
from pathlib import Path

import pytest
from playwright.sync_api import Locator, Page, expect

from conftest import capture, expect_menu_drawn, register_and_log_in

THEMES = ["light", "dark"]
AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
STORAGE_KEY = "platform-theme"


def open_activity(page: Page, invite_code: str, base_url: str) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto("/brain/activity")
    expect(page.get_by_role("heading", level=1)).to_have_text("Activity")


def main(page: Page) -> Locator:
    return page.get_by_role("main")


def search_row(page: Page) -> Locator:
    return main(page).get_by_role("search", name="Search Memory")


def search_for(page: Page, words: str) -> None:
    search_row(page).get_by_label("Search", exact=True).fill(words)


def include_retired(page: Page) -> Locator:
    return search_row(page).get_by_role("switch", name="Include retired")


def results(page: Page) -> Locator:
    return main(page).get_by_role("list", name="Results")


def result(page: Page, text: str) -> Locator:
    return (
        results(page)
        .get_by_role("listitem")
        .filter(has=page.get_by_role("link", name=text, exact=True))
    )


def entries(page: Page) -> Locator:
    """Each result's entry, the link to its page."""
    return results(page).get_by_role("listitem").get_by_role("link")


def meta(found: Locator) -> Locator:
    """A result's kind, where it belongs, how it stands and its Agent badge."""
    return found.locator("p").last


def toast(page: Page, text: str) -> Locator:
    return page.get_by_role("status").filter(has_text=text)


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


def add(page: Page, body: dict) -> dict:
    return call(page, "POST", "/items", body)


def rule(page: Page, text: str) -> dict:
    return add(page, {"kind": "rule", "content": text})


def decision(page: Page, text: str) -> dict:
    return add(
        page,
        {"kind": "decision", "content": text, "details": {"reasoning": "Because."}},
    )


def one_of_each(page: Page) -> dict:
    """A profile entry, a rule, a level, a state, a history entry and a
    decision, entered through the API the sections use. Returns the state."""
    call(page, "POST", "/topics", {"name": "Rust"})
    add(
        page,
        {
            "kind": "profile",
            "category": "values",
            "content": "Honesty over comfort",
            "topics": ["rust"],
        },
    )
    rule(page, "Answer in English")
    add(page, {"kind": "topic_level", "topic": "rust", "value": "working"})
    state = add(page, {"kind": "state", "content": "Writing the thesis"})
    add(
        page,
        {
            "kind": "history",
            "content": "Took the compilers course",
            "occurred_at": "2023-09-01T00:00:00Z",
            "occurred_precision": "month",
        },
    )
    decision(page, "Keep the brain its own service")
    return state


def open_entry(page: Page, text: str) -> None:
    """Finds the entry by its words and opens its page from the results."""
    search_for(page, text)
    result(page, text).get_by_role("link", name=text, exact=True).click()
    expect(
        main(page).get_by_role("heading", name=text, level=1, exact=True)
    ).to_be_visible()


def section(page: Page, title: str) -> Locator:
    return main(page).get_by_role("region", name=title)


def head(page: Page) -> Locator:
    """The entry's text and its state, beside it."""
    return main(page).get_by_role("heading", level=1).locator("..")


def where_you_are(page: Page) -> Locator:
    return main(page).get_by_role("navigation", name="Where you are")


def test_activity_search_finds_any_entry(page: Page, invite_code: str, base_url: str):
    open_activity(page, invite_code, base_url)
    state = one_of_each(page)
    # Confirming records an event whose evidence says so: the word is in
    # the evidence behind the entry and not in the entry itself.
    call(page, "POST", f"/items/{state['id']}/confirm")
    retired = rule(page, "Keep answers short")
    call(page, "POST", f"/items/{retired['id']}/retire")
    first = rule(page, "Be brief")
    call(
        page,
        "POST",
        f"/items/{first['id']}/edit",
        {"kind": "rule", "content": "Be brief, always"},
    )
    page.reload()
    # With nothing in it, the events show, and no results.
    expect(main(page).get_by_role("tablist", name="Who")).to_be_visible()
    expect(results(page)).to_have_count(0)

    # Words in the evidence find the entry, in place of the events.
    search_for(page, "confirmed")
    expect(entries(page)).to_have_text(["Writing the thesis"])
    found = result(page, "Writing the thesis")
    expect(found.locator("mark")).to_have_text(["Confirmed"])
    expect(found).to_contain_text('Confirmed by hand: "Writing the thesis"')
    expect(main(page).get_by_role("tablist", name="Who")).to_have_count(0)
    count = main(page).get_by_text("1 entry", exact=True)
    expect(count).to_be_visible()
    expect(count).to_have_css("font-family", re.compile("JetBrains Mono"))
    expect(page).to_have_url(re.compile(r"/brain/activity\?q=confirmed$"))
    # Words in the entry find it too.
    search_for(page, "compilers")
    expect(entries(page)).to_have_text(["Took the compilers course"])
    # A word nothing holds finds nothing, and says so.
    search_for(page, "zeppelin")
    expect(main(page).get_by_text("Nothing matches")).to_be_visible()

    # Every kind, with its kind and where it belongs.
    search_for(page, "")
    kind = search_row(page).get_by_label("Kind", exact=True)
    for word, text, place in [
        ("About you", "Honesty over comfort", "About you · Values"),
        ("Rule", "Be brief, always", "Rules"),
        ("Level", "Level for Rust: working", "Knowledge · Rust"),
        ("Going on now", "Writing the thesis", "About you · Going on now"),
        ("History", "Took the compilers course", "History"),
        ("Decision", "Keep the brain its own service", "History"),
    ]:
        kind.select_option(label=word)
        found = result(page, text)
        expect(found).to_have_count(1)
        expect(meta(found)).to_have_text(f"{word}{place}")

    # Retired and replaced entries only when asked for.
    kind.select_option(label="Any")
    search_for(page, "brief")
    expect(entries(page)).to_have_text(["Be brief, always"])
    include_retired(page).check()
    expect(page).to_have_url(re.compile(r"/brain/activity\?q=brief&retired=1$"))
    expect(entries(page)).to_have_text(["Be brief, always", "Be brief"])
    expect(result(page, "Be brief").get_by_text("Replaced")).to_be_visible()
    search_for(page, "short")
    expect(entries(page)).to_have_text(["Keep answers short"])
    expect(result(page, "Keep answers short").get_by_text("Retired")).to_be_visible()
    include_retired(page).uncheck()
    expect(main(page).get_by_text("Nothing matches")).to_be_visible()

    # Kind and subject narrow it.
    search_for(page, "")
    subject = search_row(page).get_by_label("Subject", exact=True)
    subject.select_option(label="Rust")
    expect(entries(page)).to_have_text(
        ["Level for Rust: working", "Honesty over comfort"]
    )
    kind.select_option(label="About you")
    expect(entries(page)).to_have_text(["Honesty over comfort"])
    subject.select_option(label="Any")
    kind.select_option(label="Rule")
    expect(entries(page)).to_have_text(["Be brief, always", "Answer in English"])

    # Clearing it shows the events again.
    search_row(page).get_by_role("button", name="Clear", exact=True).click()
    expect(page).to_have_url(f"{base_url}/brain/activity")
    expect(main(page).get_by_role("tablist", name="Who")).to_be_visible()
    expect(results(page)).to_have_count(0)


def test_a_state_not_confirmed_for_sixty_days_is_found_as_still_true(
    page: Page, invite_code: str, base_url: str
):
    open_activity(page, invite_code, base_url)
    said = datetime.now(UTC) - timedelta(days=90)
    add(
        page,
        {
            "kind": "state",
            "content": "Finishing the draft",
            "occurred_at": said.isoformat(),
        },
    )
    page.reload()

    search_for(page, "draft")
    expect(
        result(page, "Finishing the draft").get_by_text("Still true?")
    ).to_be_visible()


def test_an_entrys_page_is_under_activity(page: Page, invite_code: str, base_url: str):
    open_activity(page, invite_code, base_url)
    call(page, "POST", "/topics", {"name": "Rust"})
    made = add(
        page,
        {
            "kind": "profile",
            "category": "values",
            "content": "Honesty over comfort",
            "topics": ["rust"],
            "entities": ["Uppsala"],
        },
    )
    page.reload()

    # Where it came from and why.
    open_entry(page, "Honesty over comfort")
    expect(page).to_have_url(
        f"{base_url}/brain/activity/{made['id']}?q=Honesty+over+comfort"
    )
    expect(where_you_are(page)).to_have_text(re.compile(r"^Activity"))
    facts = main(page).get_by_role("list", name="Facts")
    expect(facts).to_contain_text("About you")
    expect(facts).to_contain_text("Profile store")
    expect(facts).to_contain_text("Entered by hand")
    expect(facts).to_have_css("font-family", re.compile("JetBrains Mono"))
    expect(head(page).get_by_text("Active", exact=True)).to_be_visible()
    about = main(page).get_by_role("list", name="About")
    expect(about).to_contain_text("Rust")
    expect(about).to_contain_text("Uppsala")
    why = section(page, "Why the brain holds this")
    expect(why.get_by_role("listitem")).to_have_count(1)
    line = why.get_by_role("listitem")
    expect(line).to_contain_text("You entered this")
    expect(line).to_contain_text('Entered by hand as profile: "Honesty over comfort"')
    expect(line).to_contain_text("From the memory centre")
    expect(line).to_contain_text(
        re.compile(r"\d{1,2} [A-Z][a-z]{2} \d{4}, \d{2}:\d{2}")
    )
    # One version, so no list of them.
    expect(section(page, "Versions")).to_have_count(0)
    # The path back keeps the search.
    where_you_are(page).get_by_role("link", name="Activity", exact=True).click()
    expect(page).to_have_url(f"{base_url}/brain/activity?q=Honesty+over+comfort")
    expect(entries(page)).to_have_text(["Honesty over comfort"])

    # Correcting, retiring and bringing back, with its versions.
    page.goto(f"/brain/activity/{made['id']}")
    panel = main(page)
    expect(
        panel.get_by_role("heading", name="Honesty over comfort", level=1)
    ).to_be_visible()
    panel.get_by_role("button", name="Edit", exact=True).click()
    field = panel.get_by_label("Entry", exact=True)
    expect(field).to_have_value("Honesty over comfort")
    field.fill("Honesty, said kindly")
    panel.get_by_role("button", name="Save", exact=True).click()
    expect(toast(page, "Entry saved")).to_be_visible()
    expect(
        panel.get_by_role("heading", name="Honesty, said kindly", level=1)
    ).to_be_visible()
    expect(page).to_have_url(re.compile(r"/brain/activity/[0-9a-f-]{36}$"))
    versions = section(page, "Versions").get_by_role("listitem")
    expect(versions).to_have_count(2)
    expect(versions.first).to_contain_text("Honesty over comfort")

    panel.get_by_role("button", name="Retire", exact=True).click()
    dialog = page.get_by_role("dialog", name="Retire this entry?")
    expect(
        dialog.get_by_text(
            "It stops being used. It stays in Activity, where you can bring it back."
        )
    ).to_be_visible()
    dialog.get_by_role("button", name="Retire entry", exact=True).click()
    expect(dialog).to_be_hidden()
    expect(toast(page, "Entry retired")).to_be_visible()
    expect(head(page).get_by_text("Retired", exact=True)).to_be_visible()
    expect(panel.get_by_role("button", name="Edit", exact=True)).to_have_count(0)
    why = section(page, "Why the brain holds this")
    expect(why).to_contain_text("You retired this")

    panel.get_by_role("button", name="Bring back", exact=True).click()
    expect(toast(page, "Entry brought back")).to_be_visible()
    expect(head(page).get_by_text("Active", exact=True)).to_be_visible()
    expect(why).to_contain_text("You brought this back")

    # The earlier version is replaced: it can be read, and offers nothing.
    section(page, "Versions").get_by_role(
        "link", name="Honesty over comfort", exact=True
    ).click()
    expect(page).to_have_url(f"{base_url}/brain/activity/{made['id']}")
    expect(head(page).get_by_text("Replaced", exact=True)).to_be_visible()
    for name in ["Edit", "Retire", "Bring back"]:
        expect(panel.get_by_role("button", name=name, exact=True)).to_have_count(0)
    related = section(page, "Related")
    expect(related).to_contain_text("Replaced by")
    expect(related.get_by_role("link", name="Honesty, said kindly")).to_be_visible()

    # Contradictions, marked and taken back.
    decision(page, "Write the brain in Python")
    decision(page, "Write the brain in Rust")
    page.goto("/brain/activity")
    open_entry(page, "Write the brain in Python")
    panel.get_by_role("button", name="Mark as contradicting…", exact=True).click()
    form = panel.get_by_role("form", name="Mark as contradicting…")
    form.get_by_label("Contradicting decision", exact=True).select_option(
        label="Write the brain in Rust"
    )
    form.get_by_role("button", name="Save", exact=True).click()
    expect(form).to_be_hidden()
    expect(toast(page, "Marked as contradicting")).to_be_visible()
    related = section(page, "Related")
    expect(related).to_contain_text("Contradicts")
    other = related.get_by_role("link", name="Write the brain in Rust")
    # It reads from the other side too.
    other.click()
    expect(page).to_have_url(re.compile(r"/brain/activity/[0-9a-f-]{36}"))
    related = section(page, "Related")
    expect(
        related.get_by_role("link", name="Write the brain in Python")
    ).to_be_visible()
    related.get_by_role("button", name="Take back", exact=True).click()
    expect(toast(page, "Contradiction taken back")).to_be_visible()
    expect(section(page, "Related")).to_have_count(0)
    page.reload()
    expect(section(page, "Related")).to_have_count(0)


def test_everything_is_no_longer_a_page(page: Page, invite_code: str, base_url: str):
    open_activity(page, invite_code, base_url)
    made = rule(page, "Answer in English")

    page.goto("/brain/everything")
    expect(page).to_have_url(f"{base_url}/brain/everything")
    expect(page.get_by_role("heading", level=1)).to_have_text("Not found")
    expect(page.get_by_text("There is no such section", exact=True)).to_be_visible()
    pages = page.locator("platform-nav .side ul.pages").get_by_role("link")
    expect(pages.filter(has_text="Everything")).to_have_count(0)

    # An entry's old address is not forwarded: it is not found, as any
    # address below a section that has no pages there is.
    answer = page.goto(f"/brain/everything/{made['id']}")
    assert answer is not None and answer.status == 404
    expect(page).to_have_url(f"{base_url}/brain/everything/{made['id']}")
    expect(page.get_by_text("Not Found")).to_be_visible()

    page.goto(f"/brain/activity/{made['id']}")
    expect(
        main(page).get_by_role("heading", name="Answer in English", level=1)
    ).to_be_visible()


def test_nothing_on_the_page_is_called_delete(
    page: Page, invite_code: str, base_url: str
):
    open_activity(page, invite_code, base_url)
    one_of_each(page)
    page.reload()
    include_retired(page).check()
    expect(entries(page)).to_have_count(6)
    panel = main(page)

    def no_delete() -> None:
        # The text, and every name and label in the markup.
        assert "delete" not in panel.inner_text().lower()
        assert "delete" not in panel.inner_html().lower()

    no_delete()
    open_entry(page, "Keep the brain its own service")
    no_delete()
    panel.get_by_role("button", name="Retire", exact=True).click()
    dialog = page.get_by_role("dialog", name="Retire this entry?")
    expect(dialog).to_be_visible()
    assert "delete" not in dialog.inner_html().lower()


def scrolls_sideways(page: Page) -> bool:
    return not page.evaluate(
        "() => document.documentElement.scrollWidth <= window.innerWidth"
    )


def test_on_phone_the_search_does_not_scroll_sideways(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size({"width": 390, "height": 844})
    open_activity(page, invite_code, base_url)
    one_of_each(page)
    long = (
        "A rule long enough that it has to wrap on a phone screen, since a result"
        " shows its entry whole: supercalifragilisticexpialidociouslylongword"
    )
    rule(page, long)
    page.reload()

    # The search row wraps on phone.
    assert not scrolls_sideways(page), "Activity scrolls sideways"
    search_for(page, "wrap")
    expect(entries(page)).to_have_text([long])
    include_retired(page).check()
    search_for(page, "")
    expect(entries(page)).to_have_count(7)
    expect(meta(result(page, "Answer in English"))).to_have_text("RuleRules")
    assert not scrolls_sideways(page), "the results scroll sideways"
    assert results(page).evaluate("e => e.scrollWidth <= e.clientWidth"), (
        "the results are wider than their list"
    )

    open_entry(page, "Honesty over comfort")
    assert not scrolls_sideways(page), "an entry's page scrolls sideways"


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
def test_the_search_and_an_entrys_page_pass_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    open_activity(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    held = one_of_each(page)
    decision(page, "Write the brain in Rust")
    retired = rule(page, "Keep answers short")
    call(page, "POST", f"/items/{retired['id']}/retire")
    said = datetime.now(UTC) - timedelta(days=90)
    add(
        page,
        {
            "kind": "state",
            "content": "Finishing the draft",
            "occurred_at": said.isoformat(),
        },
    )
    call(page, "POST", f"/items/{held['id']}/confirm")
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    include_retired(page).check()
    expect(entries(page)).to_have_count(9)

    rested(page)
    assert violations(page) == []
    capture(page, f"memory-activity-search-all-{theme}")

    search_for(page, "brain")
    expect(entries(page)).to_have_text(
        ["Write the brain in Rust", "Keep the brain its own service"]
    )
    expect(results(page).locator("mark").first).to_be_visible()

    rested(page)
    assert violations(page) == []
    if theme == "light":
        capture(page, "activity-search")
    else:
        capture(page, f"memory-activity-search-{theme}")

    search_for(page, "")
    open_entry(page, "Keep the brain its own service")
    expect(section(page, "Why the brain holds this")).to_be_visible()

    rested(page)
    assert violations(page) == []
    if theme == "light":
        capture(page, "entry-page")
    else:
        capture(page, f"memory-entry-page-{theme}")

    # And with the form open, which asks for the other decision.
    main(page).get_by_role("button", name="Mark as contradicting…", exact=True).click()
    expect(
        main(page).get_by_role("form", name="Mark as contradicting…")
    ).to_be_visible()
    assert violations(page) == []
