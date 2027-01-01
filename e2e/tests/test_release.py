"""Settings › Release, the core's /settings/release: what runs on the hosted
copy, what is new on main since, and how the last release went, from the
files the release program writes in the folder it shares with the core. See
"The release page" in Core/docs/core-architecture.md. Releasing writes
`request` there, which the suite reads in its own folder, never the real one."""

import os
import re
from datetime import UTC, datetime, timedelta

import pytest
from playwright.sync_api import Browser, Page, Route, expect

from conftest import (
    VIEWPORTS,
    capture,
    log_in,
    register,
    register_and_log_in,
    release_request,
    releases_dir,
)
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
    expect(last.locator("header .status")).to_have_text("Done")
    expect(last.locator(".release-outcome")).to_have_text(f"{RUNNING[:12]} is running.")
    expect(main.get_by_text(re.compile("^Main last checked"))).to_be_visible()

    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "release-page")


@pytest.mark.serial
def test_i_release_from_the_page(
    page: Page, invite_code: str, base_url: str, viewport: str, release_files
):
    release_files(released_with_three_new())
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    page.goto("/settings/release")
    main = page.get_by_role("main")
    main_commit = MERGES[0][0]

    # Release, the page's one primary button, opens the dialog: the commit,
    # the merges it brings, the backup, the password, Cancel first.
    main.get_by_role("button", name="Release", exact=True).click()
    dialog = page.get_by_role("dialog", name=f"Release {main_commit[:12]}?")
    expect(dialog).to_be_visible()
    expect(dialog.locator(".merge .subject")).to_have_text(
        [subject for _, subject in MERGES]
    )
    expect(dialog).to_contain_text("A backup is taken before anything changes.")
    expect(dialog.get_by_role("button")).to_have_text(["Cancel", "Release"])
    field = dialog.get_by_label("Current password")
    expect(field).to_be_focused()
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "release-dialog")

    # Cancel asks for nothing.
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_be_hidden()
    assert release_request() is None

    # A wrong password comes back in the dialog, empty, and asks for nothing.
    main.get_by_role("button", name="Release", exact=True).click()
    dialog.get_by_label("Current password").fill("not-the-password")
    dialog.get_by_role("button", name="Release").click()
    expect(dialog).to_be_visible()
    expect(dialog.get_by_role("alert")).to_have_text(
        "Error: Current password is incorrect."
    )
    expect(dialog.get_by_label("Current password")).to_have_value("")
    assert release_request() is None

    # The right one asks for the release, and the page says so.
    dialog.get_by_label("Current password").fill(password)
    dialog.get_by_role("button", name="Release").click()
    expect(page).to_have_url(f"{base_url}/settings/release?asked=1")
    expect(main.get_by_role("status")).to_have_text(
        "Release asked for. It starts within a minute."
    )
    assert release_request() == f"release {main_commit}\n"
    # While it waits, nothing more is offered.
    expect(main.get_by_role("button", name=re.compile("^Release"))).to_have_count(0)
    expect(main).to_contain_text("A release is asked for or running.")


@pytest.mark.serial
def test_i_release_the_previous_one_again(
    page: Page, invite_code: str, base_url: str, release_files
):
    release_files(released_with_three_new())
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    page.goto("/settings/release")

    main = page.get_by_role("main")
    main.get_by_role("button", name=f"Release {PREVIOUS[:12]} again").click()
    dialog = page.get_by_role("dialog", name=f"Release {PREVIOUS[:12]} again?")
    expect(dialog).to_contain_text("This puts the previous version back.")
    expect(dialog.get_by_role("button")).to_have_text(["Cancel", "Release again"])
    dialog.get_by_label("Current password").fill(password)
    dialog.get_by_role("button", name="Release again").click()
    expect(page).to_have_url(f"{base_url}/settings/release?asked=1")
    assert release_request() == f"release {PREVIOUS}\n"


# Following a release while it runs, /assets/release-follow.js: it asks
# /settings/release/status every 3 seconds, which these tests move on with
# the page's clock, and the release program's files stand in for a release.

MAIN = MERGES[0][0]
STEPS = [
    "1. Preflight",
    "2. Fetch and choose",
    f"3. Build, as platform-hosted/<service>:{MAIN[:12]}",
    "4. Postgres, its databases and the backup role",
    "5. Back up",
    "6. Migrate",
    "7. Start",
    "8. Health, through the proxy, up to 180 seconds",
    "9. Record",
]
STATUS_ROUTE = "**/settings/release/status"
STARTED = datetime.now(UTC) - timedelta(minutes=4)
ROLLED_BACK = (
    f"rolled back: {RUNNING} is serving again, and {MAIN} is not recorded as released"
)
RESTORE = (
    "the backup taken before migrating is 20261231T100300Z",
    "nothing was started or stopped: the containers that were serving still are",
)


