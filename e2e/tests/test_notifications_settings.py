"""Turning on notifications on a device: the platform added to a Home Screen
by its web app manifest, and the page at /notifications/settings. See
"Devices" in notifications/README.md and "The design folder" in
infra/README.md."""

import json
import re
from collections.abc import Iterator

import pytest
from playwright.sync_api import BrowserType, Locator, Page, expect

from conftest import VIEWPORTS, capture, register_and_log_in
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
        "link", name=re.compile("^Notifications")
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
