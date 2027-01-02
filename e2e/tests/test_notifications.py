"""The notification service's page, /notifications, in the platform's frame.
It lists nothing yet: the list of what the platform told the owner is a later
card. See notifications/README.md."""

import re
from pathlib import Path

from playwright.sync_api import Page, expect

from conftest import log_in, register

AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"


def test_the_notifications_page_opens(page: Page, invite_code: str, base_url: str):
    email, password = register(page, invite_code)

    # Without a session, the service sends the browser to the core's refresh,
    # which sends it on to the login page with the way back.
    page.goto("/notifications")
    expect(page).to_have_url(re.compile(r"/login\?return_to=%2Fnotifications$"))

    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/notifications")

    # The page's one title, naming its main and the browser tab.
    expect(page.get_by_role("heading", level=1)).to_have_count(1)
    expect(page.get_by_role("heading", name="Notifications", level=1)).to_be_visible()
    expect(page.get_by_role("main", name="Notifications")).to_be_visible()
    expect(page).to_have_title("Notifications · Platform")

    # In the platform's frame: the menu the nav bar draws, with its way home.
    nav = page.get_by_role("navigation", name="Platform")
    expect(nav.get_by_role("link", name="Home", exact=True).first).to_be_attached()
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]

    page.evaluate("document.fonts.ready.then(() => null)")
    page.add_script_tag(path=str(AXE))
    violations = page.evaluate(
        "() => axe.run().then(result => result.violations.map(v => v.id))"
    )
    assert violations == []