def release_log(steps: int, lines: list[str] = ()) -> str:
    """release.sh's output to its `steps`th step, some build output in it,
    then `lines`, each a `release:` line's words."""
    log = ""
    for at, step in enumerate(STEPS[:steps]):
        log += f"==> {step}\n"
        if at == 1:
            log += f"release: releasing {MAIN}, after {RUNNING}\n"
        if at == 2:
            log += "".join(f"#{n} building layer {n}\n" for n in range(1, 6))
    return log + "".join(f"release: {line}\n" for line in lines)


def releasing(steps: int) -> dict[str, str]:
    """The folder while MAIN is released, at its `steps`th step."""
    files = released_with_three_new()
    files["status"] = (
        f"state running\ncommit {MAIN}\nstep {STEPS[steps - 1]}\n"
        f"started {utc(STARTED)}\nended\nexit\n"
        f"message releasing {MAIN}, after {RUNNING}\n"
    )
    files["log"] = release_log(steps)
    return files


def ended(state: str, steps: int, lines: list[str], code: int) -> dict[str, str]:
    """The folder once the release of MAIN ended in `state`."""
    files = released_with_three_new()
    if state == "released":
        files["available"] = (
            f"running {MAIN}\nprevious {RUNNING}\nmain {MAIN}\n"
            f"checked {utc(datetime.now(UTC))}\n"
        )
    files["status"] = (
        f"state {state}\ncommit {MAIN}\nstep {STEPS[steps - 1]}\n"
        f"started {utc(STARTED)}\nended {utc(datetime.now(UTC))}\nexit {code}\n"
        f"message {lines[-1]}\n"
    )
    files["log"] = release_log(steps, lines)
    return files


def status_asks(page: Page) -> list[str]:
    """Each ask of the status route the page makes, once it has its answer
    or failed: only then does the page set the timer for the next."""
    asks: list[str] = []

    def done(request) -> None:
        if request.url.endswith("/settings/release/status"):
            asks.append(request.url)

    page.on("requestfinished", done)
    page.on("requestfailed", done)
    return asks


def until(page: Page, holds, seconds: float = 5) -> None:
    """Waits, in real time, for `holds()` to be true, while the page's own
    clock stands still, then a moment more for the page to act on the
    answer it had."""
    for _ in range(int(seconds * 20)):
        if holds():
            page.wait_for_timeout(200)
            return
        page.wait_for_timeout(50)
    assert holds(), "it never held"


def open_following(page: Page) -> None:
    """Opens the page with its clock under the test's hand, paused, so only
    the test moves its timers on."""
    now = datetime.now(UTC)
    page.clock.install(time=now)
    page.clock.pause_at(now + timedelta(seconds=1))
    page.goto("/settings/release")
    expect(page.locator("[data-follow]")).to_have_count(1)


def last_release(page: Page):
    return page.get_by_role("main").get_by_role("region", name="Last release")


@pytest.mark.serial
def test_a_release_shows_its_steps(
    page: Page, invite_code: str, base_url: str, viewport: str, release_files
):
    release_files(releasing(1))
    register_and_log_in(page, invite_code, base_url)
    open_following(page)
    page.evaluate("window.loadedOnce = true")
    last = last_release(page)
    steps = last.get_by_role("list", name="Steps").get_by_role("listitem")
    expect(last.locator("header .status")).to_have_text("Running")
    expect(steps).to_have_text([STEPS[0] + "Running"])
    # With JavaScript on, the page follows by itself: no Reload link.
    expect(last.get_by_role("link", name="Reload")).to_be_hidden()

    # Each step as it comes, the newest last and it alone marked Running.
    for at in range(2, 6):
        release_files(releasing(at))
        page.clock.run_for(3000)
        expect(steps).to_have_text([*STEPS[: at - 1], STEPS[at - 1] + "Running"])
        expect(steps.locator(".status")).to_have_count(1)
        expect(steps.last).to_have_attribute("aria-current", "step")
    assert page.evaluate("window.loadedOnce === true"), "the page was loaded again"
    expect(last).to_contain_text(f"releasing {MAIN}, after {RUNNING}")

    # The log, under Technical details.
    last.get_by_text("Technical details").click()
    expect(last.locator(".release-log pre")).to_contain_text("#5 building layer 5")
    last.get_by_text("Technical details").click()

    assert_nothing_scrolls_sideways(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "release-running")


