"""The memory centre, the brain's own application at /brain, opened from the
nav bar. See "The brain owns its own surface" in
Brain/docs/brain-architecture.md and "The memory centre" in Brain/README.md."""

import re
from pathlib import Path
from urllib.parse import urlparse

import pytest
from playwright.sync_api import Page, expect

from conftest import (
    VIEWPORTS,
    capture,
    expect_current_part,
    expect_menu_drawn,
    go_to_page,
    nav_part,
    press_part,
    register_and_log_in,
)

THEMES = ["light", "dark"]
AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
STORAGE_KEY = "platform-theme"

# Each section's page in the menu and its address, in order.
SECTIONS = [
    ("About you", "/brain"),
    ("Rules", "/brain/rules"),
    ("Knowledge", "/brain/knowledge"),
    ("History", "/brain/history"),
    ("Activity", "/brain/activity"),
]


def page_scrolls_sideways(page: Page) -> bool:
    return page.evaluate(
        "() => document.documentElement.scrollWidth > window.innerWidth"
    )


def open_memory(page: Page, invite_code: str, base_url: str) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto("/brain")
    expect(page.get_by_role("heading", name="About you", level=1)).to_be_visible()


def test_memory_opens_from_the_navigation(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    # Memory is fixed: last of the parts in the menu, and on phone before
    # Settings, the menu's bottom, in the order a reader meets them.
    parts = page.locator(
        "platform-nav .parts:visible > li > .row, platform-nav .links:visible > li > a"
    )
    if viewport == "desktop":
        expect(parts).to_have_text(["Home", "Dev flow", "Review", "Memory"])
    else:
        expect(parts).to_have_text(["Home", "Dev flow", "Review", "Memory", "Settings"])
    memory = nav_part(page, "Memory")
    expect(memory.locator("svg").first).to_be_visible()
    expect(memory).not_to_have_class(re.compile(r"\bhere\b"))
    expect(memory).not_to_have_attribute("aria-current", "page")

    press_part(page, "Memory", "/brain")

    expect(page).to_have_url(f"{base_url}/brain")
    expect_current_part(page, "Memory")
    expect(nav_part(page, "Home")).not_to_have_attribute("aria-current", "page")
    # The page starts with its own name, and the menu is the way between
    # the sections: there are no tabs.
    expect(page.get_by_role("heading", level=1)).to_have_text("About you")
    expect(
        page.get_by_text(
            "What the platform and its agents believe about you. "
            "Correct anything that is wrong."
        )
    ).to_be_visible()
    expect(page.get_by_role("tab")).to_have_count(0)


def test_each_section_opens_from_the_menu_and_its_address(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_memory(page, invite_code, base_url)

    for name, path in SECTIONS[1:]:
        go_to_page(page, name)

        expect(page).to_have_url(f"{base_url}{path}")
        expect(page.get_by_role("main", name=name)).to_be_visible()

        # The address alone opens the same section.
        page.goto(path)
        expect(page.get_by_role("main", name=name)).to_be_visible()

    # Back returns to the section before the last one opened.
    page.go_back()
    expect(page).to_have_url(f"{base_url}{SECTIONS[-2][1]}")


def test_an_unknown_section_says_so(page: Page, invite_code: str, base_url: str):
    open_memory(page, invite_code, base_url)

    page.goto("/brain/no-such-section")

    expect(page.get_by_text("There is no such section", exact=True)).to_be_visible()
    page.get_by_role("link", name="Go to About you", exact=True).click()
    expect(page.get_by_role("main", name="About you")).to_be_visible()


def test_ask_is_no_longer_a_page(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_memory(page, invite_code, base_url)
    expect_menu_drawn(page)

    # The menu lists Memory's five pages, and nothing else.
    names = [name for name, _ in SECTIONS]
    assert names == ["About you", "Rules", "Knowledge", "History", "Activity"]
    if viewport == "desktop":
        pages = page.locator("platform-nav .side ul.pages").get_by_role("link")
        expect(pages).to_have_text(names)
    else:
        options = (
            page.locator("platform-nav")
            .get_by_label("Page", exact=True)
            .locator("option")
        )
        expect(options).to_have_text(names)

    page.goto("/brain/ask")

    # Not forwarded: Memory's not found, at the address asked for.
    expect(page).to_have_url(f"{base_url}/brain/ask")
    expect(page.get_by_role("heading", level=1)).to_have_text("Not found")
    expect(page.get_by_text("There is no such section", exact=True)).to_be_visible()
    capture(page, "memory-ask-not-found")


def test_without_a_session_the_core_decides(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    # An expired access token: refreshed, and back to the section.
    page.context.clear_cookies(name="__Host-access")

    page.goto("/brain/knowledge")

    expect(page).to_have_url(f"{base_url}/brain/knowledge")
    expect(page.get_by_role("main", name="Knowledge")).to_be_visible()

    # No session at all: the login page, with the way back.
    page.context.clear_cookies()
    page.goto("/brain/rules")
    expect(page).to_have_url(re.compile(r"/login\?return_to=%2Fbrain%2Frules$"))


def test_the_memory_centre_loads_nothing_from_outside(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    requested: list[str] = []
    page.on("request", lambda request: requested.append(request.url))

    page.goto("/brain")
    page.evaluate("document.fonts.ready.then(() => null)")
    for name, _ in SECTIONS:
        go_to_page(page, name)
        expect(page.get_by_role("main", name=name)).to_be_visible()

    assert any(urlparse(url).path.startswith("/brain/assets/") for url in requested)
    # Another host, or another port of this one, is another origin.
    platform = urlparse(base_url).netloc
    outside = [url for url in requested if urlparse(url).netloc != platform]
    assert outside == []


@pytest.mark.parametrize("theme", THEMES)
def test_the_memory_centre_passes_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    open_memory(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    expect(page.get_by_role("main", name="About you")).to_be_visible()
    # The bar has drawn once more with the account, so it is checked whole.
    expect_menu_drawn(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    page.add_script_tag(path=str(AXE))

    violations = page.evaluate(
        """() => axe.run().then(result => result.violations.map(v => ({
            id: v.id,
            targets: v.nodes.map(node => node.target.join(" ")),
        })))"""
    )

    assert violations == []
    capture(page, f"memory-frame-{theme}")


def test_on_phone_the_sections_are_the_menus_select_and_the_page_does_not_scroll(
    page: Page, invite_code: str, base_url: str
):
    page.set_viewport_size(VIEWPORTS["phone"])
    open_memory(page, invite_code, base_url)

    expect(page.get_by_role("tab")).to_have_count(0)
    select = page.locator("platform-nav").get_by_label("Page", exact=True)
    expect(select).to_be_visible()
    expect(select.locator("option")).to_have_text([name for name, _ in SECTIONS])
    assert not page_scrolls_sideways(page), "the page scrolls sideways"

    select.select_option(label="Rules")

    expect(page).to_have_url(f"{base_url}/brain/rules")
    expect(page.get_by_role("main", name="Rules")).to_be_visible()
    assert not page_scrolls_sideways(page), "the page scrolls sideways"
