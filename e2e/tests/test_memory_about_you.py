"""About you, the memory centre's first page: what is going on now, who you
are and how to work with you, read from the top in three parts, each category
saying what it is for. Going on now is on it, with anything nothing has
supported for sixty days flagged and one press to say it still holds, and Now
is no longer a page of its own. See "The memory centre" in Brain/README.md
and "Claim versus record" in Brain/docs/knowledge-model.md."""

import re
from datetime import UTC, datetime, timedelta

from playwright.sync_api import Locator, Page, expect

from conftest import capture, expect_menu_drawn, register_and_log_in

LEDE = "What the platform and its agents believe about you. Correct anything that is wrong."

# The parts in order, each with its line and its categories with theirs.
PARTS = [
    (
        "Right now",
        "What is true at the moment, and may change.",
        [
            (
                "Going on now",
                "True now. You are asked again if nothing supports it for 60 days.",
            )
        ],
    ),
    (
        "Who you are",
        "What stays true for a long time. Agents weigh their advice against it.",
        [
            ("Identity", "Facts about you that rarely change."),
            ("Goals", "Where you are heading."),
            ("Values", "What you choose when two good things pull apart."),
            ("Interests", "What you like to spend time on."),
        ],
    ),
    (
        "How to work with you",
        "How you want things made, and how you work. Your rules are the firm part.",
        [
            ("Preferences", "How you want things written and built."),
            ("How you work", "How you plan, build and learn."),
        ],
    ),
]
CATEGORIES = [name for _, _, categories in PARTS for name, _ in categories]


def open_about_you(page: Page, invite_code: str, base_url: str) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto("/brain")
    expect(page.get_by_role("heading", level=1)).to_have_text("About you")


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


def part(page: Page, title: str) -> Locator:
    return page.get_by_role("main").get_by_role("article", name=title)


def category(page: Page, name: str) -> Locator:
    return page.get_by_role("main").get_by_role("region", name=name, exact=True)


def entry(scope: Locator, text: str) -> Locator:
    return scope.get_by_role("listitem").filter(has_text=text)


def add_profile(page: Page, category_key: str, content: str) -> None:
    call(
        page,
        "POST",
        "/items",
        {"kind": "profile", "category": category_key, "content": content},
    )


def stage(page: Page) -> None:
    """A profile with every category but Interests filled, and what is going
    on now, one of it old enough to ask again."""
    for key, content in [
        ("identity", "A computer science student in Uppsala"),
        ("goals", "A strong internship by the summer"),
        ("goals", "Finish the degree with a thesis on databases"),
        ("values", "Honesty over comfort"),
        ("preferences", "Answers short, with the reasoning after the answer"),
        ("working_style", "Long focused blocks in the morning, meetings after lunch"),
    ]:
        add_profile(page, key, content)
    call(page, "POST", "/items", {"kind": "state", "content": "Learning Rust"})
    call(
        page,
        "POST",
        "/items",
        {
            "kind": "state",
            "content": "Finishing the thesis draft before the January deadline",
            "occurred_at": (datetime.now(UTC) - timedelta(days=90)).isoformat(),
        },
    )


def test_about_you_reads_in_three_parts(page: Page, invite_code: str, base_url: str):
    open_about_you(page, invite_code, base_url)
    main = page.get_by_role("main", name="About you")
    expect(main.get_by_text(LEDE, exact=True)).to_be_visible()
    expect(page).to_have_title("About you · Memory · Platform")

    # The parts, in order, each its heading and its line, then its
    # categories, in order, each its name and its line.
    expect(main.get_by_role("heading", level=2)).to_have_text(
        [title for title, _, _ in PARTS]
    )
    for title, line, categories in PARTS:
        here = part(page, title)
        expect(here.get_by_text(line, exact=True)).to_be_visible()
        expect(here.get_by_role("heading", level=3)).to_have_text(
            [name for name, _ in categories]
        )
        for name, category_line in categories:
            expect(
                category(page, name).get_by_text(category_line, exact=True)
            ).to_be_visible()

    rules = part(page, "How to work with you").get_by_role(
        "link", name="Your rules", exact=True
    )
    expect(rules).to_have_attribute("href", "/brain/rules")
    rules.click()
    expect(page).to_have_url(f"{base_url}/brain/rules")
    expect(page.get_by_role("heading", level=1)).to_have_text("Rules")


