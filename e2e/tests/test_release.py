"""Settings › Release, the core's /settings/release: what runs on the hosted
copy, what is new on main since, and how the last release went, from the
files the release program writes in the folder it shares with the core. See
"The release page" in Core/docs/core-architecture.md."""

import re
from datetime import UTC, datetime, timedelta

import pytest
from playwright.sync_api import Page, expect

from conftest import capture, register_and_log_in
from conftest import open_settings as open_from_menu
from look import assert_nothing_scrolls_sideways

RUNNING = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678"
PREVIOUS = "0f1e2d3c4b5a69788796a5b4c3d2e1f001234567"
MERGES = [
    ("c0ffee00c0ffee00c0ffee00c0ffee00c0ffee00", "Show what can be released"),
    ("beef0000beef0000beef0000beef0000beef0000", "Search the memory by topic"),
    ("dead0000dead0000dead0000dead0000dead0000", "Habits keep their streak"),
]


def utc(at: datetime) -> str:
    return at.strftime("%Y-%m-%dT%H:%M:%SZ")


def released_with_three_new() -> dict[str, str]:
    """The folder as the release program leaves it three hours after
    releasing RUNNING, with three merges on main since."""
    now = datetime.now(UTC)
    main = MERGES[0][0]
    merges = "".join(f"merge {commit} {subject}\n" for commit, subject in MERGES)
    return {
        "available": f"running {RUNNING}\nprevious {PREVIOUS}\nmain {main}\n"
        f"checked {utc(now - timedelta(minutes=1))}\n{merges}",
        "status": f"state released\ncommit {RUNNING}\nstep 9. Record\n"
        f"started {utc(now - timedelta(hours=3, minutes=8))}\n"
        f"ended {utc(now - timedelta(hours=3))}\nexit 0\n"
        f"message released {RUNNING}\n",
        "history": f"{utc(now - timedelta(days=2))} {PREVIOUS} released\n"
        f"{utc(now - timedelta(hours=3))} {RUNNING} released\n",
    }


def test_settings_leads_to_release(page: Page, invite_code: str, base_url: str):
    register_and_log_in(page, invite_code, base_url)
    open_from_menu(page, base_url)
    system = page.get_by_role("main").get_by_role("region", name="System")
    row = system.get_by_role("link", name=re.compile("^Release"))
    expect(row).to_have_text(
        re.compile(r"^Release\s*Put a new version of the platform into use$")
    )
    row.click()

    expect(page).to_have_url(f"{base_url}/settings/release")
    expect(page).to_have_title("Release · Platform")
    expect(page.get_by_role("heading", name="Release", level=1)).to_be_visible()
    path = page.get_by_role("navigation", name="Where you are")
    expect(path).to_have_text(re.compile(r"^Settings\s*/\s*Release$"))
    path.get_by_role("link", name="Settings", exact=True).click()
    expect(page).to_have_url(f"{base_url}/settings")


@pytest.mark.serial
def test_the_release_page_shows_what_is_new(
    page: Page, invite_code: str, base_url: str, viewport: str, release_files
):
    release_files(released_with_three_new())
    register_and_log_in(page, invite_code, base_url)
    page.goto("/settings/release")
    main = page.get_by_role("main")

    running = main.get_by_role("region", name="Running")
    expect(running).to_contain_text(RUNNING[:12])
    expect(running).to_contain_text(PREVIOUS[:12])
    expect(running).to_contain_text("3 hours ago")

    new = main.get_by_role("region", name="New on main")
    expect(new.get_by_text("3 merges")).to_be_visible()
    expect(new.locator(".merge .subject")).to_have_text(
        [subject for _, subject in MERGES]
    )
    expect(new.locator(".merge .commit")).to_have_text(
        [commit[:12] for commit, _ in MERGES]
    )

    last = main.get_by_role("region", name="Last release")
    expect(last.locator(".status")).to_have_text("Released")
    expect(last).to_contain_text(f"released {RUNNING}")
    expect(main.get_by_text(re.compile("^Main last checked"))).to_be_visible()

    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "release-page")
