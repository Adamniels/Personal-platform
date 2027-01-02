"""The bell: how many notifications are new, in the menu on every page, and
the way to the list, /notifications. On desktop the row "Notifications" right
above Settings at the menu's bottom; on the phone, where the five tabs are
taken, the number on the Settings tab, and Settings begins with a card of one
row to the list. The number is asked from the notification service's
/notifications/api/unread as an attention address is, remembered for a minute
and asked again on `platform-nav-attention`, and never waited for. See
"Navigation" in High-level/docs/platform-architecture.md and section 3 of
design/DESIGN.md."""

import contextlib
import re
import uuid

from playwright.sync_api import Error as PlaywrightError
from playwright.sync_api import Locator, Page, Route, expect

from conftest import (
    VIEWPORTS,
    capture,
    expect_menu_drawn,
    notify,
    register_and_log_in,
)

UNREAD = "**/notifications/api/unread"
# Lucide 1.72.0's bell, as nav.js draws it.
BELL = [
    ["path", {"d": "M10.268 21a2 2 0 0 0 3.464 0"}],
    [
        "path",
        {
            "d": "M3.262 15.326A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.673C19.41 13.956 "
            "18 12.499 18 8A6 6 0 0 0 6 8c0 4.499-1.411 5.956-2.738 7.326"
        },
    ],
]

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


def side(page: Page) -> Locator:
    return page.locator("platform-nav .side")


def bell(page: Page) -> Locator:
    """The row Notifications in the menu's foot, whatever number it carries."""
    return side(page).locator('.foot a.row[href="/notifications"]')


def settings_row(page: Page) -> Locator:
    return side(page).get_by_role("link", name="Settings", exact=True)


def settings_tab(page: Page) -> Locator:
    return page.locator('platform-nav .links > li > a[href="/settings"]')


def told_card(page: Page) -> Locator:
    """The card at the top of Settings, with its one row to the list."""
    return page.get_by_role("main").get_by_role("region", name="Notifications")


def send(page: Page, count: int) -> None:
    """Sends `count` notifications to the account, as Dev flow does, and
    waits until the service counts them all as new."""
    for n in range(count):
        notify(
            page,
            id=f"bell-{uuid.uuid4()}",
            title=f"Card {n + 1} stopped",
            path="/devflow",
            body="Its check failed twice.",
        )
    for _ in range(60):
        answer = page.request.get("/notifications/api/unread")
        assert answer.status == 200, answer.text()
        if answer.json()["unread"] == count:
            return
        page.wait_for_timeout(250)
    raise AssertionError(f"the service never counted {count} new")


def ask_again(page: Page) -> None:
    """What the list dispatches once it has marked something read: the menu
    forgets the number it remembered and asks again. Here it stands in for
    the minute a person would wait, since the menu asked when the account
    was made, before anything was sent."""
    page.evaluate("window.dispatchEvent(new Event('platform-nav-attention'))")


def shapes_of(link: Locator) -> list[list]:
    return link.locator("svg").first.evaluate(
        """svg => [...svg.children].map(shape => [
            shape.tagName,
            Object.fromEntries([...shape.attributes].map(a => [a.name, a.value])),
        ])"""
    )