@pytest.mark.serial
def test_the_page_waits_while_the_platform_restarts(
    page: Page, invite_code: str, base_url: str, release_files
):
    release_files(releasing(7))
    register_and_log_in(page, invite_code, base_url)
    asks = status_asks(page)
    open_following(page)
    last = last_release(page)
    restarting = last.get_by_text("The platform is restarting…")
    expect(restarting).to_be_hidden()

    # Nothing answers, then the proxy answers for the core that is not up:
    # each is the restart, never an error, and the page keeps asking.
    page.route(STATUS_ROUTE, lambda route: route.abort())
    page.clock.run_for(3000)
    expect(restarting).to_be_visible()
    page.clock.run_for(3000)
    until(page, lambda: len(asks) >= 2)
    page.unroute(STATUS_ROUTE)

    def bad_gateway(route: Route) -> None:
        route.fulfill(status=502, body="Bad Gateway")

    page.route(STATUS_ROUTE, bad_gateway)
    before = len(asks)
    page.clock.run_for(3000)
    until(page, lambda: len(asks) > before)
    expect(restarting).to_be_visible()
    expect(last).not_to_contain_text("Error")
    expect(last.locator("header .status")).to_have_text("Running")

    # It answers again, the release done: the page shows how it ended.
    release_files(ended("released", 9, [f"released {MAIN}, running:"], 0))
    page.unroute(STATUS_ROUTE)
    with page.expect_navigation():
        page.clock.run_for(3000)
    expect(last.locator("header .status")).to_have_text("Done")
    expect(last.locator(".release-outcome")).to_have_text(f"{MAIN[:12]} is running.")
    expect(page.get_by_text("The platform is restarting…")).to_have_count(0)


ENDINGS = {
    "released": (
        ended("released", 9, [f"released {MAIN}, running:"], 0),
        "Done",
        f"{MAIN[:12]} is running.",
        None,
        None,
    ),
    "rolled_back": (
        ended(
            "rolled_back",
            8,
            [
                (
                    "the release did not answer, and no migration changed since "
                    f"{RUNNING}: rolling back"
                ),
                ROLLED_BACK,
            ],
            1,
        ),
        "Needs you",
        f"The new version did not answer, so {RUNNING[:12]} is running again.",
        ROLLED_BACK,
        None,
    ),
    "failed": (
        ended("failed", 6, ["-- core-migrate", *RESTORE], 1),
        "Failed",
        None,
        RESTORE[-1],
        "Read 'Releasing' in infra/hosted/README.md before releasing again.",
    ),
}


@pytest.mark.serial
@pytest.mark.parametrize("ending", list(ENDINGS))
def test_a_release_ends_as_it_did(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    release_files,
    ending: str,
):
    files, label, outcome, message, todo = ENDINGS[ending]
    release_files(releasing(5))
    register_and_log_in(page, invite_code, base_url)
    open_following(page)
    last = last_release(page)

    release_files(files)
    with page.expect_navigation():
        page.clock.run_for(3000)
    expect(page).to_have_url(f"{base_url}/settings/release")
    expect(last.locator("header .status")).to_have_text(label)
    expect(last.get_by_role("list", name="Steps")).to_have_count(0)
    if outcome is None:
        expect(last.locator(".release-outcome")).to_have_count(0)
    else:
        expect(last.locator(".release-outcome")).to_have_text(outcome)
    if message is None:
        expect(last.locator(".release-message")).to_have_count(0)
    else:
        expect(last.locator(".release-message")).to_have_text(message)
    if todo is None:
        expect(last.locator(".release-todo")).to_have_count(0)
    else:
        expect(last.locator(".release-todo")).to_have_text(todo)

    # The log, under Technical details, closed until asked for.
    log = last.locator(".release-log pre")
    expect(log).to_be_hidden()
    last.get_by_text("Technical details").click()
    expect(log).to_contain_text(f"==> {STEPS[4]}")
    expect(log).to_contain_text(files["status"].split("message ")[1].strip())
    # Ended, it is followed no more.
    expect(page.locator("[data-follow]")).to_have_count(0)

    if ending == "rolled_back":
        assert_nothing_scrolls_sideways(page)
        page.evaluate("document.fonts.ready.then(() => null)")
        capture(page, "release-rolled-back")


