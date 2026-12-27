"""Canary, a feature in another language behind the same proxy, knowing who is
asking from the core's token. See "How a feature authenticates" in
High-level/docs/feature-contract.md."""

import re

from playwright.sync_api import Page, expect

from conftest import capture, log_in, register

# How far from the window's top the page's title starts at most: there is
# no top bar above it.
TOP_ROOM = 40


def test_canary_knows_who_i_am(
    page: Page, invite_code: str, viewport: str, base_url: str
):
    email, password = register(page, invite_code)

    # Not logged in: canary sends the browser to the core, which sends it on
    # to the login page with the way back.
    page.goto("/canary")
    expect(page).to_have_url(re.compile(r"/login\?return_to=%2Fcanary$"))

    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/canary")

    # The API, asked with the page's own cookies, is the reference for who
    # this is, so the test does not depend on what the core's pages print.
    whoami = page.request.get("/canary/api/whoami")
    assert whoami.status == 200
    account_id = whoami.json()["account_id"]

    expect(page.get_by_role("heading", name="Canary", level=1)).to_be_visible()
    expect(page.get_by_text(account_id)).to_be_visible()

    nav = page.get_by_role("navigation")
    # Canary, a technical check, is reached from Settings, not the menu.
    expect(nav.get_by_role("link", name="Home", exact=True)).to_be_visible()
    expect(nav.get_by_text("Canary", exact=True)).to_have_count(0)
    # Not in the menu, so nothing there is marked, and the page has no path:
    # its title, at the top of the window, says where it is.
    expect(page.locator("platform-nav [aria-current]")).to_have_count(0)
    expect(page.locator("platform-nav .here")).to_have_count(0)
    main = page.get_by_role("main")
    expect(main.get_by_role("navigation", name="Where you are")).to_have_count(0)
    title = page.get_by_role("heading", name="Canary", level=1)
    assert title.bounding_box()["y"] <= TOP_ROOM

    # The page takes the shell from /design/page.css, not from the core's
    # stylesheet: the element holds no room in the page's flow, and the page
    # never scrolls sideways at phone width.
    assert page.locator("platform-nav").bounding_box()["height"] == 0
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]

    capture(page, "canary-signed-in")

    # The page does not move when /design/nav.js renders the menu: with the
    # script never arriving, the title is where it was.
    drawn_at = title.bounding_box()
    page.route("**/design/nav.js", lambda route: route.abort())
    page.reload()
    expect(title).to_be_visible()
    assert page.locator("platform-nav").bounding_box()["height"] == 0
    assert title.bounding_box() == drawn_at
