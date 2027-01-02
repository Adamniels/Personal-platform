"""Turning on notifications on a device: the platform added to a Home Screen
by its web app manifest, and the page at /notifications/settings. See
"Devices" in notifications/README.md and "The design folder" in
infra/README.md."""

import json
import re
from collections.abc import Iterator

import pytest
from playwright.sync_api import BrowserType, Locator, Page, expect

from conftest import (
    VIEWPORTS,
    capture,
    notify,
    register_and_log_in,
    say_groups,
)
from look import assert_nothing_scrolls_sideways


def test_the_platform_can_be_added_to_the_home_screen(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)

    # Home and the notification service's page each link the one manifest
    # and the Home Screen icon.
    for path in ["/", "/notifications"]:
        page.goto(path)
        manifest = page.locator("head link[rel=manifest]")
        expect(manifest).to_have_attribute("href", "/design/manifest.webmanifest")
        expect(page.locator("head link[rel=apple-touch-icon]")).to_have_attribute(
            "href", "/design/icons/apple-touch-icon.png"
        )

    answer = page.request.get("/design/manifest.webmanifest")
    assert answer.status == 200
    assert answer.headers["content-type"].split(";")[0] == "application/manifest+json"
    manifest = json.loads(answer.text())
    assert manifest["name"] == manifest["short_name"] == "Platform"
    assert manifest["start_url"] == manifest["scope"] == "/"
    # iOS offers notifications only to a web app in one of these.
    assert manifest["display"] in ("standalone", "fullscreen")

    icons = [icon["src"] for icon in manifest["icons"]]
    assert {icon["sizes"] for icon in manifest["icons"]} == {"192x192", "512x512"}
    for src in [*icons, "/design/icons/apple-touch-icon.png"]:
        icon = page.request.get(src)
        assert icon.status == 200, src
        assert icon.headers["content-type"] == "image/png", src
        assert icon.body()[:8] == b"\x89PNG\r\n\x1a\n", src


# The browser's subscribing, stood in for: Chromium here has no push service
# to subscribe with, so PushManager answers with a subscription of its own,
# to an address on an allowed push service's host and with a real P-256 key,
# as Chrome's would be. The service fakes Web Push, so nothing is sent.
STAND_IN_SUBSCRIBING = """
(() => {
    if (typeof PushManager === "undefined") return;
    const base64url = (bytes) =>
        btoa(String.fromCharCode(...new Uint8Array(bytes)))
            .replace(/\\+/g, "-").replace(/\\//g, "_").replace(/=+$/, "");
    const bytes = (text) =>
        Uint8Array.from(atob(text.replace(/-/g, "+").replace(/_/g, "/")), (c) => c.charCodeAt(0));
    // Kept for the tab, so a reload finds it as a browser's own would.
    const KEPT = "e2e-stand-in-subscription";
    const from = (kept) => kept && {
        endpoint: kept.endpoint,
        expirationTime: null,
        options: { userVisibleOnly: true, applicationServerKey: bytes(kept.key).buffer },
        toJSON: () => ({ endpoint: kept.endpoint, expirationTime: null, keys: kept.keys }),
        unsubscribe: async () => { sessionStorage.removeItem(KEPT); return true; },
    };
    PushManager.prototype.getSubscription = async function () {
        return from(JSON.parse(sessionStorage.getItem(KEPT)));
    };
    PushManager.prototype.subscribe = async function (options) {
        const pair = await crypto.subtle.generateKey(
            { name: "ECDH", namedCurve: "P-256" }, true, ["deriveBits"]);
        const kept = {
            endpoint: `https://fcm.googleapis.com/fcm/send/e2e-${crypto.randomUUID()}`,
            key: base64url(options.applicationServerKey),
            keys: {
                p256dh: base64url(await crypto.subtle.exportKey("raw", pair.publicKey)),
                auth: base64url(crypto.getRandomValues(new Uint8Array(16))),
            },
        };
        sessionStorage.setItem(KEPT, JSON.stringify(kept));
        return from(kept);
    };
})();
"""

