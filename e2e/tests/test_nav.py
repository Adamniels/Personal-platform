"""The shared nav bar, `<platform-nav>` from /design/nav.js, on the core's
pages: the menu and the top bar on desktop, the top bar and the tab bar on
phone, and the page shell from /design/page.css around them. See
"Navigation" in High-level/docs/platform-architecture.md and sections 2 and
3 of design/DESIGN.md.

Colours and sizes are compared with the token as the same page resolves it,
as test_gallery.py does, so no value is written here: a change to tokens.css
changes both sides, and only a bar that stops using its token fails."""

import contextlib
import re
from pathlib import Path

import pytest
from playwright.sync_api import Error as PlaywrightError
from playwright.sync_api import Locator, Page, expect

from conftest import VIEWPORTS, WIDE, capture, register_and_log_in

THEMES = ["light", "dark"]
TOKENS = Path(__file__).parents[2] / "design/tokens.css"
AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
STORAGE_KEY = "platform-theme"
# The links of a fresh account: the two the bar holds itself and the features
# in the menu, in registry order, which infra/features.toml makes Dev flow and
# Review, Canary being out of the menu.
FEATURES = ["Dev flow", "Review"]
LINKS = ["Home", "Memory", *FEATURES]
# The pages the shell is measured on: the core's, the brain's and two
# features', each a frontend of its own around the same bar.
SHELL_PAGES = ["/", "/brain", "/review", "/devflow"]
# Wide desktop widths, at which the shell is measured.
WIDE_WIDTHS = [1440, 1920]
# The icons a link may draw, as lucide-react 1.72.0's icons/<name>.mjs gives
# them without their React keys: what nav.js must draw, written here apart
# from it so a test catches a copy that drifts.
LUCIDE = {
    "house": [
        ["path", {"d": "M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8"}],
        [
            "path",
            {
                "d": "M3 10a2 2 0 0 1 .709-1.528l7-6a2 2 0 0 1 2.582 0l7 6A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"
            },
        ],
    ],
    "database": [
        ["ellipse", {"cx": "12", "cy": "5", "rx": "9", "ry": "3"}],
        ["path", {"d": "M3 5V19A9 3 0 0 0 21 19V5"}],
        ["path", {"d": "M3 12A9 3 0 0 0 21 12"}],
    ],
    "box": [
        [
            "path",
            {
                "d": "M21 8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z"
            },
        ],
        ["path", {"d": "m3.3 7 8.7 5 8.7-5"}],
        ["path", {"d": "M12 22V12"}],
    ],
    "bird": [
        ["path", {"d": "M16 7h.01"}],
        ["path", {"d": "M3.4 18H12a8 8 0 0 0 8-8V7a4 4 0 0 0-7.28-2.3L2 20"}],
        ["path", {"d": "m20 7 2 .5-2 .5"}],
        ["path", {"d": "M10 18v3"}],
        ["path", {"d": "M14 17.75V21"}],
        ["path", {"d": "M7 18a6 6 0 0 0 3.84-10.61"}],
    ],
    "layers": [
        [
            "path",
            {
                "d": "M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z"
            },
        ],
        [
            "path",
            {
                "d": "M2 12a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 12"
            },
        ],
        [
            "path",
            {
                "d": "M2 17a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 17"
            },
        ],
    ],
    "git-pull-request": [
        ["circle", {"cx": "18", "cy": "18", "r": "3"}],
        ["circle", {"cx": "6", "cy": "6", "r": "3"}],
        ["path", {"d": "M13 6h3a2 2 0 0 1 2 2v7"}],
        ["line", {"x1": "6", "x2": "6", "y1": "9", "y2": "21"}],
    ],
    "settings": [
        [
            "path",
            {
                "d": "M9.671 4.136a2.34 2.34 0 0 1 4.659 0 2.34 2.34 0 0 0 3.319 1.915 2.34 2.34 0 0 1 2.33 4.033 2.34 2.34 0 0 0 0 3.831 2.34 2.34 0 0 1-2.33 4.033 2.34 2.34 0 0 0-3.319 1.915 2.34 2.34 0 0 1-4.659 0 2.34 2.34 0 0 0-3.32-1.915 2.34 2.34 0 0 1-2.33-4.033 2.34 2.34 0 0 0 0-3.831A2.34 2.34 0 0 1 6.35 6.051a2.34 2.34 0 0 0 3.319-1.915"
            },
        ],
        ["circle", {"cx": "12", "cy": "12", "r": "3"}],
    ],
    "chevron-down": [["path", {"d": "m6 9 6 6 6-6"}]],
}

# Resolves a token through a probe element in the page, so the value is the
# one the page's own tokens.css and theme give, in the browser's format.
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
        background: style.backgroundColor,
        color: style.color,
        borders: [style.borderTopColor, style.borderRightColor,
                  style.borderBottomColor, style.borderLeftColor],
        borderWidths: [style.borderTopWidth, style.borderRightWidth,
                       style.borderBottomWidth, style.borderLeftWidth],
        borderStyles: [style.borderTopStyle, style.borderRightStyle,
                       style.borderBottomStyle, style.borderLeftStyle],
        radius: style.borderTopLeftRadius,
        outlineStyle: style.outlineStyle,
        outlineColor: style.outlineColor,
        shadow: style.boxShadow,
        fontFamily: style.fontFamily,
        fontSize: style.fontSize,
        fontWeight: style.fontWeight,
        textTransform: style.textTransform,
        textOverflow: style.textOverflow,
        whiteSpace: style.whiteSpace,
        position: style.position,
    };
}"""


def resolve(page: Page, token: str, prop: str) -> str:
    return page.evaluate(RESOLVE, [token, prop])


def size(page: Page, token: str) -> float:
    """A size token in pixels, as the page resolves it."""
    return float(resolve(page, token, "width").removesuffix("px"))


def dark_value(token: str) -> str:
    """The token's value in the `[data-theme="dark"]` block of tokens.css."""
    block = re.search(
        r'\[data-theme="dark"\]\s*\{(.*?)\}', TOKENS.read_text(), re.DOTALL
    )
    assert block is not None
    value = re.search(rf"{re.escape(token)}:\s*([^;]+);", block.group(1))
    assert value is not None, token
    return value.group(1).strip()


def nav_answer(features: list[dict], email: str = "someone@example.com") -> dict:
    return {"features": features, "user": {"email": email}}


def nav(page: Page) -> Locator:
    return page.get_by_role("navigation")


def wide(page: Page) -> bool:
    """Whether the window shows the menu rather than the phone's tab bar."""
    return page.viewport_size["width"] >= 640


def links_bar(page: Page) -> Locator:
    """The list of Home, Memory and the features that shows: the middle of
    the menu on desktop, the tab bar at the bottom on phone."""
    return page.locator("platform-nav .parts:visible, platform-nav .links:visible")


