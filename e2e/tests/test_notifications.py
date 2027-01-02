"""The list of notifications, /notifications: what the platform told the
owner in the last 30 days, with what is new marked, and the page a
notification on a device opens, /notifications/open/<id>, which marks it read
and goes on to what it is about. See "The list" in notifications/README.md."""

import json
import re
from datetime import datetime, timedelta
from pathlib import Path

from playwright.sync_api import Locator, Page, Route, expect

from conftest import capture, log_in, notify, register, register_and_log_in
from look import assert_headings_are_capitals, assert_nothing_scrolls_sideways

AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"

# The list's own route, and not its marking's, which are under it.
LIST = re.compile(r"/notifications/api/notifications(\?[^/]*)?$")


def listed(page: Page, count: int) -> list[dict]:
    """The account's list once the service's loop has sent `count` to it,
    newest first, as the API answers it."""
    notifications: list[dict] = []

    def sent() -> int:
        nonlocal notifications
        answer = page.request.get("/notifications/api/notifications")
        assert answer.status == 200, answer.text()
        notifications = answer.json()["notifications"]
        return len(notifications)

    for _ in range(60):
        if sent() >= count:
            break
        page.wait_for_timeout(250)
    assert len(notifications) == count, notifications
    return notifications


def unread(page: Page) -> int:
    answer = page.request.get("/notifications/api/unread")
    assert answer.status == 200, answer.text()
    return answer.json()["unread"]


def expect_unread(page: Page, count: int) -> None:
    """Waits for the number of unread to become `count`, as the page marks
    what it showed once it has drawn it."""
    for _ in range(40):
        if unread(page) == count:
            return
        page.wait_for_timeout(250)
    assert unread(page) == count


def row(page: Page, title: str) -> Locator:
    return page.get_by_role("main").get_by_role("link", name=re.compile(f"^{title}"))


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
    expect(page.get_by_text("Nothing yet")).to_be_visible()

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

    # Without a session, the page for one notification gets the same refresh,
    # its id and the path beside it kept for the way back.
    page.context.clear_cookies()
    page.goto(
        "/notifications/open/0190a8f0-0000-7000-8000-000000000001?path=%2Fsettings"
    )
    expect(page).to_have_url(
        re.compile(
            r"/login\?return_to=%2Fnotifications%2Fopen%2F"
            r"0190a8f0-0000-7000-8000-000000000001%3Fpath%3D%252Fsettings$"
        )
    )