# Safari on an iPhone, outside the Home Screen: it has no Push API there.
IPHONE_SAFARI = """
(() => {
    Object.defineProperty(navigator, "userAgent", {
        get: () => "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1",
    });
    delete window.PushManager;
})();
"""


@pytest.fixture
def push_page(
    browser_type: BrowserType, base_url: str, viewport: str
) -> Iterator[Page]:
    """A page in a Chromium of its own that can register a service worker
    and reads the permission it is granted: the suite's headless shell says
    Notification.permission is "denied" whatever it is granted, and no
    Chromium registers a worker from a certificate it does not trust, which
    ignore_https_errors alone does not change. Full Chromium, with the
    certificate errors ignored at launch, as the suite's contexts ignore
    them."""
    browser = browser_type.launch(
        channel="chromium", args=["--ignore-certificate-errors"]
    )
    context = browser.new_context(
        base_url=base_url, ignore_https_errors=True, viewport=VIEWPORTS[viewport]
    )
    context.grant_permissions(["notifications"], origin=base_url)
    try:
        yield context.new_page()
    finally:
        context.close()
        browser.close()


def card(page: Page, title: str) -> Locator:
    return page.get_by_role("main").get_by_role("article", name=title)


def test_i_turn_on_notifications_and_send_a_test(
    push_page: Page, invite_code: str, base_url: str
):
    page = push_page
    page.add_init_script(STAND_IN_SUBSCRIBING)
    register_and_log_in(page, invite_code, base_url)

    # Settings leads there, from its card Account.
    page.goto("/settings")
    page.get_by_role("main").get_by_role("region", name="Account").get_by_role(
        "link", name=re.compile("^Notification settings")
    ).click()
    expect(page).to_have_url(f"{base_url}/notifications/settings")
    expect(
        page.get_by_role("heading", name="Notification settings", level=1)
    ).to_be_visible()
    expect(page).to_have_title("Notification settings · Platform")

    this_device = card(page, "This device")
    devices = card(page, "Your devices")
    expect(devices.get_by_text("No device receives notifications yet.")).to_be_visible()
    turn_on = this_device.get_by_role("button", name="Turn on notifications")
    expect(turn_on).to_be_visible()
    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "notifications-settings-off")

    turn_on.click()

    # The device appears in the list with its name, and is this one.
    expect(
        this_device.get_by_text("Notifications are on for this device")
    ).to_be_visible()
    rows = devices.get_by_role("listitem")
    expect(rows).to_have_count(1)
    row = rows.first
    expect(row).to_contain_text("Chrome on Linux")
    expect(row).to_contain_text("this device")
    expect(row).to_contain_text("Nothing sent yet")
    # The service worker is registered at its own scope, which the page
    # used without waiting on navigator.serviceWorker.ready.
    scope = page.evaluate(
        "navigator.serviceWorker.getRegistration('/notifications/').then(r => r && r.scope)"
    )
    assert scope == f"{base_url}/notifications/"

    # Send a test says it was sent, and when.
    row.get_by_role("button", name="Send a test to Chrome on Linux").click()
    expect(row.get_by_role("status")).to_have_text(re.compile(r"^Sent\."))
    expect(row).to_contain_text("Last sent")
    expect(page.get_by_text(re.compile("Delivered", re.IGNORECASE))).to_have_count(0)

    # Turned on again from the same browser, it stays one device.
    page.reload()
    expect(
        this_device.get_by_text("Notifications are on for this device")
    ).to_be_visible()
    expect(devices.get_by_role("listitem")).to_have_count(1)
    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    row.get_by_role("button", name="Send a test to Chrome on Linux").click()
    expect(row.get_by_role("status")).to_have_text(re.compile(r"^Sent\."))
    capture(page, "notifications-settings-on-with-a-device")

    # The list of notifications leads here from its Settings, at its top
    # right; with a device on, its empty state has no way to turn one on.
    page.goto("/notifications")
    main = page.get_by_role("main")
    expect(main.get_by_text("Nothing yet")).to_be_visible()
    page.wait_for_load_state("networkidle")
    expect(main.get_by_role("link", name="Turn on notifications")).to_have_count(0)
    main.get_by_role("link", name="Settings").click()
    expect(page).to_have_url(f"{base_url}/notifications/settings")