def items(page: Page) -> Locator:
    """Each part's row in the menu on desktop, a link or, for a part with
    pages, a button; each tab on phone. Only those shown."""
    return page.locator(
        "platform-nav .parts > li > .row:visible, platform-nav .links > li > a:visible"
    )


def in_order(page: Page, features: list[str]) -> list[str]:
    """The names `items` shows with these features, in the menu's order:
    Memory after them, and on phone, where the tab bar holds the menu's
    bottom too, Settings last."""
    if wide(page):
        return ["Home", *features, "Memory"]
    return ["Home", *features, "Memory", "Settings"]


def item(page: Page, name: str) -> Locator:
    """A part's row or tab by its name, whatever number it carries."""
    return items(page).filter(
        has=page.locator(".label", has_text=re.compile(rf"^{re.escape(name)}(,|$)"))
    )


def marked(locator: Locator) -> None:
    """The item is the part the page is in: inverted, and the current page
    where it is a link."""
    if locator.evaluate("el => el.tagName") == "A":
        expect(locator).to_have_attribute("aria-current", "page")
    else:
        expect(locator).to_have_class(re.compile(r"\bhere\b"))


def side(page: Page) -> Locator:
    """The menu, desktop."""
    return page.locator("platform-nav .side")


def top_bar(page: Page) -> Locator:
    return page.locator("platform-nav .top")


def crumb(page: Page) -> Locator:
    return page.locator("platform-nav .crumb")


def pill(page: Page, email: str) -> Locator:
    return nav(page).get_by_role("button", name=email, exact=True)


def drawn(page: Page, email: str) -> None:
    """Waits for the bar's second drawing, once /api/nav has answered, which
    replaces whatever a box measured before it would read."""
    expect(pill(page, email)).to_be_visible()


def color_of_icon(link: Locator) -> str:
    return link.locator("svg").first.evaluate("el => getComputedStyle(el).color")


def shapes_of(link: Locator) -> list[list]:
    """The shapes a link's icon draws, each as its tag and its attributes,
    in the form LUCIDE holds them."""
    svg = (
        link
        if link.evaluate("el => el.tagName") == "svg"
        else link.locator("svg").first
    )
    return svg.evaluate(
        """svg => [...svg.children].map(shape => [
            shape.tagName,
            Object.fromEntries([...shape.attributes].map(a => [a.name, a.value])),
        ])"""
    )


def remember_theme(page: Page, theme: str) -> None:
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", theme)


def add_tall_content(page: Page) -> Locator:
    """Content taller than the screen, so the page scrolls and its last
    element is only reached at the end, where the tab bar would cover it."""
    page.locator("main").evaluate(
        """main => {
            const tall = document.createElement("div");
            tall.style.height = "2000px";
            const last = document.createElement("p");
            last.id = "e2e-last";
            last.textContent = "The end of the page";
            main.append(tall, last);
        }"""
    )
    return page.locator("#e2e-last")


def test_the_bar_holds_the_mark_home_memory_and_the_features(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)

    shown = items(page)
    expect(shown).to_have_text(in_order(page, FEATURES))
    hrefs = dict(zip(LINKS, ["/", "/brain", "/devflow", "/review"]))
    for name in LINKS:
        link = item(page, name)
        expect(link).to_have_accessible_name(re.compile(rf"^{name}"))
        if link.evaluate("el => el.tagName") == "A":
            expect(link).to_have_attribute("href", hrefs[name])
    # One mark shows, linking home: at the top of the menu on desktop, in the
    # top bar on phone.
    mark = nav(page).get_by_role("link", name="Platform", exact=True)
    expect(mark).to_have_count(1)
    expect(mark).to_have_attribute("href", "/")
    expect(page.get_by_role("heading", name="Platform", level=1)).to_be_visible()
    # Never makes the page scroll sideways, however long the email.
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]
    if viewport == "phone":
        return

    # The mark, a square on the accent, beside "Platform".
    mark_box = side(page).locator(".mark").bounding_box()
    assert mark_box is not None
    assert mark_box["width"] == 44 and mark_box["height"] == 44
    mark_style = side(page).locator(".mark").evaluate(STYLE)
    assert mark_style["background"] == resolve(page, "--accent", "background-color")
    assert mark_style["radius"] == resolve(
        page, "--radius-sm", "border-top-left-radius"
    )
    # Each part's name at weight 500, its icon 20px.
    for row in shown.all():
        assert row.evaluate(STYLE)["fontWeight"] == "500"
        assert row.locator("svg").first.bounding_box()["width"] == 20