def test_the_bell_shows_how_many_are_new(page: Page, invite_code: str, base_url: str):
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)
    expect_menu_drawn(page)

    # With nothing new, the row and no number.
    expect(bell(page)).to_have_accessible_name("Notifications")
    expect(bell(page).locator(".unread")).to_have_count(0)

    send(page, 3)
    ask_again(page)

    # The menu's row says 3, and a reader hears it with the name.
    number = bell(page).locator(".unread")
    expect(number).to_have_text("3")
    expect(bell(page)).to_have_accessible_name("Notifications, 3 new")
    expect(
        side(page).get_by_role("link", name="Notifications, 3 new", exact=True)
    ).to_be_visible()
    expect(bell(page)).to_have_attribute("href", "/notifications")
    # Plain mono text in --text-3, as a page's number is, never amber.
    style = number.evaluate(
        """el => {
            const s = getComputedStyle(el);
            return {color: s.color, background: s.backgroundColor, font: s.fontFamily};
        }"""
    )
    assert style["color"] == resolve(page, "--text-3", "color")
    assert style["background"] == "rgba(0, 0, 0, 0)"
    assert style["font"] == resolve(page, "--font-mono", "font-family")
    assert style["color"] != resolve(page, "--accent", "color")

    # Right above Settings, in the menu's foot, 44px high with Lucide's bell.
    row = bell(page).bounding_box()
    below = settings_row(page).bounding_box()
    assert row is not None and below is not None
    assert row["height"] == 44
    assert row["y"] + row["height"] <= below["y"] <= row["y"] + row["height"] + 8
    assert shapes_of(bell(page)) == BELL
    assert bell(page).locator("svg").first.bounding_box()["width"] == 20
    # Not the page the person is on.
    expect(bell(page)).not_to_have_attribute("aria-current", "page")
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "menu-bell-with-new")

    # Settings takes the menu's number, in its first card.
    settings_row(page).click()
    expect(page).to_have_url(f"{base_url}/settings")
    row_link = told_card(page).get_by_role("link")
    expect(row_link).to_have_count(1)
    expect(row_link).to_contain_text("Notifications")
    expect(row_link).to_contain_text("What the platform has told you")
    expect(row_link.locator("platform-unread .shown")).to_have_text("3")
    expect(row_link).to_have_accessible_name(re.compile(r"^Notifications.*3 new$"))
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "settings-with-notifications")

    # Past 99, "99+".
    page.route(UNREAD, lambda route: route.fulfill(json={"unread": 120}))
    ask_again(page)
    expect(number).to_have_text("99+")
    expect(bell(page)).to_have_accessible_name("Notifications, 120 new")
    expect(row_link.locator("platform-unread .shown")).to_have_text("99+")
    page.unroute(UNREAD)
    ask_again(page)
    expect(number).to_have_text("3")

    # Opening the list marks them read, and the number goes.
    bell(page).click()
    expect(page).to_have_url(f"{base_url}/notifications")
    expect(
        page.get_by_role("main").get_by_role("link", name=re.compile("^Card 3"))
    ).to_be_visible()
    expect(bell(page).locator(".unread")).to_have_count(0)
    expect(bell(page)).to_have_accessible_name("Notifications")
    # And it stays gone on the next page, which remembers the new answer.
    page.goto("/")
    expect_menu_drawn(page)
    expect(bell(page)).to_have_accessible_name("Notifications")
    expect(bell(page).locator(".unread")).to_have_count(0)


def test_the_bell_on_the_phone(page: Page, invite_code: str, base_url: str):
    page.set_viewport_size(VIEWPORTS["phone"])
    register_and_log_in(page, invite_code, base_url)
    expect_menu_drawn(page)
    send(page, 3)
    ask_again(page)

    # No sixth tab: the Settings tab carries the number on its icon's corner.
    tabs = page.locator("platform-nav .links > li > a:visible")
    expect(tabs).to_have_count(5)
    expect(tabs.locator(".label")).to_have_text(
        ["Home", "Dev flow", "Review", "Memory", re.compile("^Settings")]
    )
    number = settings_tab(page).locator(".unread")
    expect(number).to_have_text("3")
    expect(settings_tab(page)).to_have_accessible_name("Settings, 3 new")
    style = number.evaluate(
        """el => {
            const s = getComputedStyle(el);
            return {color: s.color, background: s.backgroundColor, ring: s.boxShadow};
        }"""
    )
    assert style["background"] == resolve(page, "--surface-3", "background-color")
    assert style["color"] == resolve(page, "--text", "color")
    assert resolve(page, "--surface", "color") in style["ring"]
    # On the icon's corner, within the tab.
    icon = settings_tab(page).locator("svg").first.bounding_box()
    badge = number.bounding_box()
    tab = settings_tab(page).bounding_box()
    assert icon is not None and badge is not None and tab is not None
    assert badge["x"] > icon["x"] and badge["y"] < icon["y"] + icon["height"]
    assert badge["x"] + badge["width"] <= tab["x"] + tab["width"] + 1
    # The desktop menu's row is not shown.
    expect(bell(page)).not_to_be_visible()
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "menu-bell-with-new")

    # Settings begins with the row Notifications, with the number.
    settings_tab(page).click()
    expect(page).to_have_url(f"{base_url}/settings")
    card = told_card(page)
    account = page.get_by_role("main").get_by_role("region", name="Account")
    card_box, account_box = card.bounding_box(), account.bounding_box()
    assert card_box is not None and account_box is not None
    assert card_box["y"] + card_box["height"] < account_box["y"]
    row_link = card.get_by_role("link")
    expect(row_link).to_contain_text("Notifications")
    expect(row_link.locator("platform-unread .shown")).to_have_text("3")
    # The account's row to the choices is Notification settings now.
    expect(
        account.get_by_role("link", name=re.compile("^Notification settings"))
    ).to_have_attribute("href", "/notifications/settings")
    assert page.evaluate("document.documentElement.scrollWidth") <= 390
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "settings-with-notifications")

    # It opens the list, which marks them read, and the number goes.
    row_link.click()
    expect(page).to_have_url(f"{base_url}/notifications")
    expect(settings_tab(page).locator(".unread")).to_have_count(0)
    expect(settings_tab(page)).to_have_accessible_name("Settings")