def test_an_iphone_is_shown_how_to_add_the_platform_to_the_home_screen(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    page.add_init_script(IPHONE_SAFARI)
    register_and_log_in(page, invite_code, base_url)

    page.goto("/notifications/settings")

    this_device = card(page, "This device")
    expect(this_device.get_by_role("listitem")).to_have_text(
        [
            "Press Share in Safari.",
            'Choose "Add to Home Screen".',
            "Open Platform from your Home Screen.",
            "Sign in again.",
            "Come back to this page through Settings.",
        ]
    )
    expect(this_device.get_by_role("button")).to_have_count(0)
    expect(
        card(page, "Your devices").get_by_text("No device receives notifications yet.")
    ).to_be_visible()
    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "notifications-add-to-home-screen")


def listed_titles(page: Page, count: int) -> list[str]:
    """The titles in the account's list once the service's loop has sent
    `count` to it, newest first, as the API answers it."""
    titles: list[str] = []
    for _ in range(60):
        answer = page.request.get("/notifications/api/notifications")
        assert answer.status == 200, answer.text()
        titles = [one["title"] for one in answer.json()["notifications"]]
        if len(titles) >= count:
            break
        page.wait_for_timeout(250)
    assert len(titles) == count, titles
    return titles


def told_about(page: Page) -> Locator:
    return card(page, "What you are told about")


def group_switch(page: Page, part: str, name: str) -> Locator:
    return (
        told_about(page)
        .get_by_role("region", name=part)
        .get_by_role("switch", name=name)
    )


def flip(switch: Locator, on: bool) -> None:
    """Presses the switch, as a person does, and waits for it to be saved: it
    is disabled while it saves, and goes back if it could not be."""
    switch.click()
    expect(switch).to_be_enabled()
    if on:
        expect(switch).to_be_checked()
    else:
        expect(switch).not_to_be_checked()


def test_i_turn_off_a_group(page: Page, invite_code: str, base_url: str):
    register_and_log_in(page, invite_code, base_url)
    say_groups(page)
    page.goto("/notifications/settings")

    # The page, top to bottom, and Dev flow's groups in its own order.
    expect(page.get_by_role("main").get_by_role("heading", level=2)).to_have_text(
        ["This device", "Your devices", "What you are told about"]
    )
    devflow = told_about(page).get_by_role("region", name="Dev flow")
    expect(devflow.get_by_role("switch")).to_have_count(5)
    expect(devflow).to_contain_text(
        "A project, a card or a setup stopped, or a project reached its daily budget."
    )
    stopped = group_switch(page, "Dev flow", "Something stopped")
    expect(stopped).to_be_checked()
    expect(group_switch(page, "Dev flow", "Decisions to look at")).not_to_be_checked()

    # Off, and it stays off on the next visit.
    flip(stopped, on=False)
    page.reload()
    expect(stopped).not_to_be_checked()

    # One sent in it does not show in the list; one sent after it in a group
    # that is on does, so the loop has judged both.
    notify(page, "e2e-off-stopped", "A card stopped while off", "/devflow", "Off.")
    notify(page, "e2e-off-ready", "A card is ready", "/devflow", "On.", group="ready")
    assert listed_titles(page, 1) == ["A card is ready"]

    # On again, the next one does.
    flip(stopped, on=True)
    notify(page, "e2e-on-stopped", "A card stopped while on", "/devflow", "On.")
    assert listed_titles(page, 2) == ["A card stopped while on", "A card is ready"]
    page.goto("/notifications")
    main = page.get_by_role("main")
    expect(
        main.get_by_role("link", name=re.compile("^A card stopped while on"))
    ).to_be_visible()
    expect(main.get_by_text("A card stopped while off")).to_have_count(0)


