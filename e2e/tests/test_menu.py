"""The menu, `<platform-nav>` from /design/nav.js from 640px up: every part
of the platform by name, from the top of the window to its bottom, each
part's pages under it, opened and closed in place and remembered, and the
pages of one application opened without a reload. The phone's tab bar is
unchanged until its own card. See "Navigation" in
High-level/docs/platform-architecture.md and section 3 of design/DESIGN.md.

Sizes and colours are compared with the token as the page resolves it, as
test_nav.py does."""

import json
import re
from pathlib import Path

from playwright.sync_api import Locator, Page, expect

from conftest import VIEWPORTS, capture, expect_menu_drawn, register_and_log_in

OPEN_KEY = "platform-nav-open"
# The parts in the menu's order, and Settings at the bottom.
PARTS = ["Home", "Dev flow", "Review", "Memory"]
# The pages of each part, in order, as infra/features.toml names Dev flow's
# and Review's and nav.js Memory's.
PAGES = {
    "Dev flow": [
        ("Needs you", "/devflow"),
        ("Running now", "/devflow/running"),
        ("Projects", "/devflow/projects"),
        ("Usage and history", "/devflow/usage"),
        ("Machines", "/devflow/machines"),
    ],
    "Review": [
        ("Study", "/review"),
        ("Cards", "/review/cards"),
        ("Decks", "/review/decks"),
    ],
    "Memory": [
        ("Profile", "/brain"),
        ("Rules", "/brain/rules"),
        ("Knowledge", "/brain/knowledge"),
        ("Now", "/brain/now"),
        ("History", "/brain/history"),
        ("Everything", "/brain/everything"),
        ("Timeline", "/brain/timeline"),
        ("Ask", "/brain/ask"),
    ],
}
PREFIX = {"Dev flow": "/devflow", "Review": "/review", "Memory": "/brain"}

RESOLVE = """([token, property]) => {
    const probe = document.createElement("div");
    probe.style.setProperty(property, `var(${token})`);
    document.body.append(probe);
    const value = getComputedStyle(probe).getPropertyValue(property);
    probe.remove();
    return value;
}"""


def resolve(page: Page, token: str, prop: str) -> str:
    return page.evaluate(RESOLVE, [token, prop])


def size(page: Page, token: str) -> float:
    return float(resolve(page, token, "width").removesuffix("px"))


def desktop(page: Page, height: int | None = None) -> None:
    width = VIEWPORTS["desktop"]["width"]
    page.set_viewport_size(
        {"width": width, "height": height or VIEWPORTS["desktop"]["height"]}
    )


def menu(page: Page) -> Locator:
    return page.locator("platform-nav .side")


def rows(page: Page) -> Locator:
    """The parts' rows, in order, Home, the features and Memory."""
    return menu(page).locator(".parts > li > .row")


def part(page: Page, name: str) -> Locator:
    """A part with pages: the button that opens and closes them. Its name is
    the part's, with ", needs you" after it while its dot shows, or how many
    need you while its number does."""
    return menu(page).get_by_role(
        "button", name=re.compile(rf"^{re.escape(name)}(, (\d+ )?needs? you)?$")
    )


def pages_of(page: Page, name: str) -> Locator:
    return part(page, name).locator("xpath=following-sibling::ul")


def page_link(page: Page, part_name: str, name: str) -> Locator:
    return pages_of(page, part_name).get_by_role("link", name=name, exact=True)


def drawn(page: Page) -> None:
    """Waits for the drawing after /api/nav has answered, with every part."""
    expect(rows(page)).to_have_count(len(PARTS))


def y_of(locator: Locator) -> float:
    """Where the element is. The menu draws itself anew whenever an attribute
    of it changes, so the element found can be gone before its box is read;
    then it is found again, in its new drawing."""
    for _ in range(20):
        expect(locator).to_be_visible()
        box = locator.bounding_box()
        if box is not None:
            return box["y"]
        locator.page.wait_for_timeout(50)
    raise AssertionError("the element never had a box")


def mark_the_window(page: Page) -> None:
    """A mark a reload would take away."""
    page.evaluate("window.e2eNotReloaded = true")


def not_reloaded(page: Page) -> bool:
    return page.evaluate("window.e2eNotReloaded === true")