def test_an_empty_list_says_what_shows_here(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/notifications")

    main = page.get_by_role("main")
    expect(main.get_by_text("Nothing yet")).to_be_visible()
    expect(
        main.get_by_text("What the platform tells you about shows here for 30 days.")
    ).to_be_visible()
    # With no device on, the way to turn one on, as Settings at the top right.
    expect(main.get_by_role("link", name="Turn on notifications")).to_have_attribute(
        "href", "/notifications/settings"
    )
    expect(main.get_by_role("link", name="Settings")).to_have_attribute(
        "href", "/notifications/settings"
    )
    assert_nothing_scrolls_sideways(page)
    assert_headings_are_capitals(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "notifications-list-empty")


def test_i_open_what_a_notification_is_about(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    notify(
        page,
        "e2e-stopped-1",
        "A card stopped",
        "/settings",
        "#812 stopped: its check failed twice.",
    )
    listed(page, 1)

    # One sent with a source's key shows as new.
    page.goto("/notifications")
    stopped = row(page, "A card stopped")
    expect(stopped).to_contain_text("#812 stopped: its check failed twice.")
    expect(stopped).to_contain_text("Dev flow · Something stopped ·")
    expect(stopped.get_by_text("New", exact=True)).to_be_visible()
    expect_unread(page, 0)

    # A press opens its path; back in the list it is no longer new.
    stopped.click()
    expect(page).to_have_url(f"{base_url}/settings")
    page.go_back()
    expect(page).to_have_url(f"{base_url}/notifications")
    expect(row(page, "A card stopped")).to_be_visible()
    expect(row(page, "A card stopped").get_by_text("New", exact=True)).to_have_count(0)

    # A notification on a device opens the page for it, which marks it read
    # and replaces itself with its path.
    notify(
        page,
        "e2e-step-2",
        "Your step can be done",
        "/notifications/settings",
        "#40 Renew the domain.",
        group="step",
    )
    newest = listed(page, 2)[0]
    assert newest["read_at"] is None
    assert unread(page) == 1
    page.goto("/settings")
    page.goto(f"/notifications/open/{newest['id']}?path=%2Fnotifications%2Fsettings")
    expect(page).to_have_url(f"{base_url}/notifications/settings")
    assert unread(page) == 0
    # Replaced, so back goes to where the owner was before it.
    page.go_back()
    expect(page).to_have_url(f"{base_url}/settings")

    # Back in the list, neither is new.
    page.goto("/notifications")
    expect(row(page, "Your step can be done")).to_be_visible()
    expect(page.get_by_role("main").get_by_text("New", exact=True)).to_have_count(0)

    # An id that is unknown, or another's, goes to the list.
    page.goto(
        "/notifications/open/0190a8f0-0000-7000-8000-000000000001?path=%2Fsettings"
    )
    expect(page).to_have_url(f"{base_url}/notifications")
    page.goto("/notifications/open/not-one")
    expect(page).to_have_url(f"{base_url}/notifications")


def test_opening_the_list_marks_what_it_shows_read(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    notify(page, "e2e-a", "A worker is on hold", "/settings", "atlas rebuilds it.")
    notify(
        page,
        "e2e-b",
        "A card landed",
        "/settings",
        "#11 is in its feature.",
        group="ready",
    )
    listed(page, 2)
    assert unread(page) == 2

    # Reading the list and the number changes nothing; opening the page,
    # once it has drawn them, marks both read.
    assert unread(page) == 2
    page.goto("/notifications")
    main = page.get_by_role("main")
    expect(main.get_by_text("New", exact=True)).to_have_count(2)
    expect_unread(page, 0)

    # The marks stay until the owner leaves the page, so he sees what was new.
    page.wait_for_timeout(500)
    expect(main.get_by_text("New", exact=True)).to_have_count(2)

    # One that came after the page was read stays new for the next time.
    notify(page, "e2e-c", "A card stopped", "/settings", "#7 stopped.")
    listed(page, 3)
    assert unread(page) == 1
    page.reload()
    expect(row(page, "A card stopped").get_by_text("New", exact=True)).to_be_visible()
    expect(main.get_by_text("New", exact=True)).to_have_count(1)
    expect_unread(page, 0)
    page.reload()
    expect(row(page, "A card stopped")).to_be_visible()
    expect(main.get_by_text("New", exact=True)).to_have_count(0)


# What the picture shows, sent oldest first: the title, its group, how many
# days ago it is shown as sent, and whether it was read before.
OVER_SEVERAL_DAYS = [
    (
        "A card is on main",
        "ready",
        6,
        True,
        "#45 Round the totals to whole öre merged in ledgerline.",
    ),
    (
        "A worker is on hold",
        "stopped",
        3,
        True,
        "ledgerline-atlas-2 waits while atlas rebuilds it on the new recipe.",
    ),
    (
        "A card asked a question",
        "answer",
        3,
        True,
        "#12 Split a budget between two people asked how to split an odd öre.",
    ),
    (
        "A card landed",
        "ready",
        1,
        True,
        "#11 Invite someone to a household by email is in Budgets shared with a household.",
    ),
    (
        "Your step can be done",
        "step",
        1,
        False,
        "#40 Renew the domain ledgerline.app: the domain runs out at the end of next month.",
    ),
    (
        "A feature is ready to merge",
        "ready",
        0,
        False,
        "A report for each month passed its review, with two decisions open.",
    ),
    (
        "A card stopped",
        "stopped",
        0,
        False,
        "#7 Export a hike as a GPX file in trailnotes reached the most turns a run may take.",
    ),
]


def test_the_list_over_several_days(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    for n, (title, group, _, _, body) in enumerate(OVER_SEVERAL_DAYS):
        notify(page, f"e2e-days-{n}", title, "/settings", body, group=group)
    sent = listed(page, len(OVER_SEVERAL_DAYS))
    days_ago = {title: days for title, _, days, _, _ in OVER_SEVERAL_DAYS}
    for notification in sent:
        if next(
            read for t, _, _, read, _ in OVER_SEVERAL_DAYS if t == notification["title"]
        ):
            marked = page.request.post(
                f"/notifications/api/notifications/{notification['id']}/read",
                headers={"Origin": base_url},
            )
            assert marked.status == 200, marked.text()

    # A source cannot send one in the past, so the list's answer is moved
    # back by days on its way to the page, as sent over a week.
    def over_days(route: Route) -> None:
        if route.request.method != "GET":
            route.continue_()
            return
        answer = route.fetch()
        page_of = answer.json()
        for notification in page_of["notifications"]:
            at = datetime.fromisoformat(notification["sent_at"])
            moved = at - timedelta(days=days_ago[notification["title"]])
            notification["sent_at"] = moved.isoformat()
        page_of["notifications"].sort(key=lambda n: n["sent_at"], reverse=True)
        route.fulfill(response=answer, body=json.dumps(page_of))

    page.route(LIST, over_days)
    page.goto("/notifications")
    main = page.get_by_role("main")
    expect(main.get_by_role("link", name=re.compile("^A card stopped"))).to_be_visible()
    headings = main.get_by_role("heading", level=2)
    expect(headings).to_have_count(4)
    expect(headings.nth(0)).to_have_text("Today")
    expect(headings.nth(1)).to_have_text("Yesterday")
    expect(main.get_by_text("New", exact=True)).to_have_count(3)
    expect(main.get_by_role("link", name="Settings")).to_have_attribute(
        "href", "/notifications/settings"
    )
    assert_nothing_scrolls_sideways(page)
    assert_headings_are_capitals(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "notifications-list")