def test_the_active_item_is_inverted(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    accent = resolve(page, "--accent-border", "color")

    home = item(page, "Home")
    expect(home).to_have_attribute("aria-current", "page")
    active = home.evaluate(STYLE)
    assert active["background"] == resolve(page, "--text", "background-color")
    assert color_of_icon(home) == resolve(page, "--bg", "color")
    assert home.locator(".label").evaluate(STYLE)["color"] == resolve(
        page, "--bg", "color"
    )

    for link in items(page).all()[1:]:
        expect(link).not_to_have_attribute("aria-current", "page")
        style = link.evaluate(STYLE)
        assert style["background"] != active["background"]
        assert color_of_icon(link) == resolve(page, "--text-2", "color")

    # Active is never marked with amber.
    for link in items(page).all():
        style = link.evaluate(STYLE)
        assert accent not in [
            border
            for border, line in zip(style["borders"], style["borderStyles"])
            if line != "none"
        ]
        assert style["outlineStyle"] == "none" or style["outlineColor"] != accent

    # The mark links home too, but is not the active item.
    mark = nav(page).get_by_role("link", name="Platform", exact=True)
    expect(mark).not_to_have_attribute("aria-current", "page")


def test_changing_current_moves_the_mark(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    home = item(page, "Home")
    review = item(page, "Review")
    expect(review).to_be_visible()

    page.locator("platform-nav").evaluate("el => el.setAttribute('current', 'review')")

    marked(review)
    expect(home).not_to_have_attribute("aria-current", "page")
    expect(home).not_to_have_class(re.compile(r"\bhere\b"))


def test_the_top_bar_shows_the_crumb(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    bar_h = size(page, "--top-bar-h")

    box = top_bar(page).bounding_box()
    assert box is not None and box["height"] == bar_h
    style = top_bar(page).evaluate(STYLE)
    assert style["background"] == "rgba(0, 0, 0, 0)"
    assert style["borderWidths"] == ["0px"] * 4

    # No crumb attribute: the name of the link current names.
    expect(crumb(page)).to_have_text("Home")
    style = crumb(page).evaluate(STYLE)
    assert style["fontFamily"] == resolve(page, "--font-mono", "font-family")
    assert style["textTransform"] == "uppercase"
    assert style["color"] == resolve(page, "--text-3", "color")
    page.locator("platform-nav").evaluate("el => el.setAttribute('current', 'review')")
    expect(crumb(page)).to_have_text("Review")

    # A long crumb is cut with an ellipsis, on one line.
    long = "A crumb far longer than the bar has room for " * 6
    page.locator("platform-nav").evaluate(f"el => el.setAttribute('crumb', '{long}')")
    expect(crumb(page)).to_have_text(long)
    style = crumb(page).evaluate(STYLE)
    assert style["textOverflow"] == "ellipsis" and style["whiteSpace"] == "nowrap"
    assert crumb(page).evaluate("el => el.scrollWidth > el.clientWidth")
    assert top_bar(page).bounding_box()["height"] == bar_h
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]

    # Neither a crumb nor a current: empty.
    page.locator("platform-nav").evaluate(
        "el => { el.removeAttribute('crumb'); el.removeAttribute('current'); }"
    )
    expect(crumb(page)).to_have_text("")


def test_the_crumb_attribute_names_the_page(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    element = page.locator("platform-nav")

    element.evaluate("el => el.setAttribute('crumb', 'Memory / Rules')")
    expect(crumb(page)).to_have_text("Memory / Rules")

    element.evaluate("el => el.setAttribute('crumb', 'Memory / Timeline')")
    expect(crumb(page)).to_have_text("Memory / Timeline")
    # Without a reload: the bar the page loaded is still the one showing.
    assert page.evaluate("performance.getEntriesByType('navigation').length") == 1

    element.evaluate("el => el.removeAttribute('crumb')")
    expect(crumb(page)).to_have_text("Home")


def test_the_account_pill_opens_the_menu(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    button = pill(page, email)
    expect(button).to_be_visible()

    box = button.bounding_box()
    assert box is not None and box["height"] == 44
    style = button.evaluate(STYLE)
    assert style["radius"] == resolve(page, "--radius-full", "border-top-left-radius")
    assert style["background"] == resolve(page, "--surface", "background-color")
    assert style["borders"] == [resolve(page, "--border", "color")] * 4
    assert style["borderWidths"] == ["1px"] * 4

    avatar = button.locator(".avatar")
    expect(avatar).to_have_text(email[0].upper())
    avatar_box = avatar.bounding_box()
    assert avatar_box is not None
    assert avatar_box["width"] == 34 and avatar_box["height"] == 34
    avatar_style = avatar.evaluate(STYLE)
    assert avatar_style["background"] == resolve(
        page, "--surface-3", "background-color"
    )
    assert avatar_style["radius"] == resolve(
        page, "--radius-full", "border-top-left-radius"
    )
    shown = button.locator(".email")
    if viewport == "desktop":
        # The test's email is longer than 24 characters, so it is cut.
        assert len(email) > 24
        expect(shown).to_be_visible()
        expect(shown).to_have_text(email[:24] + "…")
    else:
        expect(shown).to_be_hidden()

    # Settings leads to the account's pages, so the menu holds it and Log
    # out alone. The menu at the side holds Settings and the theme too.
    account_menu = page.locator("platform-nav .menu")
    settings = account_menu.get_by_role("link", name="Settings", exact=True)
    log_out = account_menu.get_by_role("link", name="Log out", exact=True)
    theme = account_menu.get_by_role("button", name=re.compile("^(Light|Dark) mode$"))
    menu_links = page.locator("platform-nav .menu a")
    expect(button).to_have_attribute("aria-expanded", "false")
    expect(settings).to_be_hidden()

    button.click()
    expect(button).to_have_attribute("aria-expanded", "true")
    expect(settings).to_be_visible()
    expect(settings).to_have_attribute("href", "/settings")
    expect(log_out).to_be_visible()
    expect(log_out).to_have_attribute("href", "/auth/logout")
    expect(menu_links).to_have_text(["Settings", "Log out"])
    # On phone the theme toggle is in the menu, since there is no menu at the
    # side, whose bottom holds it on desktop.
    if viewport == "phone":
        expect(theme).to_be_visible()
    else:
        expect(theme).to_be_hidden()

    menu = page.locator("platform-nav .menu")
    menu_style = menu.evaluate(STYLE)
    assert menu_style["background"] == resolve(page, "--surface", "background-color")
    assert menu_style["borders"] == [resolve(page, "--border", "color")] * 4
    assert menu_style["radius"] == resolve(
        page, "--radius-md", "border-top-left-radius"
    )
    assert menu_style["shadow"] == resolve(page, "--shadow-1", "box-shadow")
    row_h = size(page, "--row-h")
    for item in [settings, log_out, *([theme] if viewport == "phone" else [])]:
        assert item.bounding_box()["height"] == row_h

    # Escape closes it and gives focus back to the pill.
    settings.focus()
    page.keyboard.press("Escape")
    expect(settings).to_be_hidden()
    expect(button).to_be_focused()
    expect(button).to_have_attribute("aria-expanded", "false")

    # A click outside closes it: on the page's left edge, which the menu,
    # opening to the left from the right edge, never covers.
    button.click()
    expect(settings).to_be_visible()
    page.mouse.click(4, page.viewport_size["height"] // 2)
    expect(settings).to_be_hidden()

    # So does focus leaving it, past its last item.
    button.click()
    expect(settings).to_be_visible()
    for _ in range(4 if viewport == "phone" else 3):
        page.keyboard.press("Tab")
    expect(settings).to_be_hidden()


def test_the_theme_toggle_overrides_the_system_and_is_remembered(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    page.emulate_media(color_scheme="light")
    email = register_and_log_in(page, invite_code, base_url)
    root = page.locator("html")
    expect(root).not_to_have_attribute("data-theme", re.compile("."))
    # The bar draws once more when /api/nav answers; press after that.
    drawn(page, email)
    bg = "getComputedStyle(document.documentElement).getPropertyValue('--bg').trim()"

    def press(to: str) -> None:
        if viewport == "desktop":
            # At the bottom of the menu, saying the mode it sets.
            side(page).get_by_role("button", name=f"{to.title()} mode").click()
        else:
            # On phone, from the account menu.
            pill(page, email).click()
            nav(page).get_by_role("button", name=f"{to.title()} mode").click()

    press("dark")
    expect(root).to_have_attribute("data-theme", "dark")
    assert page.evaluate(bg).lower() == dark_value("--bg").lower()

    page.reload()
    expect(root).to_have_attribute("data-theme", "dark")
    assert page.evaluate(bg).lower() == dark_value("--bg").lower()
    drawn(page, email)

    press("light")
    expect(root).to_have_attribute("data-theme", "light")
    assert page.evaluate(bg).lower() != dark_value("--bg").lower()
    page.reload()
    expect(root).to_have_attribute("data-theme", "light")


def test_no_flash_of_the_wrong_theme(page: Page, invite_code: str, base_url: str):
    page.emulate_media(color_scheme="light")
    register_and_log_in(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', 'dark')")
    # Runs before any script of the page's own, so what it reads at
    # DOMContentLoaded was set by a script in the head, before the body.
    page.add_init_script(
        """document.addEventListener("DOMContentLoaded", () => {
            window.themeAtLoad = document.documentElement.getAttribute("data-theme");
        });"""
    )

    page.reload()

    assert page.evaluate("window.themeAtLoad") == "dark"


def test_on_phone_the_links_are_a_tab_bar_at_the_bottom(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size(VIEWPORTS["phone"])
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    height = page.viewport_size["height"]

    # No menu at the side: neither its mark nor its toggle shows.
    expect(side(page)).to_be_hidden()
    expect(page.get_by_role("button", name=re.compile("^Switch to"))).to_have_count(0)

    # The top bar holds the mark, the crumb and the avatar alone.
    top = top_bar(page)
    box = top.bounding_box()
    assert box is not None and box["y"] == 0
    expect(top.get_by_role("link")).to_have_count(1)
    expect(top.get_by_role("link", name="Platform", exact=True)).to_be_visible()
    expect(top.get_by_role("button")).to_have_count(1)
    expect(top.get_by_role("button", name=email, exact=True)).to_be_visible()
    expect(crumb(page)).to_be_visible()
    mark = top.locator(".mark").bounding_box()
    assert mark is not None and mark["width"] == 40 and mark["height"] == 40
    for item in [top.locator(".mark"), crumb(page), pill(page, email)]:
        inner = item.bounding_box()
        assert inner is not None
        assert inner["y"] >= box["y"]
        assert inner["y"] + inner["height"] <= box["y"] + box["height"]

    # The links: a bar fixed to the bottom, with the safe area under it,
    # which is none in the test's browser.
    bar = links_bar(page)
    bar_box = bar.bounding_box()
    assert bar_box is not None
    assert bar_box["y"] + bar_box["height"] == height
    assert bar_box["height"] == size(page, "--tab-bar-h")
    style = bar.evaluate(STYLE)
    assert style["position"] == "fixed"
    assert style["background"] == resolve(page, "--surface", "background-color")
    assert style["borderWidths"] == ["1px", "0px", "0px", "0px"]
    assert style["borders"][0] == resolve(page, "--border", "color")
    page.mouse.wheel(0, 400)
    assert bar.bounding_box()["y"] + bar.bounding_box()["height"] == height

    # Each tab a 20px icon over a 12px label, at least 56px high.
    radius = resolve(page, "--radius-md", "border-top-left-radius")
    for link in bar.get_by_role("link").all():
        tab = link.bounding_box()
        icon = link.locator("svg").bounding_box()
        label = link.locator(".label").bounding_box()
        assert tab is not None and icon is not None and label is not None
        assert tab["height"] >= 56
        assert icon["width"] == 20 and icon["height"] == 20
        assert icon["y"] + icon["height"] <= label["y"]
        label_style = link.locator(".label").evaluate(STYLE)
        assert label_style["fontSize"] == "12px"
        assert label_style["fontWeight"] == "500"
        assert link.evaluate(STYLE)["radius"] == radius


def test_more_than_five_links_fold_into_more(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size(VIEWPORTS["phone"])
    register_and_log_in(page, invite_code, base_url)
    features = [{"name": f"Feature {i}", "path": f"/feature{i}"} for i in range(1, 7)]
    page.route("**/api/nav", lambda route: route.fulfill(json=nav_answer(features)))
    page.reload()

    bar = links_bar(page)
    # Home, six features, Memory and Settings: the first four show, and More
    # holds the rest, Settings last.
    expect(bar.get_by_role("link")).to_have_text(
        ["Home", "Feature 1", "Feature 2", "Feature 3"]
    )
    more = bar.get_by_role("button", name="More", exact=True)
    expect(more).to_be_visible()
    expect(more).to_have_attribute("aria-expanded", "false")
    for i in range(4, 7):
        expect(page.get_by_role("link", name=f"Feature {i}", exact=True)).to_be_hidden()

    more.click()

    expect(more).to_have_attribute("aria-expanded", "true")
    sheet = page.locator("platform-nav .sheet")
    expect(sheet.get_by_role("link")).to_have_text(
        ["Feature 4", "Feature 5", "Feature 6", "Memory", "Settings"]
    )
    expect(sheet.get_by_role("link").first).to_have_attribute("href", "/feature4")
    expect(sheet.get_by_role("link").last).to_have_attribute("href", "/settings")
    # Above the tab bar, so it covers none of it.
    sheet_box, bar_box = sheet.bounding_box(), bar.bounding_box()
    assert sheet_box is not None and bar_box is not None
    assert sheet_box["y"] + sheet_box["height"] <= bar_box["y"]
    capture(page, "nav-more")
    page.keyboard.press("Escape")
    expect(sheet).to_be_hidden()
    expect(more).to_be_focused()

    # On desktop every part is in the menu and there is no More.
    page.set_viewport_size(VIEWPORTS["desktop"])
    expect(items(page)).to_have_text(
        in_order(page, [f"Feature {i}" for i in range(1, 7)])
    )
    expect(more).to_be_hidden()


def test_five_links_need_no_more(page: Page, invite_code: str, base_url: str):
    page.set_viewport_size(VIEWPORTS["phone"])
    register_and_log_in(page, invite_code, base_url)
    # Home, two features, Memory and Settings.
    features = [{"name": f"Feature {i}", "path": f"/feature{i}"} for i in range(1, 3)]
    page.route("**/api/nav", lambda route: route.fulfill(json=nav_answer(features)))
    page.reload()

    bar = links_bar(page)
    expect(bar.get_by_role("link")).to_have_count(5)
    expect(bar.get_by_role("button", name="More", exact=True)).to_be_hidden()


# The parts with pages, each its first page, the names of its pages as the
# registry and Brain/web/src/sections.ts give them, and one to choose.
PARTS_WITH_PAGES = [
    (
        "Dev flow",
        "/devflow",
        [
            "Waiting for you",
            "Running now",
            "Projects",
            "Usage and history",
            "Machines",
        ],
        ("Running now", "/devflow/running"),
    ),
    ("Review", "/review", ["Study", "Cards", "Decks"], ("Cards", "/review/cards")),
    (
        "Memory",
        "/brain",
        [
            "Profile",
            "Rules",
            "Knowledge",
            "Now",
            "History",
            "Everything",
            "Timeline",
            "Ask",
        ],
        ("Rules", "/brain/rules"),
    ),
]


def page_select(page: Page) -> Locator:
    """The phone's select of the part's pages, labelled "Page"."""
    return nav(page).get_by_label("Page", exact=True)


def test_the_phone_has_five_tabs(page: Page, invite_code: str, base_url: str):
    page.set_viewport_size(VIEWPORTS["phone"])
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)

    # The menu's parts in its order, its bottom's Settings last, and no More.
    bar = links_bar(page)
    tabs = bar.get_by_role("link")
    expect(tabs).to_have_text(["Home", "Dev flow", "Review", "Memory", "Settings"])
    for name, href in [
        ("Home", "/"),
        ("Dev flow", "/devflow"),
        ("Review", "/review"),
        ("Memory", "/brain"),
        ("Settings", "/settings"),
    ]:
        expect(bar.get_by_role("link", name=name, exact=True)).to_have_attribute(
            "href", href
        )
    expect(bar.get_by_role("button", name="More", exact=True)).to_have_count(0)
    # Each named in full: no label is cut, and they share the bar equally.
    widths = []
    for tab in tabs.all():
        label = tab.locator(".label")
        assert label.evaluate("el => el.scrollWidth <= el.clientWidth"), (
            tab.text_content()
        )
        widths.append(tab.bounding_box()["width"])
    assert max(widths) - min(widths) < 1
    assert shapes_of(bar.get_by_role("link", name="Settings")) == LUCIDE["settings"]
    expect(bar.get_by_role("link", name="Home")).to_have_attribute(
        "aria-current", "page"
    )
    capture(page, "menu-phone-home")

    # On Settings, its tab is the one the page is in.
    bar.get_by_role("link", name="Settings", exact=True).click()
    expect(page).to_have_url(f"{base_url}/settings")
    settings = links_bar(page).get_by_role("link", name="Settings", exact=True)
    expect(settings).to_have_attribute("aria-current", "page")
    assert settings.evaluate(STYLE)["background"] == resolve(
        page, "--text", "background-color"
    )


def test_the_page_select_goes_to_every_page(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size(VIEWPORTS["phone"])
    email = register_and_log_in(page, invite_code, base_url)
    pad = size(page, "--page-pad")
    width = VIEWPORTS["phone"]["width"]

    for name, path, names, (chosen, chosen_path) in PARTS_WITH_PAGES:
        page.goto(path)
        drawn(page, email)
        select = page_select(page)
        expect(select).to_be_visible()
        # The part's pages, in order, the page that is open chosen.
        expect(select.locator("option")).to_have_text(names)
        expect(select).to_have_value(path)
        assert select.evaluate("el => el.selectedOptions[0].textContent") == names[0]

        # At the top of the page, under the top bar, full width with the
        # shell's pad, by the field rule, its label above it.
        top = top_bar(page).bounding_box()
        box = select.bounding_box()
        label = nav(page).locator(".pick label").bounding_box()
        assert top is not None and box is not None and label is not None
        assert label["y"] >= top["y"] + top["height"], name
        assert box["y"] >= label["y"] + label["height"], name
        assert box["x"] == pad and box["width"] == width - 2 * pad, name
        assert box["height"] == size(page, "--control-h"), name
        style = select.evaluate(STYLE)
        assert style["fontSize"] == "16px", name
        assert style["radius"] == resolve(
            page, "--radius-full", "border-top-left-radius"
        )
        assert style["borders"][0] == resolve(page, "--border-strong", "color")
        assert style["background"] == resolve(page, "--surface", "background-color")
        label_style = nav(page).locator(".pick label").evaluate(STYLE)
        assert label_style["fontSize"] == "12px" and label_style["fontWeight"] == "500"
        main = page.locator("#root").bounding_box()
        assert main is not None and main["y"] >= box["y"] + box["height"], name
        if name == "Dev flow":
            capture(page, "menu-phone-dev-flow")
        if name == "Memory":
            capture(page, "menu-phone-memory")

        # Choosing goes as a press in the menu: platform-nav-go first, which
        # the application takes, so the page does not load again.
        page.evaluate(
            """() => {
                window.e2eStayed = true;
                window.e2eWent = [];
                window.addEventListener("platform-nav-go",
                    (event) => window.e2eWent.push(event.detail.path));
            }"""
        )
        select.select_option(label=chosen)
        expect(page).to_have_url(f"{base_url}{chosen_path}")
        assert page.evaluate("window.e2eWent") == [chosen_path], name
        assert page.evaluate("window.e2eStayed") is True, name
        expect(page_select(page)).to_have_value(chosen_path)


def test_no_page_select_where_a_part_has_no_pages(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size(VIEWPORTS["phone"])
    email = register_and_log_in(page, invite_code, base_url)

    for path in ["/", "/settings"]:
        page.goto(path)
        drawn(page, email)
        expect(page_select(page)).to_have_count(0)
        assert page.locator("platform-nav").bounding_box()["height"] == size(
            page, "--top-bar-h"
        ), path

    # Nor on desktop, where the menu holds the pages.
    page.set_viewport_size(VIEWPORTS["desktop"])
    page.goto("/devflow")
    drawn(page, email)
    expect(page_select(page)).to_be_hidden()


def position(page: Page) -> tuple[float, float]:
    """Where the page's content starts, its height aside, which grows as the
    application loads."""
    box = page.locator("#root").bounding_box()
    assert box is not None
    return box["x"], box["y"]


def test_the_page_does_not_move_when_the_select_is_drawn(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size(VIEWPORTS["phone"])
    email = register_and_log_in(page, invite_code, base_url)

    for _, path, _, _ in PARTS_WITH_PAGES:
        page.goto(path)
        drawn(page, email)
        expect(page_select(page)).to_be_visible()
        drawn_at = position(page)

        # Without the script, the room page.css holds for the select alone.
        page.route("**/design/nav.js", lambda route: route.abort())
        page.reload()
        expect(page.locator("#root")).to_be_attached()
        assert position(page) == drawn_at, path
        page.unroute("**/design/nav.js")

        # And before /api/nav answers, when a feature's pages are not known
        # yet, the room is held too.
        # A handler that answers nothing holds the request.
        page.route("**/api/nav", lambda route: None)
        page.reload()
        expect(page.locator("platform-nav .top")).to_be_attached()
        assert position(page) == drawn_at, path
        # Unrouting lets the held request go on.
        page.unroute("**/api/nav")


def test_the_page_content_is_not_covered_by_the_menu_or_either_bar(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    last = add_tall_content(page)
    first = page.locator("main > :first-child")
    height = page.viewport_size["height"]

    page.evaluate("window.scrollTo(0, 0)")
    top = top_bar(page).bounding_box()
    box = first.bounding_box()
    assert top is not None and box is not None
    assert box["y"] >= top["y"] + top["height"]
    if viewport == "desktop":
        menu = side(page).bounding_box()
        content = page.locator("main").bounding_box()
        assert menu is not None and content is not None
        assert content["x"] == menu["x"] + menu["width"] + size(page, "--page-pad")
        # The top bar sits over the content column, not over the menu.
        assert top["x"] == content["x"]

    page.evaluate("window.scrollTo(0, document.documentElement.scrollHeight)")
    box = last.bounding_box()
    assert box is not None
    bottom = height
    if viewport == "phone":
        bar = links_bar(page).bounding_box()
        assert bar is not None
        bottom = bar["y"]
    assert box["y"] >= 0 and box["y"] + box["height"] <= bottom


def at_width(page: Page, width: int) -> None:
    page.set_viewport_size({"width": width, "height": WIDE["height"]})


def open_shell(page: Page, path: str, email: str) -> None:
    page.goto(path)
    drawn(page, email)


def test_the_menu_sits_at_the_window_left_edge(
    page: Page, invite_code: str, base_url: str
):
    email = register_and_log_in(page, invite_code, base_url)

    for width in WIDE_WIDTHS:
        at_width(page, width)
        for path in SHELL_PAGES:
            open_shell(page, path, email)
            menu_box = side(page).bounding_box()
            assert menu_box is not None
            # Flush with the window's top, left and bottom edges.
            assert menu_box["x"] == 0, (width, path)
            assert menu_box["y"] == 0, (width, path)
            assert menu_box["height"] == WIDE["height"], (width, path)

    # Fixed to the window: scrolling leaves it where it is.
    add_tall_content(page)
    menu_box = side(page).bounding_box()
    page.mouse.wheel(0, 600)
    page.wait_for_function("window.scrollY > 0")
    assert side(page).bounding_box() == menu_box


def test_account_pill_sits_at_the_window_right_edge(
    page: Page, invite_code: str, base_url: str
):
    email = register_and_log_in(page, invite_code, base_url)

    for width in WIDE_WIDTHS:
        at_width(page, width)
        for path in SHELL_PAGES:
            open_shell(page, path, email)
            pad = size(page, "--page-pad")
            menu_box = side(page).bounding_box()
            top = top_bar(page).bounding_box()
            account = pill(page, email).bounding_box()
            name = crumb(page).bounding_box()
            assert menu_box and top and account and name
            assert account["x"] + account["width"] == width - pad, (width, path)
            # The top bar runs from right of the menu, a gap away, to the
            # window's right edge less the pad, and the crumb comes first.
            menu_right = menu_box["x"] + menu_box["width"]
            assert top["x"] == menu_right + pad, (width, path)
            assert top["x"] + top["width"] == width - pad, (width, path)
            assert name["x"] == top["x"], (width, path)


def test_content_is_centred_beside_the_menu(
    page: Page, invite_code: str, base_url: str
):
    email = register_and_log_in(page, invite_code, base_url)

    for width in [WIDE["width"], VIEWPORTS["desktop"]["width"]]:
        at_width(page, width)
        for path in SHELL_PAGES:
            open_shell(page, path, email)
            pad = size(page, "--page-pad")
            menu_box = side(page).bounding_box()
            content = page.get_by_role("main").bounding_box()
            assert menu_box is not None and content is not None
            menu_right = menu_box["x"] + menu_box["width"]
            left = content["x"] - menu_right
            right = width - (content["x"] + content["width"])
            if width == WIDE["width"]:
                assert content["width"] == size(page, "--content-max"), path
                # The same room either side, within the room right of the menu.
                assert left == right, path
                assert left > pad, path
            else:
                # Narrower than the column: it fills the room less the pad.
                assert left == pad and right == pad, path
            if width == WIDE["width"] and path in ("/", "/devflow"):
                capture(page, "shell-home" if path == "/" else "shell-devflow")


def test_phone_shell_is_unchanged(page: Page, invite_code: str, base_url: str):
    email = register_and_log_in(page, invite_code, base_url)
    phone = VIEWPORTS["phone"]
    page.set_viewport_size(phone)

    for path in ["/", "/devflow"]:
        open_shell(page, path, email)
        # No menu at the side: neither its mark nor its toggle shows.
        expect(side(page)).to_be_hidden()
        # The top bar, the window's full width, with the mark on its left.
        top = top_bar(page).bounding_box()
        assert top is not None
        assert top["x"] == 0 and top["width"] == phone["width"], path
        expect(top_bar(page).locator(".mark")).to_be_visible()
        # The tab bar at the bottom, across the window.
        tabs = links_bar(page).bounding_box()
        assert tabs is not None
        assert tabs["x"] == 0 and tabs["width"] == phone["width"], path
        assert tabs["y"] + tabs["height"] == phone["height"], path
        capture(page, "shell-home" if path == "/" else "shell-devflow")


def test_the_page_keeps_the_menus_room_before_the_script_runs(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)
    heading = page.get_by_role("heading", name="Platform", level=1)
    drawn_at = heading.bounding_box()

    page.route("**/design/nav.js", lambda route: route.abort())
    page.reload()

    expect(heading).to_be_visible()
    assert page.locator("platform-nav").bounding_box()["height"] == size(
        page, "--top-bar-h"
    )
    assert heading.bounding_box() == drawn_at


def test_the_bar_shows_home_and_memory_alone_when_the_nav_endpoint_fails(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)

    # A 401, a server error, and a request that never gets an answer. Each
    # waits for /api/nav to settle, since the bar shows the fixed links alone
    # until it does.
    failures = [
        ("response", lambda route: route.fulfill(status=401)),
        ("response", lambda route: route.fulfill(status=500)),
        ("requestfailed", lambda route: route.abort()),
    ]
    for event, handler in failures:
        page.unroute("**/api/nav")
        page.route("**/api/nav", handler)
        with page.expect_event(event, lambda r: r.url.endswith("/api/nav")):
            page.reload()

        expect(
            nav(page).get_by_role("link", name="Platform", exact=True)
        ).to_be_visible()
        expect(items(page)).to_have_text(in_order(page, []))
        # The mark, Home, Memory and Settings on phone; the mark, Home and
        # Settings on desktop, where Memory, a part with pages, is a button.
        expect(nav(page).get_by_role("link")).to_have_count(3 if wide(page) else 4)
        expect(nav(page).get_by_role("button", name=re.compile("@"))).to_have_count(0)
        # Never sent anywhere: the bar fails quietly where the page is.
        expect(page).to_have_url(f"{base_url}/")


def test_a_link_from_the_endpoint_must_be_a_local_path(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    features = [
        {"name": "Local", "path": "/local"},
        {"name": "Offsite", "path": "//example.com/"},
        {"name": "Other origin", "path": "https://example.com/"},
        {"name": "Script", "path": "javascript:window.injected = true"},
        {"name": "Relative", "path": "relative"},
    ]
    page.route("**/api/nav", lambda route: route.fulfill(json=nav_answer(features)))
    page.reload()

    expect(items(page)).to_have_text(in_order(page, ["Local"]))
    for name in ["Offsite", "Other origin", "Script", "Relative"]:
        expect(page.get_by_text(name, exact=True)).to_have_count(0)


def test_names_and_the_email_are_written_as_text(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    markup = '<img src="x" onerror="window.injected = true">'
    email = "<b>someone</b>@example.com"
    page.route(
        "**/api/nav",
        lambda route: route.fulfill(
            json=nav_answer([{"name": markup, "path": "/canary"}], email)
        ),
    )
    page.reload()

    bar = links_bar(page)
    expect(bar.get_by_role("link", name=markup, exact=True)).to_have_attribute(
        "href", "/canary"
    )
    expect(pill(page, email)).to_be_visible()
    page.locator("platform-nav").evaluate(f"el => el.setAttribute('crumb', '{markup}')")
    expect(crumb(page)).to_have_text(markup)
    expect(page.locator("platform-nav img")).to_have_count(0)
    expect(page.locator("platform-nav b")).to_have_count(0)
    assert page.evaluate("window.injected") is None


# A feature that names an attention address, and one that names none, for the
# tests of the dot. The address is the test's own, so each answers as it says.
QUIET = {"name": "Quiet", "path": "/quiet"}
WAITING = {
    "name": "Waiting",
    "path": "/waiting",
    "attention_url": "/waiting/api/attention",
}
ATTENTION = "**/waiting/api/attention"
ATTENTION_KEY = "platform-nav-attention:/waiting/api/attention"


def with_attention(page: Page, features: list[dict]) -> None:
    page.route("**/api/nav", lambda route: route.fulfill(json=nav_answer(features)))


def asked(page: Page, path: str = "/waiting/api/attention") -> list:
    """Every request the page makes to the attention address, from now on."""
    requests: list = []
    page.on(
        "request",
        lambda request: (
            requests.append(request) if request.url.endswith(path) else None
        ),
    )
    return requests


def waiting_link(page: Page) -> Locator:
    return links_bar(page).get_by_role("link", name=re.compile("^Waiting"))


def test_a_feature_that_needs_you_shows_the_dot(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    with_attention(page, [QUIET, WAITING])
    page.route(ATTENTION, lambda route: route.fulfill(json={"attention": True}))
    page.reload()

    bar = links_bar(page)
    waiting = waiting_link(page)
    expect(waiting.locator(".dot")).to_have_count(1)
    # Colour is never the only signal: the dot carries words too.
    expect(waiting).to_have_accessible_name("Waiting, needs you")
    expect(
        bar.get_by_role("link", name="Quiet", exact=True).locator(".dot")
    ).to_have_count(0)
    dot = waiting.locator(".dot")
    assert dot.evaluate(STYLE)["background"] == resolve(
        page, "--accent", "background-color"
    )
    # 8px, on the item's top right corner.
    item, spot = waiting.bounding_box(), dot.bounding_box()
    assert item is not None and spot is not None
    assert spot["width"] == 8 and spot["height"] == 8
    assert item["x"] + item["width"] / 2 < spot["x"] < item["x"] + item["width"]
    assert item["y"] <= spot["y"] < item["y"] + item["height"] / 2


def test_the_attention_address_is_asked_with_the_session_and_no_redirect(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    with_attention(page, [WAITING])
    seen: list = []

    def answer(route):
        seen.append(route.request)
        route.fulfill(json={"attention": False})

    page.route(ATTENTION, answer)
    page.reload()

    expect(waiting_link(page)).to_have_accessible_name("Waiting")
    assert len(seen) == 1
    # The session's cookie travels, so the feature knows whose it is.
    assert "__Host-access=" in (seen[0].header_value("cookie") or "")
    assert seen[0].method == "GET"


def test_the_nav_draws_without_waiting_for_attention(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    # The routed /api/nav's account, which the pill shows.
    email = nav_answer([])["user"]["email"]
    with_attention(page, [QUIET, WAITING])
    held: list = []
    page.route(ATTENTION, lambda route: held.append(route))
    page.reload()

    # The address has not answered, and every link is already there.
    expect(items(page)).to_have_text(in_order(page, ["Quiet", "Waiting"]))
    expect(page.locator("platform-nav .dot")).to_have_count(0)
    assert len(held) == 1

    # A menu open when the answer arrives stays open: only the link changes.
    pill(page, email).click()
    menu = page.locator("platform-nav .menu").get_by_role("link", name="Settings")
    expect(menu).to_be_visible()

    held[0].fulfill(json={"attention": True})

    expect(waiting_link(page).locator(".dot")).to_have_count(1)
    expect(waiting_link(page)).to_have_accessible_name("Waiting, needs you")
    expect(menu).to_be_visible()
    expect(pill(page, email)).to_have_attribute("aria-expanded", "true")


def test_an_attention_that_takes_too_long_has_no_dot(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    with_attention(page, [WAITING])
    held: list = []
    page.route(ATTENTION, lambda route: held.append(route))
    page.reload()
    expect(waiting_link(page)).to_be_visible()

    # Past the nav's five seconds, a late answer is no answer.
    page.wait_for_timeout(5500)
    # The nav gave up on the request, so answering it may fail, which is
    # what this checks.
    with contextlib.suppress(PlaywrightError):
        held[0].fulfill(json={"attention": True})
    page.wait_for_timeout(300)

    expect(page.locator("platform-nav .dot")).to_have_count(0)
    expect(waiting_link(page)).to_have_accessible_name("Waiting")


def counting(handler, answered: list):
    """The route handler, which first notes the request in `answered`."""

    def counted(route):
        answered.append(route.request)
        handler(route)

    return counted


def test_a_feature_whose_attention_fails_just_has_no_dot(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    with_attention(page, [QUIET, WAITING])
    failures = [
        ("a 500", lambda route: route.fulfill(status=500)),
        ("a 401", lambda route: route.fulfill(status=401)),
        (
            "a redirect",
            lambda route: route.fulfill(
                status=302, headers={"Location": "/waiting/api/elsewhere"}
            ),
        ),
        ("a body that is not JSON", lambda route: route.fulfill(body="yes")),
        ("a string for true", lambda route: route.fulfill(json={"attention": "true"})),
        ("true alone", lambda route: route.fulfill(json=True)),
        ("no answer", lambda route: route.abort()),
    ]
    page.route(
        "**/waiting/api/elsewhere",
        lambda route: route.fulfill(json={"attention": True}),
    )
    for case, handler in failures:
        answered: list = []

        page.unroute(ATTENTION)
        page.route(ATTENTION, counting(handler, answered))
        page.reload()
        expect(waiting_link(page), case).to_be_visible()
        # The bar asks once it has drawn; wait for that question.
        for _ in range(50):
            if answered:
                break
            page.wait_for_timeout(100)
        assert answered, case
        # Long enough for an answer to have been drawn, were it drawn.
        page.wait_for_timeout(300)

        expect(items(page), case).to_have_text(in_order(page, ["Quiet", "Waiting"]))
        expect(page.locator("platform-nav .dot"), case).to_have_count(0)
        expect(waiting_link(page), case).to_have_accessible_name("Waiting")
        # Nothing is shown about it: the bar holds what it held before.
        expect(page.locator("platform-nav"), case).not_to_contain_text("rror")
        expect(page).to_have_url(f"{base_url}/")
        # A failure is not an answer, so the next page asks again.
        assert page.evaluate(f"sessionStorage.getItem('{ATTENTION_KEY}')") is None, case


def test_an_attention_address_outside_the_feature_is_never_asked(
    page: Page, invite_code: str, base_url: str
):
    addresses = [
        "//example.com/waiting/api/attention",
        "https://example.com/waiting/api/attention",
        "/elsewhere/api/attention",
        "/waitingroom/api/attention",
        "/waiting",
    ]
    features = [
        {"name": f"F{i}", "path": "/waiting", "attention_url": address}
        for i, address in enumerate(addresses)
    ]
    requests: list = []
    # Before logging in, so every page the account sees has these features.
    page.on("request", lambda request: requests.append(request.url))
    with_attention(page, features)
    page.route("**/*attention*", lambda route: route.fulfill(json={"attention": True}))
    register_and_log_in(page, invite_code, base_url)

    expect(items(page)).to_have_count(2 + len(addresses))
    page.wait_for_timeout(300)
    assert [url for url in requests if "attention" in url] == []
    expect(page.locator("platform-nav .dot")).to_have_count(0)


def test_attention_is_asked_at_most_once_a_minute(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    with_attention(page, [WAITING])
    page.route(ATTENTION, lambda route: route.fulfill(json={"attention": True}))
    requests = asked(page)

    page.reload()
    expect(waiting_link(page).locator(".dot")).to_have_count(1)
    page.goto("/settings/password")
    # The remembered answer draws the dot, without asking.
    expect(waiting_link(page).locator(".dot")).to_have_count(1)
    assert len(requests) == 1

    # Remembered in this tab's sessionStorage, with when it was asked.
    stored = page.evaluate(f"JSON.parse(sessionStorage.getItem('{ATTENTION_KEY}'))")
    assert stored["attention"] is True
    # Once the minute is over, the next page asks again.
    page.evaluate(
        f"""() => {{
            const key = '{ATTENTION_KEY}';
            const stored = JSON.parse(sessionStorage.getItem(key));
            stored.at -= 61 * 1000;
            sessionStorage.setItem(key, JSON.stringify(stored));
        }}"""
    )
    page.reload()
    expect(waiting_link(page).locator(".dot")).to_have_count(1)
    assert len(requests) == 2


def test_a_page_can_make_the_nav_ask_again(page: Page, invite_code: str, base_url: str):
    register_and_log_in(page, invite_code, base_url)
    with_attention(page, [WAITING])
    answers = [{"attention": True}, {"attention": False}]
    page.route(ATTENTION, lambda route: route.fulfill(json=answers.pop(0)))
    requests = asked(page)
    page.reload()
    expect(waiting_link(page).locator(".dot")).to_have_count(1)

    # As Dev flow's page does after a merge: the remembered answer is
    # forgotten and the address asked again, without reloading the page.
    page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")

    expect(waiting_link(page).locator(".dot")).to_have_count(0)
    expect(waiting_link(page)).to_have_accessible_name("Waiting")
    assert len(requests) == 2


def test_each_feature_shows_its_icon(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    drawn(page, email)

    # The names infra/features.toml gives, drawn in the menu on desktop and
    # the tab bar on phone.
    for name, icon in [("Review", "layers"), ("Dev flow", "git-pull-request")]:
        assert shapes_of(item(page, name)) == LUCIDE[icon], name
    # Home and Memory keep their own, since neither is a feature.
    assert shapes_of(item(page, "Home")) == LUCIDE["house"]
    assert shapes_of(item(page, "Memory")) == LUCIDE["database"]
    if viewport == "desktop":
        settings = side(page).get_by_role("link", name="Settings", exact=True)
        assert shapes_of(settings) == LUCIDE["settings"]
        chevron = item(page, "Dev flow").locator(".chevron")
        assert shapes_of(chevron) == LUCIDE["chevron-down"]
    capture(page, "nav-icons")


def test_an_unknown_icon_falls_back_to_the_box(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    # A name nav.js does not hold, none at all, and a name that is a key
    # every object inherits, which must not reach the drawing either; beside
    # them, one it holds, which draws its own.
    features = [
        {"name": "Unknown", "path": "/unknown", "icon": "comet"},
        {"name": "Plain", "path": "/plain"},
        {"name": "Inherited", "path": "/inherited", "icon": "constructor"},
        {"name": "Known", "path": "/known", "icon": "layers"},
    ]
    page.route("**/api/nav", lambda route: route.fulfill(json=nav_answer(features)))
    page.reload()

    bar = links_bar(page)
    expect(items(page)).to_have_text(
        in_order(page, ["Unknown", "Plain", "Inherited", "Known"])
    )
    for name in ["Unknown", "Plain", "Inherited"]:
        link = bar.get_by_role("link", name=name, exact=True)
        assert shapes_of(link) == LUCIDE["box"], name
    known = bar.get_by_role("link", name="Known", exact=True)
    assert shapes_of(known) == LUCIDE["layers"]


def test_login_and_register_pages_have_no_nav(page: Page):
    for path in ["/login", "/register"]:
        page.goto(path)
        expect(page.get_by_role("heading", level=1)).to_be_visible()
        expect(page.locator("platform-nav")).to_have_count(0)
        expect(page.get_by_role("navigation")).to_have_count(0)


def test_the_bar_files_are_served(page: Page):
    for path, kind in [
        ("/design/nav.js", "text/javascript"),
        ("/design/theme.js", "text/javascript"),
        ("/design/page.css", "text/css"),
    ]:
        response = page.request.get(path)
        assert response.status == 200, path
        assert response.headers["content-type"].startswith(kind), path
        assert response.headers.get("cache-control") == "no-cache", path


@pytest.mark.parametrize("theme", THEMES)
def test_the_bar_passes_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    email = register_and_log_in(page, invite_code, base_url)
    # With every part open, so each page's link is checked too.
    page.evaluate(
        """localStorage.setItem("platform-nav-open", JSON.stringify(
            { open: ["/devflow", "/review", "/brain"], in: "/" }))"""
    )
    remember_theme(page, theme)
    drawn(page, email)
    if viewport == "desktop":
        expect(side(page).locator(".pages:visible")).to_have_count(3)
    page.evaluate("document.fonts.ready.then(() => null)")
    page.add_script_tag(path=str(AXE))
    check = """() => axe.run({ include: [["platform-nav"]] }).then(result =>
        result.violations.map(v => ({
            id: v.id,
            targets: v.nodes.map(node => node.target.join(" ")),
        })))"""

    assert page.evaluate(check) == []
    capture(page, f"nav-{theme}")

    pill(page, email).click()
    account_menu = page.locator("platform-nav .menu")
    expect(account_menu.get_by_role("link", name="Settings")).to_be_visible()
    assert page.evaluate(check) == []
    capture(page, f"nav-user-menu-{theme}")