# An iPhone's subscription, turned on from the phone as it would be, with its
# User-Agent, which names the device. The key is a real P-256 point; nothing
# is sent, since the service fakes Web Push.
IPHONE = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1"
IPHONE_SUBSCRIPTION = {
    "endpoint": "https://web.push.apple.com/e2e-iphone",
    "keys": {
        "p256dh": "BMBeGBmfcV8ICX3GwTZy4Aq-bqerjhe6wd8_ZC7z894gmt29zc7crC8tLJU-ge1xEvcxfKc2au96ZBdcLPYgXe8",
        "auth": "BTBZMqHH6r4Tts7J_aSIgg",
    },
}


def turn_on_an_iphone(page: Page, base_url: str) -> None:
    answer = page.request.post(
        "/notifications/api/devices",
        data=IPHONE_SUBSCRIPTION,
        headers={"Origin": base_url, "User-Agent": IPHONE},
    )
    assert answer.status == 201, answer.text()
    assert answer.json()["name"] == "iPhone"


def test_i_remove_a_device(push_page: Page, invite_code: str, base_url: str):
    page = push_page
    page.add_init_script(STAND_IN_SUBSCRIBING)
    register_and_log_in(page, invite_code, base_url)
    say_groups(page)
    say_groups(page, "backup")
    page.goto("/notifications/settings")
    this_device = card(page, "This device")
    this_device.get_by_role("button", name="Turn on notifications").click()
    expect(
        this_device.get_by_text("Notifications are on for this device")
    ).to_be_visible()
    turn_on_an_iphone(page, base_url)
    page.reload()

    devices = card(page, "Your devices")
    rows = devices.get_by_role("listitem")
    expect(rows).to_have_count(2)
    expect(rows).to_contain_text(["Chrome on Linux", "iPhone"])

    # Two features' parts, in alphabetical order, one group turned off.
    expect(told_about(page).get_by_role("heading", level=3)).to_have_text(
        ["Dev flow", "Platform"]
    )
    expect(group_switch(page, "Platform", "Backups")).to_be_checked()
    flip(group_switch(page, "Dev flow", "Your step"), on=False)
    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "notifications-settings")

    # Remove asks first; Cancel leaves it.
    devices.get_by_role("button", name="Remove iPhone").click()
    dialog = page.get_by_role("dialog", name="Remove iPhone?")
    expect(dialog).to_be_visible()
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_be_hidden()
    expect(rows).to_have_count(2)

    devices.get_by_role("button", name="Remove iPhone").click()
    dialog.get_by_role("button", name="Remove").click()
    expect(dialog).to_be_hidden()
    expect(rows).to_have_count(1)
    expect(rows.first).to_contain_text("Chrome on Linux")
    # It gets nothing more: the service no longer has it.
    answer = page.request.get("/notifications/api/devices")
    assert [device["name"] for device in answer.json()] == ["Chrome on Linux"]

    # Removing the device he is on also ends the browser's own subscription.
    devices.get_by_role("button", name="Remove Chrome on Linux").click()
    dialog = page.get_by_role("dialog", name="Remove Chrome on Linux?")
    expect(dialog).to_contain_text("Notifications end on this device too")
    dialog.get_by_role("button", name="Remove").click()
    expect(devices.get_by_text("No device receives notifications yet.")).to_be_visible()
    expect(
        this_device.get_by_role("button", name="Turn on notifications")
    ).to_be_visible()
    subscribed = page.evaluate(
        "navigator.serviceWorker.getRegistration('/notifications/')"
        ".then(r => r && r.pushManager.getSubscription()).then(s => s !== null)"
    )
    assert subscribed is False