def open_all(page: Page) -> None:
    """Every part open, as though the person had opened each, from the next
    page on."""
    page.evaluate(
        f"localStorage.setItem({json.dumps(OPEN_KEY)}, "
        f"{json.dumps(json.dumps({'open': list(PREFIX.values()), 'in': '/'}))})"
    )


def test_the_menu_names_every_part_from_top_to_bottom(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    drawn(page)

    height = page.viewport_size["height"]
    box = menu(page).bounding_box()
    assert box is not None
    assert box["x"] == 0 and box["y"] == 0
    assert box["height"] == height
    assert box["width"] == size(page, "--menu-w")
    style = menu(page).evaluate(
        """el => {
            const s = getComputedStyle(el);
            return {
                background: s.backgroundColor,
                widths: [s.borderTopWidth, s.borderRightWidth,
                         s.borderBottomWidth, s.borderLeftWidth],
                right: s.borderRightColor,
                radius: s.borderTopRightRadius,
            };
        }"""
    )
    assert style["background"] == resolve(page, "--surface", "background-color")
    assert style["widths"] == ["0px", "1px", "0px", "0px"]
    assert style["right"] == resolve(page, "--border", "color")
    assert style["radius"] == "0px"

    # The mark and "Platform" at the top, then every part by name, in order,
    # and Canary, a technical check, is not among them.
    brand = menu(page).get_by_role("link", name="Platform", exact=True)
    expect(brand).to_be_visible()
    expect(brand).to_have_attribute("href", "/")
    expect(rows(page)).to_have_text(PARTS)
    expect(page.locator("platform-nav")).not_to_contain_text("Canary")
    previous = y_of(brand)
    for row in rows(page).all():
        expect(row).to_be_visible()
        row_box = row.bounding_box()
        assert row_box is not None
        assert row_box["height"] == 44
        assert row_box["y"] > previous
        previous = row_box["y"]
        assert row.locator("svg").first.bounding_box()["width"] == 20
    # Home is a link, and marked: the page is the front page.
    home = rows(page).first
    expect(home).to_have_attribute("href", "/")
    expect(home).to_have_attribute("aria-current", "page")
    expect(home).to_have_class(re.compile(r"\bhere\b"))
    assert home.evaluate("el => getComputedStyle(el).backgroundColor") == resolve(
        page, "--text", "background-color"
    )
    for name in ["Dev flow", "Review", "Memory"]:
        expect(part(page, name)).to_have_attribute("aria-expanded", "false")

    # Settings and the theme button at the bottom, under the parts.
    settings = menu(page).get_by_role("link", name="Settings", exact=True)
    theme = menu(page).get_by_role("button", name=re.compile(r"^(Light|Dark) mode$"))
    expect(settings).to_be_visible()
    expect(settings).to_have_attribute("href", "/settings")
    expect(theme).to_be_visible()
    assert y_of(settings) > previous
    theme_box = theme.bounding_box()
    assert theme_box is not None
    assert theme_box["y"] > y_of(settings)
    assert height - (theme_box["y"] + theme_box["height"]) <= size(page, "--space-4")

    # The page starts beside the menu, at the top of the window.
    title = page.get_by_role("heading", level=1).bounding_box()
    assert title is not None
    assert title["x"] >= box["width"]
    assert title["y"] <= 40
    capture(page, "menu-home")


def test_settings_is_marked_at_the_bottom_on_its_page(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    page.goto("/settings")
    drawn(page)

    settings = menu(page).get_by_role("link", name="Settings", exact=True)
    expect(settings).to_have_attribute("aria-current", "page")
    expect(menu(page).locator("[aria-current]")).to_have_count(1)


def test_a_part_opens_and_closes_where_it_is(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    drawn(page)

    devflow = part(page, "Dev flow")
    expect(devflow).to_have_attribute("aria-expanded", "false")
    expect(pages_of(page, "Dev flow")).to_be_hidden()
    before = y_of(devflow)

    # A closed part, from another: its pages show, and it goes to the first.
    devflow.click()
    expect(page).to_have_url(f"{base_url}/devflow")
    drawn(page)
    expect(devflow).to_have_attribute("aria-expanded", "true")
    expect(pages_of(page, "Dev flow").get_by_role("link")).to_have_text(
        [name for name, _ in PAGES["Dev flow"]]
    )
    assert y_of(devflow) == before
    # The chevron points up while the part is open.
    chevron = devflow.locator(".chevron")
    assert chevron.evaluate("el => getComputedStyle(el).transform") != "none"
    capture(page, "menu-dev-flow-open")

    # Pressed again, it hides them and the page stays, without a reload.
    mark_the_window(page)
    devflow.click()
    expect(devflow).to_have_attribute("aria-expanded", "false")
    expect(pages_of(page, "Dev flow")).to_be_hidden()
    expect(page).to_have_url(f"{base_url}/devflow")
    assert not_reloaded(page)
    assert y_of(devflow) == before
    assert chevron.evaluate("el => getComputedStyle(el).transform") == "none"

    # Pressed while in the part, it opens and stays on the page.
    devflow.click()
    expect(devflow).to_have_attribute("aria-expanded", "true")
    expect(page).to_have_url(f"{base_url}/devflow")
    assert not_reloaded(page)
    assert y_of(devflow) == before


def test_a_part_below_an_open_one_stays_under_the_pointer(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow")
    drawn(page)
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "true")

    memory = part(page, "Memory")
    before = y_of(memory)
    memory.click()
    expect(page).to_have_url(f"{base_url}/brain")
    drawn(page)
    expect(memory).to_have_attribute("aria-expanded", "true")
    assert y_of(memory) == before


def test_opening_one_part_leaves_the_others_open(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow")
    drawn(page)
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "true")

    part(page, "Review").click()
    expect(page).to_have_url(f"{base_url}/review")
    drawn(page)
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "true")
    expect(part(page, "Review")).to_have_attribute("aria-expanded", "true")

    part(page, "Memory").click()
    expect(page).to_have_url(f"{base_url}/brain")
    drawn(page)
    for name in ["Dev flow", "Review", "Memory"]:
        expect(part(page, name)).to_have_attribute("aria-expanded", "true")
        expect(pages_of(page, name)).to_be_visible()


def test_the_menu_remembers_what_is_open(page: Page, invite_code: str, base_url: str):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow")
    drawn(page)
    # Coming into a part from another opens it.
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "true")

    # Across a reload: Review, opened here, and Dev flow, closed while in it,
    # stay as they were.
    part(page, "Review").click()
    page.goto("/devflow")
    drawn(page)
    expect(part(page, "Review")).to_have_attribute("aria-expanded", "true")
    part(page, "Dev flow").click()
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "false")
    page.reload()
    drawn(page)
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "false")
    expect(part(page, "Review")).to_have_attribute("aria-expanded", "true")
    expect(part(page, "Memory")).to_have_attribute("aria-expanded", "false")

    # Across a move from Dev flow to Memory: Memory opens as it is come into,
    # and the others are as they were.
    page_link(page, "Review", "Study").wait_for(state="visible")
    part(page, "Memory").click()
    expect(page).to_have_url(f"{base_url}/brain")
    drawn(page)
    expect(part(page, "Memory")).to_have_attribute("aria-expanded", "true")
    expect(part(page, "Review")).to_have_attribute("aria-expanded", "true")
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "false")

    # And back: coming into Dev flow from Memory opens it again.
    page.goto("/devflow/running")
    drawn(page)
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "true")
    expect(part(page, "Memory")).to_have_attribute("aria-expanded", "true")