def test_an_empty_category_says_so(page: Page, invite_code: str, base_url: str):
    open_about_you(page, invite_code, base_url)
    add_profile(page, "goals", "A strong internship by the summer")
    add_profile(page, "goals", "Finish the degree")
    page.reload()

    goals = category(page, "Goals")
    expect(goals.get_by_role("listitem")).to_have_count(2)
    expect(goals.get_by_text("Nothing here yet.")).to_have_count(0)
    for name in CATEGORIES:
        if name == "Goals":
            continue
        empty = category(page, name)
        expect(empty.get_by_text("Nothing here yet.", exact=True)).to_be_visible()
        expect(empty.get_by_role("listitem")).to_have_count(0)
    # Each stays in its place: every category is listed, in its order.
    expect(page.get_by_role("main").get_by_role("heading", level=3)).to_have_text(
        CATEGORIES
    )

    # The links under the header count each and jump to it.
    links = page.get_by_role("navigation", name="Categories").get_by_role("link")
    expect(links).to_have_text(
        [f"{name} {2 if name == 'Goals' else 0}" for name in CATEGORIES]
    )
    links.filter(has_text="Goals").click()
    expect(page).to_have_url(f"{base_url}/brain#about-goals")
    expect(goals).to_be_in_viewport()


def test_going_on_now_is_on_about_you(page: Page, invite_code: str, base_url: str):
    open_about_you(page, invite_code, base_url)
    now = category(page, "Going on now")
    expect(part(page, "Right now").get_by_role("region")).to_have_count(1)

    # A state added there shows under Right now, confirmed today.
    now.get_by_role("button", name="Add", exact=True).click()
    form = now.get_by_role("form", name="Add what is going on")
    form.get_by_label("What is going on").fill("Writing the memory centre's About you")
    form.get_by_role("button", name="Save", exact=True).click()
    expect(form).to_be_hidden()
    added = entry(now, "Writing the memory centre's About you")
    expect(added.get_by_text("Confirmed today", exact=True)).to_be_visible()
    expect(added.get_by_text("Confirmed today", exact=True)).to_have_css(
        "font-family", re.compile("JetBrains Mono")
    )
    expect(added.get_by_text("Still true?")).to_have_count(0)
    page.reload()
    expect(
        entry(now, "Writing the memory centre's About you").get_by_text(
            "Confirmed today", exact=True
        )
    ).to_be_visible()

    # One nothing has supported for sixty days is flagged, and one press of
    # Still true confirms it.
    call(
        page,
        "POST",
        "/items",
        {
            "kind": "state",
            "content": "Finishing the thesis draft",
            "occurred_at": (datetime.now(UTC) - timedelta(days=90)).isoformat(),
        },
    )
    page.reload()
    old = entry(now, "Finishing the thesis draft")
    expect(old.get_by_text("Still true?", exact=True)).to_be_visible()
    expect(old.get_by_text("Confirmed today")).to_have_count(0)

    old.get_by_role("button", name="Still true", exact=True).click()

    expect(old.get_by_text("Still true?")).to_have_count(0)
    expect(old.get_by_role("button", name="Still true")).to_have_count(0)
    expect(old.get_by_text("Confirmed today", exact=True)).to_be_visible()
    page.reload()
    held = entry(now, "Finishing the thesis draft")
    expect(held.get_by_text("Confirmed today", exact=True)).to_be_visible()
    expect(held.get_by_text("Still true?")).to_have_count(0)


def test_now_is_no_longer_a_page(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_about_you(page, invite_code, base_url)
    expect_menu_drawn(page)

    # The menu lists About you where Profile was, and no Now.
    if viewport == "desktop":
        pages = page.locator("platform-nav .side ul.pages").get_by_role("link")
        expect(pages.first).to_have_text("About you")
        expect(pages.first).to_have_attribute("href", "/brain")
        expect(pages.filter(has_text=re.compile(r"^(Now|Profile)$"))).to_have_count(0)
    else:
        options = (
            page.locator("platform-nav")
            .get_by_label("Page", exact=True)
            .locator("option")
        )
        expect(options.first).to_have_text("About you")
        expect(options.filter(has_text=re.compile(r"^(Now|Profile)$"))).to_have_count(0)

    page.goto("/brain/now")

    # Not forwarded: Memory's not found, at the address asked for.
    expect(page).to_have_url(f"{base_url}/brain/now")
    expect(page.get_by_role("heading", level=1)).to_have_text("Not found")
    expect(page.get_by_text("There is no such section", exact=True)).to_be_visible()


def test_about_you_looks_right(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_about_you(page, invite_code, base_url)
    stage(page)
    page.reload()
    expect(
        entry(category(page, "Going on now"), "Finishing the thesis draft")
    ).to_be_visible()
    expect(
        category(page, "Interests").get_by_text("Nothing here yet.", exact=True)
    ).to_be_visible()
    expect_menu_drawn(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "about-you")
