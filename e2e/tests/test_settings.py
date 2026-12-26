"""Settings, the core's /settings: the account and the platform's own state on
one page, reached from the nav's account menu, leading to each account page
and back, and the theme button, <platform-theme> from /design/nav.js. See
"The settings page" in Core/docs/core-architecture.md."""

import re

from playwright.sync_api import Locator, Page, expect

from conftest import capture, register_and_log_in
from look import assert_nothing_scrolls_sideways

# Each row of the page that leads somewhere, in its card, and the heading of
# the page it leads to.
ROWS = [
    ("Change password", "/settings/password", "Change your password"),
    ("Agent keys", "/settings/agents", "Agent keys"),
    ("Log out", "/auth/logout", "Log out"),
    ("Login check (Canary)", "/canary", "Canary"),
]


def main(page: Page) -> Locator:
    return page.get_by_role("main")


def card(page: Page, name: str) -> Locator:
    return main(page).get_by_role("region", name=name)


def theme_button(page: Page) -> Locator:
    return main(page).get_by_role("button", name=re.compile("^(Light|Dark) mode$"))


def open_settings(page: Page, email: str, base_url: str) -> None:
    """From the account menu, as a person would."""
    nav = page.get_by_role("navigation")
    nav.get_by_role("button", name=email, exact=True).click()
    # The account menu's; the menu at the side holds Settings too.
    nav.locator("#user-menu").get_by_role("link", name="Settings", exact=True).click()
    expect(page).to_have_url(f"{base_url}/settings")
    expect(page.get_by_role("heading", name="Settings", level=1)).to_be_visible()
    expect(page).to_have_title("Settings · Platform")


def test_settings_leads_to_every_account_page(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    email = register_and_log_in(page, invite_code, base_url)
    open_settings(page, email, base_url)

    account = card(page, "Account")
    system = card(page, "System")
    expect(account.get_by_text(email, exact=True)).to_be_visible()
    expect(account.locator("li")).to_have_text(
        ["Change password", "Agent keys", re.compile("^(Light|Dark) mode$"), "Log out"]
    )
    expect(system.get_by_role("link")).to_have_text(["Login check (Canary)"])

    # Two cards side by side on desktop, stacked on phone.
    account_box, system_box = account.bounding_box(), system.bounding_box()
    assert account_box is not None and system_box is not None
    if viewport == "desktop":
        assert account_box["y"] == system_box["y"]
        assert account_box["x"] + account_box["width"] < system_box["x"]
    else:
        assert account_box["y"] + account_box["height"] < system_box["y"]
        assert account_box["x"] == system_box["x"]
    # Each row is pressed whole: as wide as its card's list.
    for row in [*account.locator("li").all(), *system.locator("li").all()]:
        pressed = row.locator("a, button")
        row_box, pressed_box = row.bounding_box(), pressed.bounding_box()
        assert row_box is not None and pressed_box is not None
        assert pressed_box["width"] == row_box["width"]
        assert pressed_box["height"] >= 44
    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "settings")

    for name, path, heading in ROWS:
        main(page).get_by_role("link", name=name, exact=True).click()
        expect(page).to_have_url(f"{base_url}{path}")
        expect(page.get_by_role("heading", name=heading, level=1)).to_be_visible()
        page.go_back()
        expect(page).to_have_url(f"{base_url}/settings")
        expect(page.get_by_role("heading", name="Settings", level=1)).to_be_visible()


def test_the_theme_can_be_changed_on_settings(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    page.emulate_media(color_scheme="light")
    email = register_and_log_in(page, invite_code, base_url)
    open_settings(page, email, base_url)
    root = page.locator("html")
    expect(root).not_to_have_attribute("data-theme", re.compile("."))
    # It says the mode it changes to.
    expect(theme_button(page)).to_have_text("Dark mode")

    # The page changes at once, with no reload, and the button says what a
    # press does now; so does the menu's, the same button.
    theme_button(page).click()
    expect(root).to_have_attribute("data-theme", "dark")
    expect(theme_button(page)).to_have_text("Light mode")
    assert page.evaluate("performance.getEntriesByType('navigation').length") == 1
    if viewport == "desktop":
        side = page.locator("platform-nav .side")
        expect(
            side.get_by_role("button", name="Light mode", exact=True)
        ).to_be_visible()

    # The choice holds after a reload.
    page.reload()
    expect(root).to_have_attribute("data-theme", "dark")
    expect(theme_button(page)).to_have_text("Light mode")

    theme_button(page).click()
    expect(root).to_have_attribute("data-theme", "light")
    expect(theme_button(page)).to_have_text("Dark mode")
    page.reload()
    expect(root).to_have_attribute("data-theme", "light")
    expect(theme_button(page)).to_have_text("Dark mode")
