"""The owner's agent keys, on /settings/agents, reached from "Agent keys" on
Settings, which the nav's user menu leads to: a key is made with a name, a
level and the password, shown once, listed with when it was last used, and
taken away. See "Agent keys" in Core/docs/core-architecture.md."""

import re

from playwright.sync_api import Page, expect

from conftest import capture, log_in, register

EVERYTHING_HINT = "Only for a chat you sit in yourself."


def make_key(page: Page, name: str, level: str, password: str) -> None:
    page.fill("[name=name]", name)
    page.locator(f"input[name=level][value={level}]").check()
    page.fill("[name=current_password]", password)
    page.get_by_role("button", name="Make key").click()


def rows(page: Page):
    return page.locator(".key-row")


def assert_fits(page: Page) -> None:
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]


def test_owner_makes_a_key_and_takes_it_away(
    page: Page, base_url: str, invite_code: str, viewport: str
):
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")

    nav = page.get_by_role("navigation")
    nav.get_by_role("button", name=email, exact=True).click()
    # The account menu's; the menu at the side holds Settings too.
    nav.locator("#user-menu").get_by_role("link", name="Settings", exact=True).click()
    expect(page).to_have_url(f"{base_url}/settings")
    page.get_by_role("main").get_by_role("link", name="Agent keys").click()
    expect(page).to_have_url(f"{base_url}/settings/agents")
    expect(page.get_by_role("heading", name="Agent keys")).to_be_visible()
    expect(page.get_by_text("No agent keys yet.")).to_be_visible()

    # A wrong password makes nothing, and the error is on its field.
    make_key(page, "Claude", "read", "not-the-password")
    expect(page.get_by_role("alert")).to_have_text(
        "Error: Current password is incorrect."
    )
    expect(page.locator("[name=name]")).to_have_value("")
    expect(rows(page)).to_have_count(0)

    make_key(page, "Claude on the laptop", "read", password)
    key = page.locator("code.key")
    expect(key).to_have_text(re.compile(r"^pak_[A-Za-z0-9_-]{43}$"))
    expect(page.get_by_text("It is not shown again.", exact=False)).to_be_visible()
    made = rows(page).filter(has_text="Claude on the laptop")
    expect(made).to_contain_text("read")
    expect(made).to_contain_text("never used")
    assert_fits(page)
    capture(page, "settings-agents-new-key")
    shown = key.inner_text()

    # Never shown again.
    page.goto("/settings/agents")
    expect(page.locator("code.key")).to_have_count(0)
    assert shown not in page.content()
    made = rows(page).filter(has_text="Claude on the laptop")
    expect(made).to_contain_text("never used")

    # One of each level, for the picture of the list.
    make_key(page, "Claude in the review chat", "change", password)
    make_key(page, "Claude, sitting with me", "everything", password)
    page.goto("/settings/agents")
    expect(rows(page)).to_have_count(3)
    everything = rows(page).filter(has_text="Claude, sitting with me")
    expect(everything.locator(".hint")).to_have_text(EVERYTHING_HINT)
    assert_fits(page)
    capture(page, "settings-agents")

    page.get_by_role("button", name="Take away Claude on the laptop").click()
    expect(page).to_have_url(f"{base_url}/settings/agents?taken=1")
    expect(page.get_by_role("status")).to_contain_text("Key taken away.")
    expect(rows(page)).to_have_count(2)
    expect(rows(page).filter(has_text="Claude on the laptop")).to_have_count(0)