def test_the_menu_works_without_the_notification_service(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    held: list[Route] = []
    failures = [
        ("failing", lambda route: route.fulfill(status=503)),
        ("unreachable", lambda route: route.abort()),
        ("not the shape", lambda route: route.fulfill(json={"unread": "3"})),
        ("slow", lambda route: held.append(route)),
    ]
    # The service fails from the first page on. Routed only after logging in,
    # the front page's real answer, still on its way, could land after the
    # clearing below and be remembered, and the menu would then not ask.
    current = [failures[0][1]]
    page.route(UNREAD, lambda route: current[0](route))
    register_and_log_in(page, invite_code, base_url)
    for case, handler in failures:
        current[0] = handler
        # Nothing remembered, so the menu asks.
        page.evaluate("sessionStorage.clear()")
        page.goto("/")

        # Drawn as before, the row there and no number.
        expect_menu_drawn(page)
        if viewport == "desktop":
            expect(bell(page)).to_be_visible()
            expect(bell(page)).to_have_accessible_name("Notifications")
            expect(settings_row(page)).to_be_visible()
        else:
            expect(settings_tab(page)).to_have_accessible_name("Settings")
        expect(page.locator("platform-nav .unread")).to_have_count(0)
        if case == "slow":
            assert len(held) == 1
            # The menu gives up on it after 5 seconds: a late answer is no
            # answer. The request was given up, so answering may fail.
            page.wait_for_timeout(5500)
            with contextlib.suppress(PlaywrightError):
                held[0].fulfill(json={"unread": 3})
            page.wait_for_timeout(300)
            expect(page.locator("platform-nav .unread")).to_have_count(0)
        # Nothing is remembered from a failure.
        assert (
            page.evaluate(
                "sessionStorage.getItem('platform-nav-attention:/notifications/api/unread')"
            )
            is None
        ), case

        # Settings has its row, without a number.
        page.goto("/settings")
        expect(told_card(page).get_by_role("link")).to_contain_text("Notifications")
        expect(told_card(page).locator("platform-unread")).to_be_attached()
        expect(told_card(page).locator("platform-unread .shown")).to_have_count(0)


def test_the_bell_marks_its_page(page: Page, invite_code: str, base_url: str):
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)

    # On the list, the row is the active one.
    page.goto("/notifications")
    expect_menu_drawn(page)
    expect(bell(page)).to_have_attribute("aria-current", "page")
    expect(bell(page)).to_have_class(re.compile(r"\bhere\b"))
    assert bell(page).evaluate("el => getComputedStyle(el).backgroundColor") == resolve(
        page, "--text", "background-color"
    )
    expect(settings_row(page)).not_to_have_attribute("aria-current", "page")
    expect(side(page).locator('[aria-current="page"]')).to_have_count(1)

    # On Notification settings, a page under Settings, Settings is.
    page.goto("/notifications/settings")
    expect(settings_row(page)).to_have_attribute("aria-current", "page")
    expect(bell(page)).not_to_have_attribute("aria-current", "page")
    expect(bell(page)).not_to_have_class(re.compile(r"\bhere\b"))