def test_storage_that_is_blocked_only_remembers_nothing(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    page.add_init_script(
        """for (const name of ["localStorage", "sessionStorage"]) {
            Object.defineProperty(window, name, {
                get() { throw new DOMException("blocked", "SecurityError"); },
            });
        }"""
    )
    page.goto("/devflow")
    drawn(page)
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "true")
    part(page, "Dev flow").click()
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "false")


def test_every_page_in_the_menu_opens_and_is_marked(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    for part_name, pages in PAGES.items():
        page.goto(pages[0][1])
        drawn(page)
        expect(part(page, part_name)).to_have_attribute("aria-expanded", "true")
        for name, path in pages:
            link = page_link(page, part_name, name)
            expect(link).to_have_attribute("href", path)
            link.click()
            expect(page).to_have_url(f"{base_url}{path}")
            expect(link).to_have_attribute("aria-current", "page")
            # That link alone, of the whole menu.
            expect(menu(page).locator('[aria-current="page"]')).to_have_count(1)
            # The current part's row is inverted, and the page's on
            # --surface-3 at weight 600.
            expect(part(page, part_name)).to_have_class(re.compile(r"\bhere\b"))
            style = link.evaluate(
                "el => [getComputedStyle(el).backgroundColor,"
                " getComputedStyle(el).fontWeight]"
            )
            assert style == [resolve(page, "--surface-3", "background-color"), "600"]


def test_a_card_page_marks_projects(page: Page, invite_code: str, base_url: str):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    # A page under Projects, whose address names no page of the menu.
    page.goto("/devflow/projects/0190a4b2-0000-7000-8000-000000000001/cards/3")
    drawn(page)
    expect(page.locator("platform-nav")).to_have_attribute(
        "section", "/devflow/projects"
    )
    expect(page_link(page, "Dev flow", "Projects")).to_have_attribute(
        "aria-current", "page"
    )


def test_a_page_of_the_same_part_opens_without_a_reload(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    for part_name, pages in PAGES.items():
        page.goto(pages[0][1])
        drawn(page)
        mark_the_window(page)
        name, path = pages[-1]
        page_link(page, part_name, name).click()
        expect(page).to_have_url(f"{base_url}{path}")
        # No part has tabs: the page starts with its name.
        expect(page.get_by_role("heading", level=1)).to_have_text(name)
        assert not_reloaded(page), part_name
        # A press that asks for a new tab is left to the browser.
        first = page_link(page, part_name, pages[0][0])
        with page.context.expect_page() as opened:
            first.click(modifiers=["ControlOrMeta"])
        opened.value.close()
        expect(page).to_have_url(f"{base_url}{path}")


def test_the_menu_scrolls_and_its_bottom_stays(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    open_all(page)
    page.goto("/devflow")
    drawn(page)
    for name in PREFIX:
        expect(part(page, name)).to_have_attribute("aria-expanded", "true")
    capture(page, "menu-all-open")

    desktop(page, height=600)
    middle = menu(page).locator(".parts")
    settings = menu(page).get_by_role("link", name="Settings", exact=True)
    theme = menu(page).get_by_role("button", name=re.compile(r"^(Light|Dark) mode$"))
    assert middle.evaluate("el => el.scrollHeight > el.clientHeight")
    box = menu(page).bounding_box()
    assert box is not None and box["y"] == 0 and box["height"] == 600
    foot = theme.bounding_box()
    assert foot is not None and foot["y"] + foot["height"] <= 600
    expect(settings).to_be_in_viewport()

    # Scrolled to its end, the last page shows above the bottom, which stays.
    ask = page_link(page, "Memory", "Ask")
    middle.evaluate("el => { el.scrollTop = el.scrollHeight; }")
    expect(ask).to_be_in_viewport()
    assert y_of(ask) + 36 <= y_of(settings)
    assert theme.bounding_box() == foot
    # Only the menu scrolled, not the window.
    assert page.evaluate("window.scrollY") == 0

    # Drawn again, as a page of the same part opens, it keeps its scroll.
    scrolled = middle.evaluate("el => el.scrollTop")
    assert scrolled > 0
    page_link(page, "Dev flow", "Machines").evaluate("el => el.click()")
    expect(page).to_have_url(f"{base_url}/devflow/machines")
    expect(page_link(page, "Dev flow", "Machines")).to_have_attribute(
        "aria-current", "page"
    )
    assert middle.evaluate("el => el.scrollTop") == scrolled


def test_the_menu_works_from_the_keyboard(page: Page, invite_code: str, base_url: str):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow")
    drawn(page)
    mark_the_window(page)

    home = rows(page).first
    devflow = part(page, "Dev flow")
    home.focus()
    page.keyboard.press("Tab")
    expect(devflow).to_be_focused()
    page.keyboard.press("Enter")
    expect(devflow).to_have_attribute("aria-expanded", "false")
    expect(devflow).to_be_focused()
    page.keyboard.press("Space")
    expect(devflow).to_have_attribute("aria-expanded", "true")
    expect(devflow).to_be_focused()

    page.keyboard.press("Tab")
    expect(page_link(page, "Dev flow", "Needs you")).to_be_focused()
    page.keyboard.press("Tab")
    running = page_link(page, "Dev flow", "Running now")
    expect(running).to_be_focused()
    page.keyboard.press("Enter")
    expect(page).to_have_url(f"{base_url}/devflow/running")
    expect(running).to_have_attribute("aria-current", "page")
    # The page opened in place moves the focus to its title, as every page of
    # a part does, usePageArrival in @platform/ui, so a screen reader hears
    # where it is.
    expect(page.get_by_role("heading", level=1, name="Running now")).to_be_focused()
    assert not_reloaded(page)

    # On to the bottom: Settings and the theme are reached the same way.
    settings = menu(page).get_by_role("link", name="Settings", exact=True)
    settings.focus()
    page.keyboard.press("Tab")
    expect(
        menu(page).get_by_role("button", name=re.compile(r"^(Light|Dark) mode$"))
    ).to_be_focused()


def test_nothing_animates_when_the_menu_is_drawn(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    open_all(page)
    page.goto("/devflow")
    drawn(page)
    animations = """() => document.querySelector("platform-nav").shadowRoot
        .getAnimations({ subtree: true }).length"""
    assert page.evaluate(animations) == 0
    page_link(page, "Dev flow", "Machines").click()
    expect(page).to_have_url(f"{base_url}/devflow/machines")
    assert page.evaluate(animations) == 0

    # A press opens in 180ms, and not at all with reduced motion.
    part(page, "Review").evaluate(
        "el => el.closest('li').querySelector('ul').hidden = true"
    )
    page.emulate_media(reduced_motion="reduce")
    part(page, "Dev flow").click()
    part(page, "Dev flow").click()
    assert page.evaluate(animations) == 0
    page.emulate_media(reduced_motion="no-preference")
    part(page, "Dev flow").click()
    expect(part(page, "Dev flow")).to_have_attribute("aria-expanded", "false")
    part(page, "Dev flow").click()
    durations = page.evaluate(
        """() => document.querySelector("platform-nav").shadowRoot
            .getAnimations({ subtree: true })
            .map(a => a.effect.getTiming().duration)"""
    )
    assert durations == [180]


def test_the_phone_keeps_its_bar(page: Page, invite_code: str, base_url: str):
    page.set_viewport_size(VIEWPORTS["phone"])
    register_and_log_in(page, invite_code, base_url)
    expect_menu_drawn(page)

    expect(menu(page)).to_be_hidden()
    bar = page.locator("platform-nav .links")
    expect(bar).to_be_visible()
    expect(bar.get_by_role("link")).to_have_text(
        ["Home", "Dev flow", "Review", "Memory", "Settings"]
    )
    box = bar.bounding_box()
    assert box is not None
    assert box["y"] + box["height"] == page.viewport_size["height"]
    capture(page, "menu-phone-unchanged")


def test_a_page_from_the_endpoint_must_be_under_its_feature(
    page: Page, invite_code: str, base_url: str
):
    desktop(page)
    register_and_log_in(page, invite_code, base_url)
    sections = [
        {"name": "Its own", "path": "/desk"},
        {"name": "Under it", "path": "/desk/later"},
        {"name": "Another's", "path": "/devflow/projects"},
        {"name": "Sharing its start", "path": "/deskfoo"},
        {"name": "Offsite", "path": "//example.com/desk"},
        {"name": "", "path": "/desk/empty"},
        {"name": "No path"},
    ]
    answer = {
        "features": [{"name": "Desk", "path": "/desk", "sections": sections}],
    }
    page.route("**/api/nav", lambda route: route.fulfill(json=answer))
    page.reload()

    expect(rows(page)).to_have_text(["Home", "Desk", "Memory"])
    # Its pages, closed, since the page is not in it.
    expect(pages_of(page, "Desk").locator("a")).to_have_text(["Its own", "Under it"])


# How many things need you, #705: the numbers Dev flow's attention answer
# carries by page, drawn on its row, its pages, its tab and the phone's select.
# Its answer is routed here, so the numbers are the test's own; that Dev flow
# answers them is DevFlow.Tests' AttentionTests, and that the menu follows a
# merge is test_devflow.py's test_the_menu_follows_what_the_page_counts.

AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
DEVFLOW_ATTENTION = "**/devflow/api/attention"
# Three things wait for you and two workers are busy.
COUNTS = {"attention": True, "counts": {"/devflow": 3, "/devflow/running": 2}}


def answer_attention(page: Page, answer) -> None:
    page.unroute(DEVFLOW_ATTENTION)
    page.route(DEVFLOW_ATTENTION, lambda route: route.fulfill(json=answer))


def on_settings_with_dev_flow_open(
    page: Page, invite_code: str, base_url: str, answer
) -> None:
    """Logged in, on Settings, another part's page, with Dev flow's pages open
    in the menu and its attention answered with `answer`, from before the
    first page, so no real answer is remembered in its place."""
    answer_attention(page, answer)
    register_and_log_in(page, invite_code, base_url)
    page.evaluate(
        f"localStorage.setItem({json.dumps(OPEN_KEY)}, "
        f"{json.dumps(json.dumps({'open': ['/devflow'], 'in': '/settings'}))});"
        "sessionStorage.clear()"
    )
    page.goto("/settings")


def dev_flow_tab(page: Page) -> Locator:
    return page.locator("platform-nav .links > li > a[href='/devflow']")


def dev_flow_page(page: Page, path: str) -> Locator:
    """One of Dev flow's pages in the menu, by its path, whatever its name
    says now."""
    return pages_of(page, "Dev flow").locator(f"a[href='{path}']")


def style_of(locator: Locator, prop: str) -> str:
    return locator.evaluate("(el, prop) => getComputedStyle(el)[prop]", prop)


def menu_axe_violations(page: Page) -> list[dict]:
    """What axe finds wrong in the nav, its rows, tabs, pages and select."""
    page.add_script_tag(path=str(AXE))
    return page.evaluate(
        """() => axe.run({ include: [["platform-nav"]] }).then(result =>
            result.violations.map(v => ({ id: v.id, targets: v.nodes.map(n => n.target) })))"""
    )


def test_the_menu_shows_the_number_on_the_part_and_its_page(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    on_settings_with_dev_flow_open(page, invite_code, base_url, COUNTS)

    if viewport == "desktop":
        drawn(page)
        row = part(page, "Dev flow")
        number = row.locator(".count")
        expect(number).to_have_text("3")
        expect(row.locator(".dot")).to_have_count(0)
        expect(row).to_have_accessible_name("Dev flow, 3 need you")
        # Amber, 22px high, in the mono font, before the chevron.
        assert style_of(number, "backgroundColor") == resolve(
            page, "--accent", "background-color"
        )
        assert style_of(number, "color") == resolve(page, "--on-accent", "color")
        assert number.bounding_box()["height"] == 22
        assert "JetBrains Mono" in style_of(number, "fontFamily")
        assert number.bounding_box()["x"] < row.locator(".chevron").bounding_box()["x"]

        # Its pages: both numbers plain, in the mono font and --text-3.
        waiting = dev_flow_page(page, "/devflow")
        running = dev_flow_page(page, "/devflow/running")
        expect(waiting.locator(".num")).to_have_text("3")
        expect(running.locator(".num")).to_have_text("2")
        expect(waiting).to_have_accessible_name("Needs you, 3 need you")
        expect(running).to_have_accessible_name("Running now, 2 busy")
        for each in (waiting, running):
            num = each.locator(".num")
            assert style_of(num, "color") == resolve(page, "--text-3", "color")
            assert "JetBrains Mono" in style_of(num, "fontFamily")
        projects = dev_flow_page(page, "/devflow/projects")
        expect(projects.locator(".num")).to_have_count(0)
        expect(projects).to_have_accessible_name("Projects")
    else:
        # The phone's tab: the amber number on its icon's corner.
        tab = dev_flow_tab(page)
        number = tab.locator(".count")
        expect(number).to_have_text("3")
        expect(tab).to_have_accessible_name("Dev flow, 3 need you")
        assert style_of(number, "backgroundColor") == resolve(
            page, "--accent", "background-color"
        )
        icon = tab.locator("svg").first.bounding_box()
        box = number.bounding_box()
        assert box["x"] > icon["x"] + icon["width"] / 2
        assert box["y"] < icon["y"] + icon["height"] / 2
        assert (
            box["x"] + box["width"]
            <= tab.bounding_box()["x"] + tab.bounding_box()["width"]
        )
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "menu-count")
    # The words a reader hears hold the name that shows, and nothing else
    # axe minds, the number hidden from it.
    assert menu_axe_violations(page) == []

    # Past 99 it says "99+".
    answer_attention(page, {"attention": True, "counts": {"/devflow": 120}})
    page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")
    shown = part(page, "Dev flow") if viewport == "desktop" else dev_flow_tab(page)
    expect(shown.locator(".count")).to_have_text("99+")
    expect(shown).to_have_accessible_name("Dev flow, 120 need you")

    if viewport == "phone":
        # In Dev flow, the select of its pages carries them too.
        answer_attention(page, COUNTS)
        page.evaluate("sessionStorage.clear()")
        page.goto("/devflow/projects")
        select = page.locator("platform-nav #page-select")
        expect(select.locator("option")).to_have_text(
            [
                "Needs you (3)",
                "Running now (2)",
                "Projects",
                "Usage and history",
                "Machines",
            ]
        )
        expect(select).to_have_value("/devflow/projects")


def test_a_part_that_needs_you_without_a_number_has_the_dot(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    # A Claude login that is due: something needs you, nothing to count.
    on_settings_with_dev_flow_open(page, invite_code, base_url, {"attention": True})

    shown = part(page, "Dev flow") if viewport == "desktop" else dev_flow_tab(page)
    expect(shown.locator(".dot")).to_have_count(1)
    expect(shown.locator(".count")).to_have_count(0)
    expect(shown).to_have_accessible_name("Dev flow, needs you")
    if viewport == "desktop":
        expect(pages_of(page, "Dev flow").locator(".num")).to_have_count(0)

        # Busy workers alone are no number on the part: they need nobody.
        answer_attention(page, {"attention": True, "counts": {"/devflow/running": 2}})
        page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")
        expect(dev_flow_page(page, "/devflow/running").locator(".num")).to_have_text(
            "2"
        )
        expect(shown.locator(".count")).to_have_count(0)
        expect(shown.locator(".dot")).to_have_count(1)
        expect(dev_flow_page(page, "/devflow").locator(".num")).to_have_count(0)

    # Nothing needs you, though a worker is busy: no dot, no number on it.
    answer_attention(page, {"attention": False, "counts": {"/devflow/running": 1}})
    page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")
    expect(shown.locator(".dot")).to_have_count(0)
    expect(shown.locator(".count")).to_have_count(0)
    expect(shown).to_have_accessible_name("Dev flow")


def test_counts_that_are_not_whole_numbers_or_not_the_features_own_are_ignored(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    answer = {
        "attention": True,
        "counts": {
            "/devflow": -3,
            "/devflow/running": "2",
            "/devflow/projects": 2.5,
            "/devflow/usage": 0,
            "/review": 4,
            "/devflowx": 5,
            "//example.com/devflow": 6,
        },
    }
    on_settings_with_dev_flow_open(page, invite_code, base_url, answer)

    shown = part(page, "Dev flow") if viewport == "desktop" else dev_flow_tab(page)
    # The answer still says something needs you, so the dot, and no number
    # anywhere: none of them is a whole number from 1 of Dev flow's own.
    expect(shown.locator(".dot")).to_have_count(1)
    expect(page.locator("platform-nav .count:visible")).to_have_count(0)
    expect(page.locator("platform-nav .num:visible")).to_have_count(0)
    expect(shown).to_have_accessible_name("Dev flow, needs you")
    review = (
        menu(page).locator(".parts > li > .row")
        if viewport == "desktop"
        else page.locator("platform-nav .links > li > a")
    ).filter(has=page.locator(".label", has_text=re.compile("^Review(,|$)")))
    expect(review).to_have_accessible_name("Review")

    # Counts that are not an object at all are left out the same way.
    answer_attention(page, {"attention": True, "counts": [3, 2]})
    page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")
    expect(shown.locator(".dot")).to_have_count(1)
    expect(page.locator("platform-nav .count:visible")).to_have_count(0)

    # And a good one among bad ones still shows.
    answer_attention(
        page,
        {
            "attention": True,
            "counts": {"/devflow": 2, "/review": 9, "/devflow/running": -1},
        },
    )
    page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")
    expect(shown.locator(".count")).to_have_text("2")
    expect(page.locator("platform-nav .count:visible")).to_have_count(1)
    expect(page.locator("platform-nav .num:visible")).to_have_count(
        1 if viewport == "desktop" else 0
    )
