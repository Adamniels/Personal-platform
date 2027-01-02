"""Turning on notifications on a device: the platform added to a Home Screen
by its web app manifest, and the page at /notifications/settings. See
"Devices" in notifications/README.md and "The design folder" in
infra/README.md."""

import json

from playwright.sync_api import Page, expect

from conftest import register_and_log_in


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