@pytest.mark.serial
def test_the_follower_stops_when_the_release_ends(
    page: Page, invite_code: str, base_url: str, release_files
):
    # A request waiting is followed as a release running is.
    release_files(released_with_three_new())
    (releases_dir(os.environ) / "request").write_text(f"release {MAIN}\n")
    register_and_log_in(page, invite_code, base_url)
    asks = status_asks(page)
    open_following(page)

    # Every 3 seconds, and not before.
    page.clock.run_for(2900)
    page.wait_for_timeout(300)
    assert asks == []
    page.clock.run_for(100)
    until(page, lambda: len(asks) == 1)
    page.clock.run_for(3000)
    until(page, lambda: len(asks) == 2)

    # The program takes the request: another release, so the page loads
    # again, and follows it.
    release_files(releasing(2))
    with page.expect_navigation():
        page.clock.run_for(3000)
    expect(last_release(page).locator("header .status")).to_have_text("Running")
    asked = len(asks)
    page.clock.run_for(3000)
    until(page, lambda: len(asks) == asked + 1)

    # It ends: the page loads once more, and asks nothing after.
    release_files(ended("released", 9, [f"released {MAIN}, running:"], 0))
    with page.expect_navigation():
        page.clock.run_for(3000)
    expect(last_release(page).locator("header .status")).to_have_text("Done")
    asked = len(asks)
    page.clock.run_for(60_000)
    page.wait_for_timeout(500)
    assert len(asks) == asked


@pytest.mark.serial
def test_the_page_follows_through_the_gap(
    page: Page, invite_code: str, base_url: str, release_files
):
    # The program removes `request` when it takes it and writes `status` a
    # moment later: in between the folder says nothing waits and nothing
    # runs, and the page still follows the release it asked for.
    release_files(released_with_three_new())
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    asks = status_asks(page)
    now = datetime.now(UTC)
    page.clock.install(time=now)
    page.clock.pause_at(now + timedelta(seconds=1))
    page.goto("/settings/release")
    main = page.get_by_role("main")
    main.get_by_role("button", name="Release", exact=True).click()
    dialog = page.get_by_role("dialog", name=f"Release {MAIN[:12]}?")
    dialog.get_by_label("Current password").fill(password)
    dialog.get_by_role("button", name="Release").click()
    expect(page).to_have_url(f"{base_url}/settings/release?asked=1")
    expect(page.locator("[data-follow]")).to_have_count(1)
    page.evaluate("window.loadedOnce = true")

    # The program takes the request, and `status` stays as it was for
    # several asks: the page keeps following, offering nothing.
    assert release_request() == f"release {MAIN}\n"
    (releases_dir(os.environ) / "request").unlink()
    for asked in range(1, 5):
        page.clock.run_for(3000)
        until(page, lambda asked=asked: len(asks) == asked)
    assert page.evaluate("window.loadedOnce === true"), "the page was loaded again"
    expect(page.locator("[data-follow]")).to_have_count(1)
    expect(main.get_by_role("button", name=re.compile("^Release"))).to_have_count(0)
    expect(main).to_contain_text("A release is asked for or running.")

    # It writes `status`: the release runs, and the page follows it.
    release_files(releasing(2))
    with page.expect_navigation():
        page.clock.run_for(3000)
    last = last_release(page)
    expect(last.locator("header .status")).to_have_text("Running")
    expect(last.get_by_role("list", name="Steps").get_by_role("listitem")).to_have_text(
        [STEPS[0], STEPS[1] + "Running"]
    )

    # To its end.
    release_files(ended("released", 9, [f"released {MAIN}, running:"], 0))
    with page.expect_navigation():
        page.clock.run_for(3000)
    expect(last.locator("header .status")).to_have_text("Done")
    expect(page.locator("[data-follow]")).to_have_count(0)


@pytest.mark.serial
def test_without_javascript_the_page_offers_reload(
    browser: Browser, invite_code: str, base_url: str, release_files
):
    release_files(releasing(3))
    context = browser.new_context(
        java_script_enabled=False,
        ignore_https_errors=True,
        base_url=base_url,
        viewport=VIEWPORTS["desktop"],
    )
    try:
        page = context.new_page()
        register_and_log_in(page, invite_code, base_url)
        page.goto("/settings/release")
        last = last_release(page)
        expect(
            last.get_by_role("list", name="Steps").get_by_role("listitem")
        ).to_have_text([*STEPS[:2], STEPS[2] + "Running"])
        reload = last.get_by_role("link", name="Reload")
        expect(reload).to_be_visible()
        release_files(releasing(4))
        reload.click()
        expect(last.get_by_role("listitem").last).to_have_text(STEPS[3] + "Running")
    finally:
        context.close()
