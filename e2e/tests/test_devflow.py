"""Dev flow, the platform's feature for automating development on connected
repositories, reached through the proxy under /devflow and opened from the
nav bar. See devflow/README.md."""

import base64
import json
import re
import struct
import zlib
from datetime import UTC, date, datetime, timedelta
from pathlib import Path
from zoneinfo import ZoneInfo

import pytest
from playwright.sync_api import Browser, Locator, Page, Route, expect

from conftest import (
    SCREENSHOTS,
    VIEWPORTS,
    account_in_access_cookie,
    capture,
    expect_current_part,
    expect_page_count,
    fake_check,
    link_github,
    open_home,
    press_part,
    register_and_log_in,
    registered,
)
from devflow_worlds import (
    APP_LOGIN,
    CHECK,
    INSTALLATION,
    NAME,
    OWNER,
    REPOSITORY,
    add_activity,
    add_file,
    add_issue,
    add_pull_request,
    check_run,
    comment,
    edit,
    label_event,
    one_repository,
    png,
    repository,
    status,
    with_setup,
    workflow_run,
)
from look import (
    assert_active_is_inverted,
    assert_headings_are_capitals,
    assert_nothing_active_is_amber,
    assert_nothing_scrolls_sideways,
)

BANNER = "Fake GitHub. Nothing here is real."


def test_devflow_health_through_the_proxy(page: Page):
    # No login: the health endpoint is public. The body is Dev flow's, so a
    # 200 from the core's fallback route would not pass.
    health = page.request.get("/devflow/api/health")

    assert health.status == 200
    assert health.json() == {"status": "ok"}


def test_devflow_is_in_the_navigation_and_opens(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)

    press_part(page, "Dev flow", "/devflow")

    expect(page).to_have_url(f"{base_url}/devflow")
    expect_current_part(page, "Dev flow")
    # The page's own name, and no tabs: the menu is the way between its pages.
    expect(page.get_by_role("heading", level=1)).to_have_text("Needs you")
    expect(
        page.get_by_text("What your agents built, and what waits for you.")
    ).to_have_count(0)
    expect(page.get_by_role("tablist")).to_have_count(0)
    expect(page.get_by_role("main").get_by_text("Nothing needs you")).to_be_visible()

    capture(page, "devflow-shell")


def test_each_devflow_page_has_its_address(page: Page, invite_code: str, base_url: str):
    register_and_log_in(page, invite_code, base_url)

    for path, name, empty in [
        ("/devflow/projects", "Projects", "No project connected yet"),
        ("/devflow/running", "Running now", "Nothing is running"),
        ("/devflow", "Needs you", "Nothing needs you"),
        ("/devflow/usage", "Usage", None),
        ("/devflow/machines", "Machines", "No machine yet"),
    ]:
        page.goto(path)
        expect(page.get_by_role("heading", level=1)).to_have_text(name)
        expect(page.get_by_role("main", name=name)).to_be_visible()
        expect(page.get_by_role("tab")).to_have_count(0)
        # A page of the menu has no path.
        expect(_path(page)).to_have_count(0)
        if empty:
            expect(page.get_by_role("main").get_by_text(empty)).to_be_visible()


def test_devflow_knows_who_i_am(
    page: Page, browser: Browser, base_url: str, invite_code: str
):
    register_and_log_in(page, invite_code, base_url)

    whoami = page.request.get("/devflow/api/whoami")

    assert whoami.status == 200
    assert whoami.json() == {"account_id": account_in_access_cookie(page)}

    # A browser with no session: 401 with an empty body, never a redirect.
    stranger = browser.new_context(ignore_https_errors=True, base_url=base_url)
    try:
        refused = stranger.request.get("/devflow/api/whoami", max_redirects=0)
        assert refused.status == 401
        assert refused.body() == b""
    finally:
        stranger.close()


def test_devflow_says_when_github_is_faked(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    # The dev stack sets no DEVFLOW_CODE_HOST, so Dev flow fakes GitHub, and
    # every page it serves says so.
    register_and_log_in(page, invite_code, base_url)

    for path in ["/devflow/projects", "/devflow"]:
        page.goto(path)
        expect(page.get_by_role("note")).to_have_text(BANNER)

    expect(page.get_by_role("heading", level=1)).to_have_text("Needs you")
    capture(page, "devflow-fake-banner")


def test_a_test_can_stage_a_pull_request(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_pull_request(
        world,
        304,
        title="The vault",
        labels=["owner-merge"],
        body="Closes #272",
        comments=[comment(1001, "Adamniels", "Why AES-GCM?")],
        statuses=[status("review-ok", "success")],
        check_runs=[check_run("ci-ok")],
    )

    devflow_world(world)

    read = page.request.get("/devflow/api/fake/world")
    assert read.status == 200
    assert read.json() == world


NOT_LINKED = "Not linked"


def test_i_link_my_github_account(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    card = page.get_by_role("article", name="GitHub")
    expect(card.get_by_text(NOT_LINKED, exact=True)).to_be_visible()
    capture(page, "devflow-projects-unlinked")

    link_github(page, base_url)

    expect(
        page.get_by_role("article", name="GitHub").get_by_text("linked as @octo-owner")
    ).to_be_visible()
    expect(page.get_by_text(NOT_LINKED, exact=True)).to_have_count(0)
    capture(page, "devflow-projects-linked")
    status = page.request.get("/devflow/api/status")
    assert status.json()["github"] == {"state": "linked", "login": "octo-owner"}


def test_denying_the_link_says_so(page: Page, invite_code: str, base_url: str):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    page.get_by_role("button", name="Link GitHub").click()

    page.get_by_role("button", name="Deny").click()

    expect(page).to_have_url(f"{base_url}/devflow/projects?link=failed")
    expect(page.get_by_role("alert")).to_have_text("GitHub was not linked. Try again.")
    expect(page.get_by_role("button", name="Link GitHub")).to_be_visible()
    assert page.request.get("/devflow/api/status").json()["github"]["state"] == "none"


def test_i_unlink_my_github_account(page: Page, invite_code: str, base_url: str):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    link_github(page, base_url)
    card = page.get_by_role("article", name="GitHub")

    card.get_by_role("button", name="Unlink").click()
    dialog = page.get_by_role("dialog", name="Unlink GitHub?")
    expect(dialog).to_be_visible()
    dialog.get_by_role("button", name="Unlink GitHub").click()

    expect(dialog).to_be_hidden()
    expect(card.get_by_text(NOT_LINKED, exact=True)).to_be_visible()
    expect(page.get_by_text("linked as @octo-owner")).to_have_count(0)
    assert page.request.get("/devflow/api/status").json()["github"] == {
        "state": "none",
        "login": None,
    }
    # And it stays so on a fresh load.
    page.reload()
    expect(page.get_by_role("button", name="Link GitHub")).to_be_visible()


NOT_INSTALLED = "The GitHub App is not installed on any repository you can reach."


def _choose(page: Page) -> None:
    """Opens the list of repositories to connect, under the GitHub link."""
    page.get_by_role("button", name="Connect a repository").click()


def test_i_connect_a_repository(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    page.goto("/devflow/projects")
    expect(page.get_by_text("No project connected yet")).to_be_visible()
    # Connecting is offered only once GitHub is linked.
    expect(page.get_by_role("button", name="Connect a repository")).to_be_disabled()
    link_github(page, base_url)

    _choose(page)

    account = page.get_by_role("region", name="Adamniels")
    expect(account.get_by_text("Adamniels/Personal-platform")).to_be_visible()
    capture(page, "devflow-projects-choose")
    account.get_by_role("button", name="Connect Adamniels/Personal-platform").click()

    projects = page.get_by_role("region", name="Projects")
    card = projects.get_by_role("article", name="Adamniels/Personal-platform")
    expect(card).to_be_visible()
    # Connected but not set up: no worker has said hello, so no card can run.
    expect(card.get_by_text("No worker yet, so no card can run.")).to_be_visible()
    expect(page.get_by_role("region", name="Adamniels")).to_have_count(0)
    expect(page.get_by_text("No project connected yet")).to_have_count(0)
    capture(page, "devflow-projects-connected")
    # It is a project, and stays one on a fresh load.
    listed = page.request.get("/devflow/api/projects").json()["projects"]
    assert [(p["owner"], p["name"]) for p in listed] == [
        ("Adamniels", "Personal-platform")
    ]
    page.reload()
    expect(
        page.get_by_role("region", name="Projects").get_by_text(
            "Adamniels/Personal-platform"
        )
    ).to_be_visible()
    # And it is marked as connected when choosing again.
    _choose(page)
    account = page.get_by_role("region", name="Adamniels")
    expect(account.get_by_text("Connected", exact=True)).to_be_visible()
    expect(
        account.get_by_role("button", name="Connect Adamniels/Personal-platform")
    ).to_have_count(0)


def test_without_an_installation_i_am_told_to_install_the_app(
    page: Page, invite_code: str, base_url: str
):
    # Nothing staged: the app is installed nowhere this account can reach.
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    link_github(page, base_url)

    _choose(page)

    expect(page.get_by_text(NOT_INSTALLED)).to_be_visible()
    install = page.get_by_role("link", name="Install it on GitHub")
    expect(install).to_have_attribute("href", f"{base_url}/devflow/fake-github/install")
    # The fake's address is a harmless page of its own.
    install.click()
    expect(page.get_by_role("heading", name="Fake GitHub", level=1)).to_be_visible()


def test_the_runners_pull_requests_are_not_read(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    """Dev flow no longer reads the retired runner: a pull request it left for
    the owner, approved for its head with both checks green, is nothing that
    waits. See "What waits" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    _runners(world)
    devflow_world(world)
    project = _connect_and_read(page, base_url)

    waiting = page.request.get("/devflow/api/waiting")
    assert waiting.status == 200
    listed = waiting.json()
    assert "items" not in listed
    assert listed["count"] == 0
    assert listed["needs_relink"] is False
    (state,) = listed["projects"]
    assert (state["id"], state["stale"], state["failing"]) == (project, False, False)

    # Nor are the routes that acted on its items there.
    for action, data in (
        ("merge", {"head_commit": "4" * 40}),
        ("send-back", {"comment": "Rename it."}),
    ):
        answer = page.request.post(
            f"/devflow/api/waiting/{'0' * 8}-0000-7000-8000-{'0' * 12}/{action}",
            data=data,
            headers={"Origin": base_url},
        )
        assert answer.status == 404, answer.text()


AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
OWNER_LOGIN = "octo-owner"
SLICE = 272
LATER = "2026-11-15T10:00:00+00:00"


def _connect_and_read(page: Page, base_url: str) -> str:
    """Links GitHub, connects the staged repository and reads it now, as the
    loop would within a minute. Answers the project's id."""
    page.goto("/devflow/projects")
    link_github(page, base_url)
    connected = page.request.post(
        "/devflow/api/projects",
        data={"installation_id": INSTALLATION, "repository_id": REPOSITORY},
        headers={"Origin": base_url},
    )
    assert connected.status == 201, connected.text()
    project = connected.json()["id"]
    _read(page, base_url, project)
    return project


def _read(page: Page, base_url: str, project: str) -> None:
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()


def _runners(world: dict) -> None:
    """Pull requests the retired runner left: one approved for its head with
    both checks green and handed to the owner, closing a slice, and one it
    stopped on. Dev flow reads neither as anything of its own."""
    head = "4" * 40
    add_pull_request(
        world,
        304,
        title="The vault",
        labels=["owner-merge"],
        head_commit=head,
        body=f"## Summary\n\nAdds the vault.\n\nCloses #{SLICE}\n",
        comments=[comment(9001, "mac-mini-agent", "Approved.")],
        statuses=[status("review-ok", "success")],
        check_runs=[check_run("ci-ok")],
    )
    add_pull_request(world, 306, title="Import a photo", labels=["owner-blocked"])


def _stopped_project(page: Page, base_url: str, devflow_world, project: str) -> None:
    """Something the app pushed lands on main, so the project stops and waits
    for the owner, as "Watching branches" in devflow/README.md has it."""
    staged = page.request.get("/devflow/api/fake/world").json()
    add_activity(staged, 1, after=LANDED, at=LATER)
    devflow_world(staged)
    _read(page, base_url, project)


STOPPED = "Something landed on main that Dev flow did not put there"


def _axe_violations(page: Page) -> list[dict]:
    if not page.evaluate("typeof axe !== 'undefined'"):
        page.add_script_tag(path=str(AXE))
    return page.evaluate(
        """() => axe.run().then(result => result.violations.map(v => ({
            id: v.id,
            targets: v.nodes.map(node => node.target.join(" ")),
        })))"""
    )


LANDED = "ab12cd34" + "0" * 32


def test_something_landed_on_main_and_i_resume(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """A push the app made that Dev flow did not: the project stops and waits
    for the owner, who looks and resumes it. See "Watching branches" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    devflow_world(world)
    # The first read only records where main stands.
    project = _connect_and_read(page, base_url)

    staged = page.request.get("/devflow/api/fake/world").json()
    add_activity(staged, 1, after=LANDED, at=LATER)
    devflow_world(staged)
    _read(page, base_url, project)

    page.goto("/devflow")
    expect_page_count(page, "/devflow", "Needs you", 1)
    stopped = _item(page, "Something landed on main that Dev flow did not put there")
    expect(stopped.get_by_text("Stopped", exact=True)).to_be_visible()
    expect(stopped.get_by_text(f"{OWNER}/{NAME}")).to_be_visible()
    expect(stopped.locator("code")).to_have_text(LANDED[:7])
    expect(stopped.get_by_text(APP_LOGIN)).to_be_visible()
    commit = stopped.get_by_role("link", name="Open the commit on GitHub")
    expect(commit).to_have_attribute(
        "href", f"https://github.com/{OWNER}/{NAME}/commit/{LANDED}"
    )
    capture(page, "devflow-main-watch")

    stopped.get_by_role("button", name="I have looked, resume").click()
    dialog = page.get_by_role("dialog", name=f"Resume {OWNER}/{NAME}?")
    expect(dialog).to_be_visible()
    expect(dialog.get_by_text("Resuming accepts what landed on main")).to_be_visible()
    expect(dialog.locator("code")).to_have_text(LANDED[:7])
    capture(page, "devflow-main-watch-resume")

    # Cancelling changes nothing.
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_have_count(0)
    expect(stopped).to_be_visible()

    stopped.get_by_role("button", name="I have looked, resume").click()
    page.get_by_role("dialog", name=f"Resume {OWNER}/{NAME}?").get_by_role(
        "button", name="Resume"
    ).click()

    expect(page.get_by_text(f"Resumed {OWNER}/{NAME}")).to_be_visible()
    expect(stopped).to_have_count(0)
    expect_page_count(page, "/devflow", "Needs you", 0)


FEATURE_BRANCH = "feature-60-the-feature-s-branch"
ON_THE_FEATURE = "fe12cd34" + "0" * 32


def test_a_change_on_a_features_branch_stops_the_project(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """Another login pushes to a feature's branch: the project stops and waits
    for the owner, as for the default branch, and resuming starts it again.
    See "Watching branches" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(
        world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61, 62]
    )
    add_issue(world, 61, "Make the feature's branch")
    add_issue(world, 62, "Watch it")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    _fake_read(page, base_url, project, [_ready(61), _ready(62)])

    # The feature's first card is handed out, so the app makes its branch,
    # and the next read begins the branch's watch at its creation.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    _read(page, base_url, project)

    staged = page.request.get("/devflow/api/fake/world").json()
    changes = repository(staged).get("activity", [])
    assert [each["kind"] for each in changes if each["branch"] == FEATURE_BRANCH] == [
        "branch_creation"
    ]
    add_activity(
        staged,
        max(each["id"] for each in changes) + 1,
        after=ON_THE_FEATURE,
        actor="octo-stranger",
        branch=FEATURE_BRANCH,
        at=LATER,
    )
    devflow_world(staged)
    _read(page, base_url, project)

    page.goto("/devflow")
    expect_page_count(page, "/devflow", "Needs you", 1)
    stopped = _item(
        page,
        f"Something landed on {FEATURE_BRANCH} that Dev flow did not put there",
    )
    expect(stopped.get_by_text("Stopped", exact=True)).to_be_visible()
    expect(stopped.get_by_text(f"{OWNER}/{NAME}")).to_be_visible()
    expect(stopped.locator("code")).to_have_text(ON_THE_FEATURE[:7])
    expect(stopped.get_by_text("octo-stranger")).to_be_visible()
    expect(
        stopped.get_by_role("link", name="Open the commit on GitHub")
    ).to_have_attribute(
        "href", f"https://github.com/{OWNER}/{NAME}/commit/{ON_THE_FEATURE}"
    )
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-feature-branch-stopped")

    stopped.get_by_role("button", name="I have looked, resume").click()
    dialog = page.get_by_role("dialog", name=f"Resume {OWNER}/{NAME}?")
    expect(
        dialog.get_by_text(f"Resuming accepts what landed on {FEATURE_BRANCH}")
    ).to_be_visible()
    expect(dialog.locator("code")).to_have_text(ON_THE_FEATURE[:7])
    dialog.get_by_role("button", name="Resume").click()

    expect(page.get_by_text(f"Resumed {OWNER}/{NAME}")).to_be_visible()
    expect(stopped).to_have_count(0)
    expect_page_count(page, "/devflow", "Needs you", 0)

    # The project hands out work again: what was accepted is not judged again,
    # and its page holds nothing back.
    _read(page, base_url, project)
    page.goto(f"/devflow/projects/{project}")
    expect(page.get_by_text("No work is handed out")).to_have_count(0)


def test_the_waiting_list_passes_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    project, _ = _built_card(page, base_url, devflow_world)
    # The runner's pull requests beside the card, which are not listed.
    world = page.request.get("/devflow/api/fake/world").json()
    _runners(world)
    devflow_world(world)
    _stopped_project(page, base_url, devflow_world, project)

    page.goto("/devflow")

    expect(_queue(page).get_by_role("link")).to_have_count(2)
    expect(_row(page, CARD_TITLE)).to_be_visible()
    expect(_row(page, STOPPED)).to_be_visible()
    expect(page.get_by_text("The vault")).to_have_count(0)
    expect(page.get_by_text("Import a photo")).to_have_count(0)
    expect(page.get_by_text("In the runner's words")).to_have_count(0)
    expect(page.get_by_text("Updated less than a minute ago")).to_be_visible()
    expect_page_count(page, "/devflow", "Needs you", 2)
    assert _axe_violations(page) == []
    capture(page, "devflow-waiting")


def _queue(page: Page):
    """The inbox's queue, every waiting item a row in it."""
    return page.get_by_role("navigation", name="The queue")


def _row(page: Page, title: str):
    """The queue's row of the item titled `title`."""
    return _queue(page).get_by_role("link", name=re.compile(re.escape(title)))


def _item(page: Page, title: str):
    """The item titled `title` on its own page, as the owner opens it: from the
    list by its row, the one whose name starts with the title, or, on another
    item's page, back to the list by the path first. Answers the item's card
    under the page's header."""
    article = page.get_by_role("article", name=title)
    queue = _queue(page)
    back = page.get_by_role("navigation", name="Where you are").get_by_role(
        "link", name="Needs you", exact=True
    )
    expect(article.or_(queue).or_(back).first).to_be_visible()
    if article.is_visible():
        return article
    if not queue.is_visible():
        back.click()
    # Escaped for the selector too, which a slash in a title ends otherwise.
    name = re.escape(title).replace("/", "\\/")
    row = queue.get_by_role("link", name=re.compile(f"^{name} "))
    row.click()
    return article


def _capture_whole(page: Page, name: str, viewport: str) -> None:
    """The picture `capture` takes, with the window as tall as the page, so the
    phone's fixed tab bar and an item's bar of actions are at its foot rather
    than over what is under them."""
    size = page.viewport_size
    tall = page.evaluate("() => document.documentElement.scrollHeight")
    page.set_viewport_size(
        {"width": size["width"], "height": max(size["height"], tall)}
    )
    SCREENSHOTS.mkdir(exist_ok=True)
    page.screenshot(path=str(SCREENSHOTS / f"{name}-{viewport}.png"))
    page.set_viewport_size(size)


def _item_path(page: Page):
    """An item's path, "Needs you / <kind>", as its steps' words."""
    return page.get_by_role("navigation", name="Where you are").get_by_role("listitem")


def test_an_item_is_alone_on_its_page(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """The list is the page; an item opens on a page of its own at every width,
    at its address, with the path back to the list, and Back and Forward
    follow."""
    register_and_log_in(page, invite_code, base_url)
    project, _ = _built_card(page, base_url, devflow_world)

    # The card to merge on its page, Merge offered, before anything else
    # waits.
    page.goto(f"/devflow?item=card/{project}/{CARD}")
    card = page.get_by_role("article", name=CARD_TITLE)
    expect(card.get_by_role("button", name="Merge")).to_be_enabled()
    expect(_item_path(page)).to_have_text(["Needs you", "/Card"])
    _looks_right(page)
    _capture_whole(page, "needs-you-merge", viewport)

    # The project stopped beside the card, after it in the list.
    _stopped_project(page, base_url, devflow_world, project)

    # The list alone.
    page.goto("/devflow")
    expect(_queue(page).get_by_role("link")).to_have_count(2)
    expect(page.get_by_role("article")).to_have_count(0)

    # Choosing an item shows it alone, at its address, titled by its own
    # title under "Needs you / Card".
    _row(page, CARD_TITLE).click()
    expect(page).to_have_url(f"{base_url}/devflow?item=card/{project}/{CARD}")
    card = page.get_by_role("article", name=CARD_TITLE)
    expect(card).to_be_visible()
    expect(_queue(page)).to_have_count(0)
    expect(
        page.get_by_role("heading", name=CARD_TITLE, exact=True, level=1)
    ).to_be_visible()
    expect(_item_path(page)).to_have_text(["Needs you", "/Card"])
    expect(card.get_by_role("button", name="Merge")).to_be_visible()
    assert_nothing_scrolls_sideways(page)

    # Back shows the list, and Forward the item again.
    page.go_back()
    expect(page).to_have_url(f"{base_url}/devflow")
    expect(_queue(page)).to_be_visible()
    expect(page.get_by_role("article")).to_have_count(0)
    page.go_forward()
    expect(page.get_by_role("article", name=CARD_TITLE)).to_be_visible()

    # So does the path, from another item.
    _item(page, STOPPED)
    expect(_item_path(page)).to_have_text(["Needs you", "/Project stopped"])
    _item_path(page).get_by_role("link", name="Needs you", exact=True).click()
    expect(page).to_have_url(f"{base_url}/devflow")
    expect(_queue(page)).to_be_visible()


def test_an_old_link_to_an_item_still_opens_it(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    """An address of an item, /devflow?item=<key>, as links already out there
    hold it, opens its page; a feature's decision also by the key the list
    gave it before, decide/<project>/<run>/<position>."""
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)
    project = _landed_feature(page, base_url, devflow_world, next_running=False)
    run = _decision_run(page, project, 61)

    page.goto(f"/devflow?item=decision/{project}/61/{run}/1")
    expect(page.get_by_role("heading", name=ASKED, level=1)).to_be_visible()
    expect(_item_path(page)).to_have_text(["Needs you", "/Decision"])

    page.goto(f"/devflow?item=decide/{project}/{run}/1")
    expect(page.get_by_role("heading", name=ASKED, level=1)).to_be_visible()
    expect(page.get_by_role("button", name="Keep the agent's choice")).to_be_visible()

    # One that names nothing shows the list.
    page.goto(f"/devflow?item=card/{project}/999")
    expect(_queue(page)).to_be_visible()
    expect(page.get_by_role("article")).to_have_count(0)


def test_the_waiting_list_when_nothing_waits(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    _connect_and_read(page, base_url)

    page.goto("/devflow")

    panel = page.get_by_role("main")
    expect(panel.get_by_text("Nothing needs you")).to_be_visible()
    expect(
        panel.get_by_text("Your agents have nothing for you to decide.")
    ).to_be_visible()
    expect(panel.get_by_role("button", name="Refresh")).to_be_visible()
    capture(page, "needs-you-empty")


def test_the_waiting_list_says_when_github_could_not_be_read(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    page.goto("/devflow/projects")
    link_github(page, base_url)
    connected = page.request.post(
        "/devflow/api/projects",
        data={"installation_id": INSTALLATION, "repository_id": REPOSITORY},
        headers={"Origin": base_url},
    )
    assert connected.status == 201, connected.text()
    # GitHub stops showing the repository before the project is ever read.
    devflow_world({"installations": []})
    _read(page, base_url, connected.json()["id"])

    page.goto("/devflow")

    expect(
        page.get_by_text(
            "Adamniels/Personal-platform: GitHub could not be read, "
            "showing what was last seen"
        )
    ).to_be_visible()
    capture(page, "devflow-waiting-stale")


def _writes(page: Page) -> list[dict]:
    """The merges and comments the fake took for this account, with whose
    token made each."""
    answer = page.request.get("/devflow/api/fake/writes")
    assert answer.status == 200, answer.text()
    return answer.json()


def _staged_pull(page: Page, number: int) -> dict:
    """The pull request as the fake's world holds it now."""
    world = page.request.get("/devflow/api/fake/world").json()
    return next(
        pull for pull in repository(world)["pull_requests"] if pull["number"] == number
    )


def _devflow_link(page: Page):
    """Dev flow's row in the menu on desktop, its tab on phone, whether or
    not it has the dot or a number, by its name."""
    return page.locator(
        "platform-nav .parts:visible > li > .row, platform-nav .links:visible > li > a"
    ).filter(has=page.locator(".label", has_text=re.compile("^Dev flow(,|$)")))


def _path(page: Page) -> Locator:
    """The page's path, "Where you are", above its title on a page deeper than
    the menu: a project, its settings, a feature and a card."""
    return page.get_by_role("navigation", name="Where you are")


def _forget_attention(page: Page) -> None:
    """The pages before the read asked the nav's attention address while
    nothing had been read, and the nav remembers that answer for a minute in
    the tab's sessionStorage. A person sees the dot at most a minute late; a
    test forgets it instead of waiting."""
    page.evaluate("sessionStorage.clear()")


def test_the_nav_shows_the_number_when_something_waits(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    project = _connect_and_read(page, base_url)
    _stopped_project(page, base_url, devflow_world, project)
    _forget_attention(page)

    open_home(page)

    # The stopped project waits for you, so its number rather than the dot.
    link = _devflow_link(page)
    expect(link.locator(".count")).to_have_text("1")
    expect(link.locator(".dot")).to_have_count(0)
    expect(link).to_have_accessible_name("Dev flow, 1 needs you")
    # Home says it too, under Needs you; the shot shows both.
    expect(page.get_by_role("heading", name="Needs you", level=2)).to_be_visible()
    expect(page.locator("main > p.lede")).to_have_text("1 thing needs you.")
    capture(page, "nav-attention-dot")

    # Every page of the platform has the same bar, a feature's included.
    page.goto("/review")
    expect(_devflow_link(page).locator(".count")).to_have_text("1")
    expect(_devflow_link(page)).to_have_accessible_name("Dev flow, 1 needs you")


def test_the_nav_shows_no_dot_when_nothing_waits(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    # The retired runner's pull requests are nothing of Dev flow's own.
    _runners(world)
    devflow_world(world)
    _connect_and_read(page, base_url)
    # Dev flow's page asks the nav again once it has its counts, so it is left
    # first, and what that answer left remembered forgotten before the front
    # page's nav runs, so the answer caught is the front page's own.
    page.goto("about:blank")
    page.add_init_script("try { sessionStorage.clear() } catch {}")

    with page.expect_response(
        lambda r: r.url.endswith("/devflow/api/attention")
    ) as response:
        page.goto("/")

    assert response.value.status == 200
    assert response.value.json() == {"attention": False}
    expect(_devflow_link(page)).to_have_accessible_name("Dev flow")
    expect(page.locator("platform-nav .dot")).to_have_count(0)


def test_the_number_goes_when_i_resume(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    devflow_world(one_repository())
    project = _connect_and_read(page, base_url)
    _stopped_project(page, base_url, devflow_world, project)
    _forget_attention(page)
    page.goto("/devflow")
    expect(_devflow_link(page).locator(".count")).to_have_text("1")
    navs: list = []
    page.on("request", lambda r: navs.append(r) if r.url.endswith("/api/nav") else None)

    _item(page, STOPPED).get_by_role("button", name="I have looked, resume").click()
    page.get_by_role("dialog", name=f"Resume {OWNER}/{NAME}?").get_by_role(
        "button", name="Resume"
    ).click()

    expect(page.get_by_text(f"Resumed {OWNER}/{NAME}")).to_be_visible()
    expect(_devflow_link(page).locator(".dot")).to_have_count(0)
    expect(_devflow_link(page).locator(".count")).to_have_count(0)
    expect(_devflow_link(page)).to_have_accessible_name("Dev flow")
    # The bar asked Dev flow again, and not the core for its links.
    assert navs == []


KEY = re.compile(r"^dfw_[A-Za-z0-9_-]{43}$")


def _open_project(
    page: Page, base_url: str, devflow_world, world: dict | None = None
) -> None:
    """Connects the staged repository, the empty Personal-platform unless a
    world is given, and opens its page from its row on the Projects tab."""
    world = world or one_repository()
    devflow_world(world)
    full_name = f"{repository(world)['owner']}/{repository(world)['name']}"
    page.goto("/devflow/projects")
    link_github(page, base_url)
    _choose(page)
    page.get_by_role("button", name=f"Connect {full_name}").click()
    page.get_by_role("region", name="Projects").get_by_role(
        "link", name=f"Open {full_name}"
    ).click()
    expect(page).to_have_url(
        re.compile(rf"{re.escape(base_url)}/devflow/projects/[0-9a-f-]{{36}}$")
    )
    expect(
        page.get_by_role("heading", name=repository(world)["name"], exact=True)
    ).to_be_visible()


def _board_card(page: Page, number: int) -> Locator:
    """A card on the project page's board, by its number, in whichever lane
    and column it is. On phone a card outside the chosen column is in the
    page but not shown, so it is found all the same; a test that clicks it or
    checks it is visible chooses its column first, with `_board_column`."""
    return (
        page.get_by_role("region", name="Board", exact=True)
        .get_by_role("listitem", include_hidden=True)
        .filter(
            has=page.get_by_role(
                "link", name=f"#{number}", exact=True, include_hidden=True
            )
        )
    )


def _board_cell(page: Page, lane: str, column: str) -> Locator:
    """The cell of one column in one lane of the board, the lane by its name,
    "Feature #60" or "On their own". Found on phone too when its column is not
    the one chosen, as `_board_card` is; its cards are
    `.get_by_role("listitem", include_hidden=True)`."""
    return (
        page.get_by_role("region", name="Board", exact=True)
        .get_by_role("region", name=lane, exact=True)
        .get_by_role("group", name=column, exact=True, include_hidden=True)
    )


def _board_column(page: Page, column: str) -> None:
    """On phone, where the board shows one column at a time, chooses the
    column's tab, by its name; at desktop, where every column shows, does
    nothing."""
    if page.viewport_size["width"] >= 640:
        return
    tab = (
        page.get_by_role("region", name="Board", exact=True)
        .get_by_role("tablist", name="Columns")
        .get_by_role("tab", name=re.compile(rf"^{re.escape(column)} \d+$"))
    )
    tab.click()
    expect(tab).to_have_attribute("aria-selected", "true")


def _project_tab(page: Page, name: str) -> Locator:
    """Opens a tab of the project's page, Board, Workers or Settings, unless
    it is open already, and answers its panel."""
    tab = page.get_by_role("tablist", name="Project").get_by_role(
        "tab", name=name, exact=True
    )
    if tab.get_attribute("aria-selected") != "true":
        tab.click()
    expect(tab).to_have_attribute("aria-selected", "true")
    return page.get_by_role("tabpanel", name=name, exact=True)


def _workers(page: Page) -> Locator:
    """Opens the project's Workers tab and answers its Workers card."""
    _project_tab(page, "Workers")
    workers = page.get_by_role("article", name="Workers", exact=True)
    expect(workers).to_be_visible()
    return workers


def _edit_settings(page: Page) -> Locator:
    """Opens the project's Settings tab, unless it is open already, and
    answers the page's content once its form is drawn."""
    if not re.search(r"/settings/?$", page.url):
        _project_tab(page, "Settings")
    expect(page).to_have_url(re.compile(r"/devflow/projects/[0-9a-f-]{36}/settings$"))
    content = page.get_by_role("main")
    expect(content.get_by_role("button", name="Save", exact=True)).to_be_visible()
    return content


def _back_to_project(page: Page) -> None:
    """Goes from a project's settings back to its board, by its Board tab."""
    _project_tab(page, "Board")
    expect(page).to_have_url(re.compile(r"/devflow/projects/[0-9a-f-]{36}$"))


def _as_machine(playwright, base_url: str, key: str, project: str | None = None):
    """The machine program's two calls as it starts a worker, with the
    machine's key: sync, reporting no container yet, and a fresh key for the
    first wanted slot, of the project when one is named. Answers sync's answer
    and that key."""
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        synced = machine.post(
            "/devflow/api/machine/sync",
            data={"listed": True, "containers": []},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert synced.status == 200, synced.text()
        answer = synced.json()
        slot = next(
            each
            for each in answer["slots"]
            if each["wanted"] and project in (None, each["project_id"])
        )
        made = machine.post(
            f"/devflow/api/machine/slots/{slot['id']}/key",
            data={},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert made.status == 200, made.text()
        worker_key = made.json()["key"]
        assert KEY.fullmatch(worker_key)
        return answer, worker_key
    finally:
        machine.dispose()


def _slot_key(page: Page, playwright, base_url: str, project: str | None = None):
    """A key for a worker of the project the page shows, as the machine
    program gets one: a machine enrolled with a new code, the project placed on
    it with one worker, and a key made for the slot that follows, which the
    machine's sync names. The page stays where it is. Answers the key and the
    base image released. The project is the one named, or the page's."""
    project = project or re.search(
        r"/devflow/projects/([0-9a-f-]{36})", page.url
    ).group(1)
    code = page.request.post(
        "/devflow/api/machines/enrollment", headers={"Origin": base_url}
    )
    assert code.status == 200, code.text()
    machine, machine_key = _enrolled(
        playwright, base_url, code.json()["code"], "mac-mini", "macos", "arm64"
    )
    placed = page.request.put(
        f"/devflow/api/projects/{project}/placements",
        data=[{"machine_id": machine, "workers": 1}],
        headers={"Origin": base_url},
    )
    assert placed.status == 200, placed.text()
    answer, key = _as_machine(playwright, base_url, machine_key, project)
    return key, answer["base_image"]


def test_a_worker_that_said_hello_is_listed(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    key, _ = _slot_key(page, playwright, base_url)

    # The worker, as it calls Dev flow: its key in the header, no cookie, no
    # Origin, from outside the browser.
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        response = worker.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": "0190a8f0-0000-7000-8000-0000000000f1",
                "name": "fodr-worker-1",
                "recipe_version": "3",
                "base_image": "platform-hosted/devflow-worker:2026.11.17",
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert response.status == 204, response.text()
    finally:
        worker.dispose()

    page.reload()
    workers = _workers(page)
    listed = workers.get_by_role("list", name="Workers", exact=True)
    expect(
        listed.get_by_text(re.compile(r"^On .+, (worker \d+|the setup worker)$"))
    ).to_be_visible()
    expect(listed.get_by_text(re.compile(r"^Last seen "))).to_be_visible()
    expect(page.get_by_text("No worker has said hello yet.")).to_have_count(0)
    capture(page, "devflow-project-workers")
    # Its name and base image are folded under "Technical details".
    expect(listed.get_by_text("fodr-worker-1")).to_have_count(0)
    workers.get_by_text("Technical details", exact=True).click()
    details = workers.get_by_role("list", name="Each worker's details")
    expect(details.get_by_text("fodr-worker-1")).to_be_visible()
    expect(
        details.get_by_text("platform-hosted/devflow-worker:2026.11.17")
    ).to_be_visible()


def test_projects_page_shows_a_quiet_worker_as_a_problem(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    full_name = f"{repository(world)['owner']}/{repository(world)['name']}"

    # The fake's worker says hello and is then last heard from past the two
    # minutes after which Dev flow's one rule of each worker's state calls it
    # a problem.
    quiet = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "quiet": True},
        headers={"Origin": base_url},
    )
    assert quiet.status == 204, quiet.text()

    # The Projects page says Problem, never Running, as Home and the tab do.
    page.goto("/devflow/projects")
    card = page.get_by_role("article", name=full_name, exact=True)
    row = card.get_by_role("listitem").filter(has_text=re.compile(r"^Worker"))
    expect(row).to_contain_text("0 workers online")
    expect(row).to_contain_text("1 with a problem")
    expect(row.get_by_text("Problem", exact=True)).to_be_visible()
    expect(row.get_by_text("Running", exact=True)).to_have_count(0)
    expect(row.get_by_text("Working", exact=True)).to_have_count(0)
    capture(page, "projects-workers-problem")

    # The project's Workers tab says the same of its worker.
    card.get_by_role("link", name=f"Open {full_name}").click()
    workers = _workers(page)
    listed = workers.get_by_role("list", name="Workers", exact=True)
    expect(listed.get_by_text("Problem", exact=True)).to_be_visible()
    expect(workers.get_by_text("workers online", exact=True)).to_be_visible()


def test_i_set_a_projects_settings(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    settings = _edit_settings(page)

    # A new project has the defaults.
    expect(settings.get_by_label("Pick-up label")).to_have_value("devflow")
    expect(settings.get_by_label("Hold label")).to_have_value("devflow-hold")
    expect(settings.get_by_label("Attention label")).to_have_value("devflow-attention")
    expect(settings.get_by_label("Pull requests wait for you")).to_have_value("always")

    # The same name twice is refused under the field, and nothing is saved.
    settings.get_by_label("Hold label").fill("DevFlow")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_label("Hold label")).to_have_attribute(
        "aria-invalid", "true"
    )
    expect(
        settings.get_by_text("must be a different label from the other four")
    ).to_be_visible()

    settings.get_by_label("Pick-up label").fill("agent: go")
    settings.get_by_label("Hold label").fill("agent: wait")
    settings.get_by_label("Pull requests wait for you").select_option("never")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    expect(settings.get_by_label("Hold label")).not_to_have_attribute(
        "aria-invalid", "true"
    )
    capture(page, "devflow-project-settings")

    # Kept: a fresh load reads them back.
    page.reload()
    settings = _edit_settings(page)
    expect(settings.get_by_label("Pick-up label")).to_have_value("agent: go")
    expect(settings.get_by_label("Hold label")).to_have_value("agent: wait")
    expect(settings.get_by_label("Attention label")).to_have_value("devflow-attention")
    expect(settings.get_by_label("Pull requests wait for you")).to_have_value("never")


def test_settings_page_has_the_owner_step_label(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    settings = _edit_settings(page)

    # The fifth label, beside the other four, with a new project's default.
    steps = settings.get_by_label("Your steps label")
    expect(steps).to_have_value("owner-task")
    capture(page, "devflow-settings-owner-step")

    # Another label's name, whatever its case, is refused under the field.
    steps.fill("Devflow-Hold")
    settings.get_by_role("button", name="Save").click()
    expect(steps).to_have_attribute("aria-invalid", "true")
    expect(
        settings.get_by_text("must be a different label from the other four")
    ).to_be_visible()

    # A new name is saved, and kept: a fresh load reads it back.
    steps.fill("mine: by hand")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    page.reload()
    settings = _edit_settings(page)
    expect(settings.get_by_label("Your steps label")).to_have_value("mine: by hand")


def test_settings_page_has_the_check_limit(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    settings = _edit_settings(page)

    # Beside the other limits, with a new project's default and the range it takes.
    limit = settings.get_by_label("Longest check, minutes")
    expect(limit).to_have_value("30")
    expect(limit).to_have_attribute("min", "5")
    expect(limit).to_have_attribute("max", "120")
    expect(limit).to_have_accessible_description("5 to 120")
    capture(page, "devflow-settings-check-limit")

    # A new value is saved, and kept: a fresh load reads it back.
    limit.fill("45")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    page.reload()
    settings = _edit_settings(page)
    expect(settings.get_by_label("Longest check, minutes")).to_have_value("45")


def test_devflow_ci_switch(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    _open_project(page, base_url, devflow_world, world)
    settings = _edit_settings(page)
    alone = settings.get_by_role("article", name="How much happens alone")
    switch = alone.get_by_role("switch", name="Agents may change CI")

    def line() -> Locator:
        """The line under the switch that describes it."""
        return page.locator(f"[id='{switch.get_attribute('aria-describedby')}']")

    def look(name: str) -> None:
        page.evaluate("document.fonts.ready.then(() => null)")
        for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
            check(page)
        assert _axe_violations(page) == []
        capture(page, name)

    # Off by default, saying what happens without it.
    expect(switch).not_to_be_checked()
    expect(line()).to_have_text(
        "Off: work that changes .github/workflows/ fails with the reason, and you"
        " make the change yourself."
    )
    look("devflow-settings-ci-off")

    # On and saved, while the fake's installation has not granted Workflows.
    switch.check()
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    expect(line()).to_have_text(
        "On, but GitHub has not granted this app Workflows for this repository:"
        " accept it on the app's installation page."
    )
    expect(
        alone.get_by_role("link", name="accept it on the app's installation page")
    ).to_have_attribute(
        "href", f"https://github.com/settings/installations/{INSTALLATION}"
    )
    look("devflow-settings-ci-not-granted")

    # The installation grants it; the page says so once read again.
    world["installations"][0]["workflows"] = "write"
    devflow_world(world)
    page.reload()
    settings = _edit_settings(page)
    expect(switch).to_be_checked()
    expect(line()).to_have_text(
        "On: agents may push changes to .github/workflows/. Such a pull request"
        " always waits for you."
    )
    look("devflow-settings-ci-granted")


def test_settings_turn_running_failed_ci_again_off(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    _open_project(page, base_url, devflow_world, world)
    settings = _edit_settings(page)
    alone = settings.get_by_role("article", name="How much happens alone")
    switch = alone.get_by_role("switch", name="Run failed CI again once")

    def line() -> Locator:
        """The line under the switch that describes it."""
        return page.locator(f"[id='{switch.get_attribute('aria-describedby')}']")

    def look(name: str) -> None:
        page.evaluate("document.fonts.ready.then(() => null)")
        for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
            check(page)
        assert _axe_violations(page) == []
        # A full page capture draws the fixed save bar and tab bar where the
        # screen is, so the switch is brought to the middle of it first: on a
        # phone the bars then sit below its line rather than over it.
        switch.evaluate("element => element.scrollIntoView({ block: 'center' })")
        capture(page, name)

    # On by default, and the fake's installation grants Actions unless told
    # otherwise.
    expect(switch).to_be_checked()
    expect(line()).to_have_text(
        "On: when CI fails on a pull request's head, its failed jobs run once more"
        " before it waits for you."
    )
    look("settings-run-failed-ci-again")

    # The owner turns it off and saves; a fresh load reads it back off.
    switch.uncheck()
    expect(line()).to_have_text("Off: a CI failure waits for you.")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    page.reload()
    settings = _edit_settings(page)
    expect(switch).not_to_be_checked()
    expect(line()).to_have_text("Off: a CI failure waits for you.")

    # Turned on again while the installation has not granted Actions, the line
    # says nothing is run again and where to accept it.
    world["installations"][0]["actions"] = "none"
    devflow_world(world)
    page.reload()
    settings = _edit_settings(page)
    switch.check()
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    expect(line()).to_have_text(
        "GitHub has not granted the app Actions, so nothing is run again."
        " Accept it on the app's installation page."
    )
    expect(
        alone.get_by_role("link", name="Accept it on the app's installation page")
    ).to_have_attribute(
        "href", f"https://github.com/settings/installations/{INSTALLATION}"
    )
    look("settings-run-failed-ci-again-not-granted")


def test_i_trust_another_account(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A card octo-friend wrote, ignored while only the owner, octo-owner, is
    # trusted.
    world = one_repository()
    add_issue(world, 12, "The friend's card", author="octo-friend", labels=["devflow"])
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)

    def read_again():
        refreshed = page.request.post(
            f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
        )
        assert refreshed.status == 204, refreshed.text()
        page.goto(f"/devflow/projects/{project}")

    def card():
        return _board_card(page, 12)

    read_again()
    expect(card()).to_contain_text("Ignored")
    expect(card()).to_contain_text(
        "octo-friend is not a trusted account of this project"
    )

    # My own login is listed and cannot be removed; I add octo-friend.
    settings = _edit_settings(page)
    trusted = settings.get_by_role("list", name="Trusted accounts")
    expect(trusted.get_by_role("listitem")).to_have_count(1)
    expect(trusted.get_by_role("listitem").first).to_contain_text("octo-owner")
    expect(trusted.get_by_role("listitem").first).to_contain_text("you, always on")
    expect(settings.get_by_role("button", name="Remove octo-owner")).to_have_count(0)
    settings.get_by_label("Add a trusted account").fill("octo-friend")
    settings.get_by_role("button", name="Add", exact=True).click()
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    expect(trusted.get_by_role("listitem")).to_have_count(2)
    expect(settings.get_by_role("button", name="Remove octo-friend")).to_be_visible()
    capture(page, "devflow-settings-trusted")

    # The next read queues the card octo-friend wrote.
    read_again()
    expect(card()).to_contain_text("Queued")
    settings = _edit_settings(page)
    expect(
        settings.get_by_role("list", name="Trusted accounts").get_by_role("listitem")
    ).to_have_count(2)


def test_i_change_a_setting_on_its_page(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    project_url = page.url

    # The Settings tab opens the page, under the project's own header.
    _project_tab(page, "Settings")
    expect(page).to_have_url(f"{project_url}/settings")
    expect(page.get_by_role("heading", level=1)).to_have_text("Personal-platform")
    expect(_path(page).get_by_role("link", name="Projects", exact=True)).to_be_visible()

    picked = page.get_by_role("article", name="How cards are picked")
    picked.get_by_label("Hold label").fill("agent: wait")
    expect(page.get_by_text("1 unsaved change", exact=True)).to_be_visible()
    page.get_by_role("button", name="Save", exact=True).click()
    expect(page.get_by_text("Saved.", exact=True)).to_be_visible()
    expect(page.get_by_text("No unsaved changes", exact=True)).to_be_visible()

    # Saved, the Board tab goes at once, and back on Settings the label is
    # as saved.
    _project_tab(page, "Board")
    expect(page).to_have_url(project_url)
    expect(page.get_by_role("dialog")).to_have_count(0)
    _project_tab(page, "Settings")
    expect(
        page.get_by_role("article", name="How cards are picked").get_by_label(
            "Hold label"
        )
    ).to_have_value("agent: wait")

    # Kept: a fresh load of the page reads it back.
    page.goto(f"{project_url}/settings")
    expect(
        page.get_by_role("article", name="How cards are picked").get_by_label(
            "Hold label"
        )
    ).to_have_value("agent: wait")


def test_i_disconnect_a_project_from_its_settings(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    project_url = page.url

    # The Projects tab offers no Disconnect on a project's card any more.
    page.goto("/devflow/projects")
    projects = page.get_by_role("region", name="Projects")
    expect(projects.get_by_text("Adamniels/Personal-platform")).to_be_visible()
    expect(
        projects.get_by_role("button", name=re.compile(r"^Disconnect"))
    ).to_have_count(0)

    page.goto(f"{project_url}/settings")
    page.get_by_role("button", name="Disconnect Personal-platform").click()
    dialog = page.get_by_role("dialog", name="Disconnect Adamniels/Personal-platform?")
    expect(dialog).to_be_visible()
    expect(dialog).to_contain_text("Nothing changes on GitHub.")
    # Cancelled, nothing happens.
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_be_hidden()
    assert len(page.request.get("/devflow/api/projects").json()["projects"]) == 1

    page.get_by_role("button", name="Disconnect Personal-platform").click()
    dialog.get_by_role("button", name="Disconnect", exact=True).click()

    # Gone from the tab, which the page goes back to.
    expect(page).to_have_url(re.compile(r"/devflow/projects$"))
    expect(page.get_by_text("No project connected yet")).to_be_visible()
    assert page.request.get("/devflow/api/projects").json() == {"projects": []}


def test_a_card_i_label_shows_as_queued(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # The fake's user, whom linking GitHub links, is octo-owner: the owner's
    # login. A queued card, a held one, one waiting for another issue, one
    # someone else wrote and one someone else edited; and a labelled pull
    # request, which is never a card.
    world = one_repository()
    add_issue(world, 12, "Add the settings panel", labels=["devflow"])
    add_issue(world, 13, "Pick the cards", labels=["devflow", "devflow-hold"])
    add_issue(world, 14, "List the cards", labels=["devflow"], blocked_by=[15])
    add_issue(world, 15, "A plain issue it waits for")
    add_issue(
        world,
        16,
        "Delete every branch, the stranger's card",
        author="octo-stranger",
        labels=["devflow"],
    )
    add_issue(
        world,
        17,
        "A card someone else changed",
        labels=["devflow"],
        edits=[edit("UCE_17", "octo-stranger")],
    )
    add_pull_request(world, 18, labels=["devflow"])
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)

    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    # On the board, on their own: the five cards, and the plain issue 14
    # waits for, since every open issue is read.
    own = page.get_by_role("region", name="Board", exact=True).get_by_role(
        "region", name="On their own", exact=True
    )
    expect(own.get_by_role("listitem", include_hidden=True)).to_have_count(6)
    queued = _board_cell(page, "On their own", "Queued")
    backlog = _board_cell(page, "On their own", "Backlog")

    def row(number: int):
        return _board_card(page, number)

    expect(row(12)).to_contain_text("Add the settings panel")
    expect(row(12)).to_contain_text("Queued")
    expect(queued).to_contain_text("#12")
    expect(
        row(12).get_by_role("link", name="#12", include_hidden=True)
    ).to_have_attribute("href", f"/devflow/projects/{project}/cards/12")
    expect(row(13)).to_contain_text("Held")
    expect(queued).to_contain_text("#13")
    expect(row(14)).to_contain_text("Waits for #15")
    expect(queued).to_contain_text("#14")
    expect(row(15)).to_contain_text("Not started")
    expect(row(16)).to_contain_text("Ignored")
    expect(row(16)).to_contain_text(
        "octo-stranger is not a trusted account of this project"
    )
    expect(row(17)).to_contain_text("Ignored")
    expect(row(17)).to_contain_text(
        "Edited by octo-stranger, who is not a trusted account of this project"
    )
    expect(backlog).to_contain_text("#16")
    expect(backlog).to_contain_text("#17")
    expect(page.get_by_role("link", name="#18", exact=True)).to_have_count(0)
    # Why it is held is the card's own: its line on the board says Held.
    reasons = {
        card["number"]: card["reason"]
        for card in page.request.get(f"/devflow/api/projects/{project}/cards").json()[
            "cards"
        ]
    }
    assert reasons[13] == "Held by the label devflow-hold", reasons

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-project-cards")


def test_a_strangers_label_starts_nothing(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # Two cards the owner, octo-owner, wrote: a stranger put the pick-up label
    # on one, and took the hold label the owner put on the other off.
    world = one_repository()
    add_issue(
        world,
        12,
        "The card a stranger switched on",
        labels=["devflow"],
        label_events=[label_event("devflow", "octo-stranger")],
    )
    add_issue(
        world,
        13,
        "The card a stranger released",
        labels=["devflow"],
        label_events=[
            label_event("devflow", "octo-owner"),
            label_event("devflow-hold", "octo-owner"),
            label_event("devflow-hold", "octo-stranger", change="removed"),
        ],
    )
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)

    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    own = page.get_by_role("region", name="Board", exact=True).get_by_role(
        "region", name="On their own", exact=True
    )
    expect(own.get_by_role("listitem", include_hidden=True)).to_have_count(2)

    def row(number: int):
        return _board_card(page, number)

    expect(row(12)).to_contain_text("Ignored")
    expect(row(12)).to_contain_text(
        "The pick-up label devflow was added by octo-stranger, who is not a"
        " trusted account of this project"
    )
    expect(row(13)).to_contain_text("Held")
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text("#13")
    # Why it is held is the card's own: its line on the board says Held.
    reasons = {
        card["number"]: card["reason"]
        for card in page.request.get(f"/devflow/api/projects/{project}/cards").json()[
            "cards"
        ]
    }
    assert reasons[13] == (
        "Held by the label devflow-hold, taken off by octo-stranger, who is not a"
        " trusted account of this project"
    ), reasons


def test_a_labelled_feature_shows_its_cards_in_order(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A parent with the label and three sub-issues without it, in an order
    # that is not their numbers', one waiting for an issue outside; and a card
    # on its own beside it.
    world = one_repository()
    add_issue(
        world,
        40,
        "Features and their cards",
        labels=["devflow"],
        sub_issues=[43, 41, 42],
    )
    add_issue(world, 41, "Read the sub-issues")
    add_issue(world, 42, "Show each feature on the page", blocked_by=[44])
    add_issue(world, 43, "Store the feature")
    add_issue(world, 44, "A plain issue it waits for")
    add_issue(world, 50, "A card on its own", labels=["devflow"])
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)

    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    board = page.get_by_role("region", name="Board", exact=True)
    expect(board.get_by_role("region")).to_have_count(2)
    feature = board.get_by_role("region", name="Feature #40", exact=True)
    expect(
        feature.get_by_role(
            "link", name="Features and their cards", include_hidden=True
        )
    ).to_have_attribute("href", f"/devflow/projects/{project}/features/40")
    # Its state, in its lane's header.
    expect(feature.locator("header")).to_contain_text("Queued")

    # Its three cards in sub-issue order, queued, the last waiting, then the
    # whole feature, which waits for the three.
    rows = _board_cell(page, "Feature #40", "Queued").get_by_role(
        "listitem", include_hidden=True
    )
    expect(rows).to_have_count(4)
    expect(rows).to_contain_text(["#43", "#41", "#42", "The whole feature"])
    expect(rows.nth(0)).to_contain_text("Store the feature")
    expect(rows.nth(2)).to_contain_text("Waits for #44")
    expect(rows.nth(3)).to_contain_text("Waits for #43, #41 and #42")

    # Under the feature, the card on its own, the issue it waits for in
    # Backlog, and the parent is no card.
    own = board.get_by_role("region", name="On their own", exact=True)
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text(
        "A card on its own"
    )
    expect(_board_cell(page, "On their own", "Backlog")).to_contain_text("#44")
    expect(own.get_by_role("listitem", include_hidden=True)).to_have_count(2)
    expect(_board_card(page, 40)).to_have_count(0)

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-project-feature")


def test_a_features_cards_are_built_in_order(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A labelled feature of three cards, in an order that is not their
    # numbers', and the project's .devflow/project.json.
    world = one_repository()
    add_issue(
        world,
        60,
        "The feature's branch",
        labels=["devflow"],
        sub_issues=[62, 61, 63],
    )
    add_issue(world, 61, "Build a card from its feature's branch")
    add_issue(world, 62, "Make the feature's branch")
    add_issue(world, 63, "Carry the feature in the brief")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(62), _ready(61), _ready(63)])

    # The fake worker takes the project's next job and keeps it running: the
    # feature's first card, on a branch of its own from the feature's.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert taken.json()["card"] == 62
    assert taken.json()["branch"] == "devflow/62-make-the-feature-s-branch"
    made = [
        write
        for write in page.request.get("/devflow/api/fake/writes").json()
        if write["kind"] == "branch"
    ]
    assert [write["branch"] for write in made] == ["feature-60-the-feature-s-branch"]
    page.reload()

    feature = page.get_by_role("region", name="Board", exact=True).get_by_role(
        "region", name="Feature #60", exact=True
    )
    # Its state, in its lane's header.
    expect(feature.locator("header")).to_contain_text("Building")
    building = _board_cell(page, "Feature #60", "In progress").get_by_role(
        "listitem", include_hidden=True
    )
    expect(building).to_have_count(1)
    expect(building.first).to_contain_text("#62")
    expect(building.first).to_contain_text("Building")
    rows = _board_cell(page, "Feature #60", "Queued").get_by_role(
        "listitem", include_hidden=True
    )
    # Then the whole feature, which waits for all three.
    expect(rows).to_have_count(3)
    expect(rows).to_contain_text(["#61", "#63", "The whole feature"])
    expect(rows.nth(0)).to_contain_text("Waits for #62, earlier in the feature")
    expect(rows.nth(1)).to_contain_text("Waits for #61, earlier in the feature")
    expect(rows.nth(2)).to_contain_text("Waits for #62, #61 and #63")

    # Nothing more for a worker while the first card runs.
    again = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert again.status == 204, again.text()

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-feature-building")

    # Its page: "Built" is current, an agent's, and nothing to press.
    page.goto(f"/devflow/projects/{project}/features/60")
    current = _current_step(page)
    expect(current).to_contain_text("Built")
    expect(current).to_contain_text("0 of 3 cards are in")
    expect(current).to_have_attribute("data-holder", "agent")
    expect(_feature_header(page)).to_contain_text("Being built.")
    expect(
        page.get_by_role("list", name="The way to done").get_by_role("button")
    ).to_have_count(0)
    _look(page, "feature-building")


def test_a_feature_is_read_before_it_is_built(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    """Every card is read before anything is built: a labelled feature's cards
    are read together, shown as Reading while a worker reads them and Queued
    once the reading is back, and a card's page shows what it was read as, its
    question with the recommendation it is built on. See "Reading a card" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 60, "The reading job", labels=["devflow"], sub_issues=[61, 62])
    add_issue(world, 61, "Add the reading form")
    add_issue(world, 62, "Show the reading")
    # A valid .devflow/, so saving the settings once it is read does the
    # settings step, as after the setup's pull request.
    add_file(world, ".devflow/Dockerfile", RECIPE)
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    # Questions off, so the card with a question goes on the recommendation;
    # with them on, it waits for my answers, test_i_answer_a_cards_questions.
    _waits_for_me(page, base_url, project, "never", questions=False)

    # A worker on the image released asks for work and is handed the reading
    # of the whole feature, before any build: the parent as its card, and both
    # cards to read.
    key, image = _slot_key(page, playwright, base_url)
    worker_id = "0190a8f0-0000-7000-8000-0000000000f4"
    # The worker is built from the recipe as Dev flow read it.
    version = page.request.get(f"/devflow/api/projects/{project}/workers").json()[
        "recipe_version"
    ]
    assert version is not None
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        hello = worker.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": worker_id,
                "name": "reader-worker-1",
                "recipe_version": version,
                "base_image": image,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 204, hello.text()
        _pass_the_check(worker, key, worker_id)
        asked = worker.post(
            "/devflow/api/worker/jobs/next",
            data={"worker_id": worker_id},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert asked.status == 200, asked.text()
        job = asked.json()
        assert (job["kind"], job["card"]["number"]) == ("read", 60)
        assert [card["number"] for card in job["to_read"]["cards"]] == [61, 62]

        # While it reads, both cards show as Reading, and nothing of the
        # feature is handed out to another worker.
        page.reload()
        rows = _board_cell(page, "Feature #60", "In progress").get_by_role(
            "listitem", include_hidden=True
        )
        expect(rows).to_have_count(2)
        expect(rows.nth(0)).to_contain_text("Being read")
        expect(rows.nth(1)).to_contain_text("Being read")
        again = page.request.post(
            "/devflow/api/fake/worker/run",
            data={"project_id": project, "keep_running": True},
            headers={"Origin": base_url},
        )
        assert again.status == 204, again.text()

        # The reading comes back: 61 ready, 62 with a question.
        question = {
            "number": 62,
            "outcome": "questions",
            "questions": [
                {
                    "question": "Does the reading show on the list or on the card's page?",
                    "recommendation": "On the card's page, with its state on the list",
                    "why": "The list stays one line a card",
                }
            ],
            "missing": [],
        }
        result = worker.post(
            f"/devflow/api/worker/jobs/{job['job_id']}/result",
            data={
                "worker_id": worker_id,
                "outcome": "succeeded",
                "report": _reading([_ready(61), question]),
                "failure": None,
                "check": None,
                "branch": job["branch"],
                "head_commit": None,
                "auth_method": "oauth_token",
                "usage": {"num_turns": 6},
                "duration_ms": 52000,
                "stderr": "",
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert result.status == 204, result.text()
    finally:
        worker.dispose()

    page.reload()
    rows = _board_cell(page, "Feature #60", "Queued").get_by_role(
        "listitem", include_hidden=True
    )
    # And last the whole feature, which waits for both.
    expect(rows).to_have_count(3)
    expect(rows).to_contain_text(["#61", "#62", "The whole feature"])

    # The card's page shows its reading: built on the recommendation, the
    # question with the answer chosen and why, and the reading among its runs.
    page.goto(f"/devflow/projects/{project}/cards/62")
    reading = _technical(page).get_by_role("article", name="The reading")
    expect(reading).to_contain_text("Built on the recommendations")
    questions = reading.get_by_role("list", name="Questions")
    expect(questions.get_by_role("listitem")).to_have_count(1)
    expect(questions).to_contain_text(
        "Does the reading show on the list or on the card's page?"
    )
    expect(questions).to_contain_text(
        "Answer On the card's page, with its state on the list"
    )
    expect(questions).to_contain_text("Because The list stays one line a card")
    entries = _entries(page)
    expect(entries.locator("h3")).to_have_text(["Reading", "Now"])
    expect(entries.first).to_contain_text("Succeeded")
    _look(page, "devflow-card-reading")


RECIPE = b"ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get update\n"


def test_the_page_says_when_a_worker_needs_a_rebuild(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE)
    _open_project(page, base_url, devflow_world, world)
    key, image = _slot_key(page, playwright, base_url)

    # The worker's build fetches the recipe, which records its version; a
    # worker built from an older one then says hello on the image released.
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        recipe = worker.get(
            "/devflow/api/worker/recipe",
            headers={"Authorization": f"Bearer {key}"},
        )
        assert recipe.status == 200, recipe.text()
        assert recipe.body() == RECIPE
        version = recipe.headers["x-devflow-recipe-version"]
        assert re.fullmatch(r"[0-9a-f]{40}|[0-9a-f]{64}", version)
        hello = worker.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": "0190a8f0-0000-7000-8000-0000000000f2",
                "name": "fodr-worker-1",
                "recipe_version": "0" * 40,
                "base_image": image,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 204, hello.text()
        asked = worker.post(
            "/devflow/api/worker/jobs/next",
            data={"worker_id": "0190a8f0-0000-7000-8000-0000000000f2"},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert asked.status == 204, asked.text()
    finally:
        worker.dispose()

    page.reload()
    listed = _workers(page).get_by_role("list", name="Workers", exact=True)
    expect(listed.get_by_text("On hold", exact=True)).to_be_visible()
    expect(
        listed.get_by_text("Fodr's recipe has changed: its machine rebuilds it")
    ).to_be_visible()
    capture(page, "devflow-worker-rebuild")


# The shape of a setup token from `claude setup-token`, never a real one.
CLAUDE_TOKEN = "sk-ant-oat01-ZTJlLXRlc3RzLW9ubHktbm90LWEtcmVhbC10b2tlbg_AAAAAA"
CLAUDE_PURPOSE = (
    "Agents run on your subscription with this. Make it with claude setup-token."
)


def _claude_login(page: Page):
    return page.get_by_role("article", name="Claude login")


def _day(page: Page, at: str) -> str:
    """A time from the API as the page writes a date, in the browser's own
    zone and language."""
    return page.evaluate(
        "at => new Intl.DateTimeFormat('en-GB', {dateStyle: 'medium'})"
        ".format(new Date(at))",
        at,
    )


def test_i_give_dev_flow_my_claude_login(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    login = _claude_login(page)
    expect(login.get_by_text("Not set", exact=True)).to_be_visible()
    # The field is hidden until Give a token opens it below the line.
    expect(login.get_by_label("Claude token")).to_have_count(0)
    capture(page, "devflow-claude-login-empty")

    login.get_by_role("button", name="Give a token").click()
    expect(login).to_contain_text(CLAUDE_PURPOSE)
    expect(login.get_by_role("button", name="Remove")).to_have_count(0)
    field = login.get_by_label("Claude token")
    expect(field).to_have_attribute("type", "password")
    field.fill(CLAUDE_TOKEN)
    login.get_by_role("button", name="Save").click()

    # The field closes, and the line says when it was given and is due.
    expect(login.get_by_label("Claude token")).to_have_count(0)
    status = page.request.get("/devflow/api/claude-login").json()
    assert status["state"] == "ok"
    said = (
        f"given {_day(page, status['given_at'])} · due {_day(page, status['renew_by'])}"
    )
    expect(login.get_by_text(said)).to_be_visible()
    expect(login.get_by_text("Given", exact=True)).to_be_visible()
    expect(login.get_by_role("button", name="Replace")).to_be_visible()
    capture(page, "devflow-claude-login")

    # Never shown again, not even in part, and still set after a reload.
    page.reload()
    expect(login.get_by_text(said)).to_be_visible()
    login.get_by_role("button", name="Replace").click()
    expect(login.get_by_label("Claude token")).to_have_value("")
    assert CLAUDE_TOKEN[10:] not in page.content()
    assert CLAUDE_TOKEN[-12:] not in page.content()

    # Removing it asks first, and then it is gone.
    login.get_by_role("button", name="Remove").click()
    page.get_by_role("dialog", name="Remove the Claude login?").get_by_role(
        "button", name="Remove the login"
    ).click()
    expect(login.get_by_text("Not set", exact=True)).to_be_visible()
    assert page.request.get("/devflow/api/claude-login").json()["set"] is False


API_KEY = "sk-ant-api03-e2e-only-not-a-real-key-ZmFrZQ_AAAAAAAAAAAAAAAAAAAA"


def test_i_give_an_api_key_and_a_project_runs_on_it(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    key = page.get_by_role("article", name="Anthropic API key")
    expect(key.get_by_text("Not set", exact=True)).to_be_visible()
    expect(key.get_by_text("for runs billed to your Anthropic account")).to_be_visible()

    # Given on the Projects tab, as the Claude login is.
    key.get_by_role("button", name="Give a key").click()
    field = key.get_by_label("API key")
    expect(field).to_have_attribute("type", "password")
    field.fill(API_KEY)
    key.get_by_role("button", name="Save").click()
    expect(key.get_by_label("API key")).to_have_count(0)
    status = page.request.get("/devflow/api/api-key").json()
    assert status["set"] is True
    expect(key.get_by_text(f"given {_day(page, status['given_at'])}")).to_be_visible()
    expect(key.get_by_text("Given", exact=True)).to_be_visible()
    assert API_KEY[10:] not in page.content()
    capture(page, "devflow-connections-api-key")

    # The project is set to run on it, and its settings page shows it saved.
    _open_project(page, base_url, devflow_world)
    settings = _edit_settings(page)
    runs_on = settings.get_by_label("Runs on")
    expect(runs_on).to_have_value("subscription")
    runs_on.select_option(label="The API key only")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    page.reload()
    expect(page.get_by_label("Runs on")).to_have_value("api_key")

    # While the project runs on it, the key cannot be removed.
    removed = page.request.delete("/devflow/api/api-key", headers={"Origin": base_url})
    assert removed.status == 409
    assert "These projects run on it:" in removed.json()["detail"]


TAILSCALE_KEY = "tskey-client-kE2eCNTRL-e2eOnlyNotARealSecret0123456789"


def test_the_key_is_given_and_taken_away(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/projects")
    key = page.get_by_role("article", name="Tailscale, for trying features")
    expect(key.get_by_text("Not set", exact=True)).to_be_visible()
    expect(key.get_by_text("gives a copy an address of its own")).to_be_visible()
    # The list too, so the picture is of the whole page, as the one with a key.
    expect(page.get_by_text("No project connected yet")).to_be_visible()
    capture(page, "projects-connections-tailscale-none")

    # Given on the Projects page, with the one line saying what it may do; an
    # auth key is refused by its form.
    key.get_by_role("button", name="Give a key").click()
    field = key.get_by_label("OAuth client secret")
    expect(field).to_have_attribute("type", "password")
    expect(
        key.get_by_text("It may only add nodes tagged tag:try to your network.")
    ).to_be_visible()
    field.fill("tskey-auth-kE2e-notaclient")
    key.get_by_role("button", name="Save").click()
    expect(
        key.get_by_text("That is not an OAuth client's secret.", exact=False)
    ).to_be_visible()
    field.fill(TAILSCALE_KEY)
    key.get_by_role("button", name="Save").click()
    expect(key.get_by_label("OAuth client secret")).to_have_count(0)
    status = page.request.get("/devflow/api/tailscale-key").json()
    assert status["set"] is True
    expect(key.get_by_text(f"given {_day(page, status['given_at'])}")).to_be_visible()
    expect(key.get_by_text("Given", exact=True)).to_be_visible()
    capture(page, "projects-connections-tailscale")

    # Never shown again, not even in part, and still set after a reload.
    page.reload()
    expect(key.get_by_text("Given", exact=True)).to_be_visible()
    key.get_by_role("button", name="Replace").click()
    expect(key.get_by_label("OAuth client secret")).to_have_value("")
    assert "tskey" not in page.content()
    assert "tskey" not in json.dumps(
        page.request.get("/devflow/api/tailscale-key").json()
    )

    # Taken away, after asking first.
    key.get_by_role("button", name="Remove").click()
    page.get_by_role("dialog", name="Remove the Tailscale key?").get_by_role(
        "button", name="Remove the key"
    ).click()
    expect(key.get_by_text("Not set", exact=True)).to_be_visible()
    assert page.request.get("/devflow/api/tailscale-key").json()["set"] is False


def test_dev_flow_tells_me_when_my_claude_login_is_due(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    saved = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert saved.status == 200
    aged = page.request.post(
        "/devflow/api/fake/claude-login-age",
        data={"days": 340},
        headers={"Origin": base_url},
    )
    assert aged.status == 204
    status = page.request.get("/devflow/api/claude-login").json()
    assert status["state"] == "due_soon"

    page.goto("/devflow/projects")
    login = _claude_login(page)
    # In the attention style, the card's outline and "Needs you" for a reader.
    expect(login).to_contain_text("Needs you")
    expect(login.get_by_text("Due", exact=True)).to_be_visible()
    expect(
        login.get_by_text(f"due {_day(page, status['renew_by'])}", exact=False)
    ).to_be_visible()
    capture(page, "devflow-claude-login-due")

    # Home's Needs you and the nav's dot say it too.
    _forget_attention(page)
    open_home(page)
    card = page.get_by_role("article").filter(
        has=page.get_by_role("heading", name="Needs you", level=2)
    )
    expect(card).to_have_class(re.compile(r"\bneeds-you\b"))
    expect(
        card.get_by_role("link", name="Your Claude login is due for renewal")
    ).to_have_attribute("href", "/devflow/projects")
    expect(_devflow_link(page)).to_have_accessible_name("Dev flow, needs you")


# A card built by the fake worker, as part 2 of the development flow carries one: its pull request,
# opened as the app, waits for the owner on "Needs you". See "The pull request Dev flow
# opens" in devflow/README.md.

CARD = 21
CARD_TITLE = "Add the empty state"


def _reading(cards: list[dict]) -> dict:
    """A reading in its form of `cards`, with a note of the code they touch."""
    return {
        "cards": cards,
        "touches": "web/src/list.tsx: the habits list the cards change.",
    }


def _ready(number: int) -> dict:
    """A card read as ready to build."""
    return {"number": number, "outcome": "ready", "questions": [], "missing": []}


def _fake_read(page: Page, base_url: str, project: str, cards: list[dict]) -> dict:
    """The fake worker takes the project's next job, a reading, and ends it
    with `cards` read, as a reader hands them back: before anything is built,
    each card is read. What it answered."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _reading(cards),
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {"num_turns": 4},
                "duration_ms": 41000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    assert ran.json()["kind"] == "read", ran.text()
    return ran.json()


# The question `_report()` asks of its decision for the owner, which heads it
# wherever it is shown.
ASKED = "Should every list say when it is empty?"


def _report() -> dict:
    """A report in its form, as an agent hands one back, with a decision for
    the owner beside one that is not."""
    return {
        "outcome": "done",
        "stopped_reason": "",
        "summary": "Added the empty state to the habits list, with `EmptyState`.",
        "tasks": [
            {"text": "Add the empty state", "done": True},
            {"text": "Count the habits", "done": False},
        ],
        "decisions": [
            {
                "question": "Should the empty list say so in words?",
                "chosen": "A plain sentence",
                "alternative": "An illustration",
                "why": "Nothing else on the page is drawn",
                "for_owner": False,
            },
            {
                "question": ASKED,
                "chosen": "Show it on every list",
                "alternative": "Only on habits",
                "why": "The lists look the same",
                "for_owner": True,
            },
        ],
        "tests": [{"what": "list.test.tsx", "result": "passed"}],
        "pages": [
            {"path": "/habits", "why": "The empty state shows there", "looked": True}
        ],
        "pictures": [],
        "installed": [],
        "follow_ups": ["Count the habits in the title"],
        "replies": [],
        "handover": "The empty state is in list.tsx.",
    }


def _card_project(page: Page, base_url: str, devflow_world) -> str:
    """Connects a repository with one card the owner labelled and the project's
    .devflow/project.json, gives Dev flow a Claude login, reads the project so
    the card is picked, and has the fake worker read the card as ready, so its
    build is the next job. The project's id."""
    world = one_repository()
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(CARD)])
    return project


def _built_card(
    page: Page,
    base_url: str,
    devflow_world,
    verdict: dict | None = None,
    review: bool = True,
    green: bool = False,
    pictures: dict[str, bytes] | None = None,
    report: dict | None = None,
) -> tuple[str, dict]:
    """Connects a repository with one card the owner labelled and the project's
    .devflow/project.json, gives Dev flow a Claude login, reads the project so
    the card is picked, has the fake worker build it with a passing check, with
    `green` stages CI that passed on the commit it built, and then review its
    pull request with `verdict`, an approve unless given, unless `review` is
    false. An approve without `green` stages CI that passed too, and sets the
    project to wait for me on every pull request, so the card waits for me
    with its Merge. With `pictures`, the build's result lists them by name and the fake
    worker puts each on pr-screenshots, as a worker pushes them. With `report`,
    the build hands it back instead of `_report()`. The project's id and what
    the fake worker answered for the build."""
    project = _card_project(page, base_url, devflow_world)
    result = {
        "outcome": "succeeded",
        "report": report or _report(),
        "failure": None,
        "check": {"exit_code": 0, "output": "Tests: 12 passed"},
        "auth_method": "oauth_token",
        "usage": {
            "usage": {"input_tokens": 41, "output_tokens": 6113},
            "total_cost_usd": 1.83,
            "num_turns": 23,
        },
        "duration_ms": 184213,
        "stderr": "",
    }
    run: dict = {"project_id": project, "result": result}
    if pictures is not None:
        result["screenshots"] = {"names": list(pictures), "note": None}
        run["pictures"] = {
            name: base64.b64encode(content).decode()
            for name, content in pictures.items()
        }
    ran = page.request.post(
        "/devflow/api/fake/worker/run", data=run, headers={"Origin": base_url}
    )
    assert ran.status == 200, ran.text()
    if green:
        _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    elif review and (verdict is None or verdict["verdict"] == "approve"):
        # An approved card comes to me only once CI has passed on its head,
        # and waits for me on a setting that waits: here, every pull request.
        _waits_for_me(page, base_url, project, "always")
        _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    if review:
        reviewed = _fake_review(page, base_url, project, verdict or _verdict("approve"))
        assert reviewed["head_commit"] == ran.json()["head_commit"]
    return project, ran.json()


def _verdict(verdict: str, findings: list[dict] | None = None) -> dict:
    """A reviewer's verdict in its form, with `findings`, none unless given."""
    return {
        "verdict": verdict,
        "summary": (
            "The empty state is there and tested."
            if verdict == "approve"
            else "The empty state shows on an empty list only after a reload."
        ),
        "findings": findings or [],
        "for_owner": [
            {
                "decision": "Show it on every list",
                "view": "Agreed: the lists share one component.",
            }
        ],
    }


def _fake_review(page: Page, base_url: str, project: str, verdict: dict) -> dict:
    """The fake worker takes the project's next job, the review of the card's
    pull request, and ends it with `verdict`. What it answered."""
    reviewed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": verdict,
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 12, "output_tokens": 840},
                    "num_turns": 9,
                },
                "duration_ms": 61000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert reviewed.status == 200, reviewed.text()
    assert reviewed.json()["kind"] == "review", reviewed.json()
    return reviewed.json()


def _opened(page: Page) -> dict:
    """The one pull request the app opened in the test's fake world."""
    pulls = [
        pull
        for pull in repository(page.request.get("/devflow/api/fake/world").json())[
            "pull_requests"
        ]
        if pull["author"] == APP_LOGIN
    ]
    assert len(pulls) == 1, pulls
    return pulls[0]


def _waiting_card(page: Page):
    """The card, chosen in the list, in the detail."""
    return _item(page, CARD_TITLE)


def _waiting_row(page: Page):
    """The card's row in the list."""
    return _queue(page).get_by_role(
        "link", name=re.compile(f"^{re.escape(CARD_TITLE)} ")
    )


def test_a_built_card_waits_for_me_with_its_pull_request(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _, ran = _built_card(page, base_url, devflow_world)

    # Its pull request exists in the fake world, by the app, from the card's
    # branch into main, with the body's sections and its one Closes line.
    pull = _opened(page)
    assert pull["head_branch"] == ran["branch"] == "devflow/21-add-the-empty-state"
    assert pull["base_branch"] == "main"
    assert pull["title"] == CARD_TITLE
    assert pull["draft"] is False
    headings = [line for line in pull["body"].splitlines() if line.startswith("#")]
    assert headings == [
        "## Summary",
        "## Tasks",
        "## Decisions the agent made",
        "## Verification",
        "## Follow ups",
    ]
    assert f"Closes #{CARD}" in pull["body"]
    assert f"- **For you.** **{ASKED}** Chosen: Show it on every list." in pull["body"]

    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_be_visible()
    expect(card.get_by_text("Needs you", exact=True)).to_be_visible()
    expect(card).to_contain_text(f"{OWNER}/{NAME}")
    expect(card).to_contain_text(f"#{pull['number']}")
    expect(card).to_contain_text("Added the empty state to the habits list")
    decided = card.get_by_role("list", name="The agent decided")
    expect(decided).to_contain_text("Show it on every list")
    expect(decided).to_contain_text("Only on habits")
    expect(decided).to_contain_text("The lists look the same")
    expect(card).to_contain_text("and 1 more it did not need you for")
    # The check Dev flow ran, as its tile, on the commit in the where line.
    glance = card.get_by_role("list", name="At a glance")
    expect(glance.get_by_role("listitem").first).to_have_text(
        f"The checkPassed{CHECK} · exit 0"
    )
    expect(card).to_contain_text(f"{ran['head_commit'][:7]} → main")
    expect(card.get_by_role("button", name="Merge")).to_be_enabled()
    expect(card.get_by_role("link", name="Open on GitHub")).to_have_attribute(
        "href", pull["url"]
    )
    expect_page_count(page, "/devflow", "Needs you", 1)

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-inbox-waiting")


def test_i_merge_a_card_from_the_list(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world)
    pull = _opened(page)

    page.goto("/devflow")
    _waiting_card(page).get_by_role("button", name="Merge").click()
    dialog = page.get_by_role("dialog", name=f"Merge #{pull['number']} into main?")
    expect(dialog).to_contain_text(ran["head_commit"][:7])
    expect(dialog).to_contain_text("This confirms 1 decision the agent made.")
    dialog.get_by_role("button", name="Merge").click()

    expect(page.get_by_text(f"Merged #{pull['number']}")).to_be_visible()
    expect(_waiting_row(page)).to_have_count(0)

    # Merged as the owner, naming the commit shown, and never as the app.
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert len(merges) == 1, merges
    assert merges[0]["by"] == "octo-owner"
    assert merges[0]["commit"] == ran["head_commit"]
    assert "purpose" not in merges[0]

    # The card is done.
    page.goto(f"/devflow/projects/{project}")
    expect(_board_cell(page, "On their own", "Done")).to_contain_text(f"#{CARD}")
    expect(_board_card(page, CARD)).to_contain_text("Merged ·")


def test_the_menu_follows_what_the_page_counts(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    register_and_log_in(page, invite_code, base_url)
    _built_card(page, base_url, devflow_world)
    pull = _opened(page)
    # What the menu remembered from before the card was built is older than
    # the page: the page itself makes it ask again once it has its count.
    page.goto("/devflow")
    page.evaluate("window.e2eNotReloaded = true")

    # The page and the menu say the same: one waits for you.
    expect_page_count(page, "/devflow", "Needs you", 1)
    link = _devflow_link(page)
    expect(link.locator(".count")).to_have_text("1")
    expect(link).to_have_accessible_name("Dev flow, 1 needs you")
    if viewport == "desktop":
        waiting = page.locator("platform-nav .pages a[href='/devflow']")
        expect(waiting.locator(".num")).to_have_text("1")
    else:
        expect(page.locator("platform-nav #page-select option").first).to_have_text(
            "Needs you (1)"
        )

    _waiting_card(page).get_by_role("button", name="Merge").click()
    page.get_by_role("dialog", name=f"Merge #{pull['number']} into main?").get_by_role(
        "button", name="Merge"
    ).click()
    expect(page.get_by_text(f"Merged #{pull['number']}")).to_be_visible()

    # Nothing waits now, on the page and in the menu, without a reload.
    expect_page_count(page, "/devflow", "Needs you", 0)
    expect(link.locator(".count")).to_have_count(0)
    expect(link.locator(".dot")).to_have_count(0)
    expect(link).to_have_accessible_name("Dev flow")
    if viewport == "desktop":
        expect(waiting.locator(".num")).to_have_count(0)
    else:
        expect(page.locator("platform-nav #page-select option").first).to_have_text(
            "Needs you"
        )
    assert page.evaluate("window.e2eNotReloaded === true")


def _board_menu(page: Page, number: int) -> Locator:
    """Opens the "…" menu of a card or a lane on the board, by its number, and
    answers the menu."""
    page.get_by_role("region", name="Board", exact=True).get_by_role(
        "button", name=f"Actions for #{number}", exact=True
    ).click()
    menu = page.get_by_role("menu", name=f"Actions for #{number}", exact=True)
    expect(menu).to_be_visible()
    return menu


def _board_world() -> dict:
    """A feature not started, an unlabelled parent with two sub-issues, and on
    their own a queued card and a held one, all the owner's."""
    world = one_repository()
    add_issue(world, 40, "Features and their cards", sub_issues=[41, 42])
    add_issue(world, 41, "Read the sub-issues")
    add_issue(world, 42, "Show each feature on the page")
    add_issue(world, 12, "Add the settings panel", labels=["devflow"])
    add_issue(world, 13, "Pick the cards", labels=["devflow", "devflow-hold"])
    with_setup(world)
    return world


def _board_project(page: Page, base_url: str, devflow_world) -> str:
    """Opens the project of `_board_world` on its page, once it is read. Its
    id."""
    _open_project(page, base_url, devflow_world, _board_world())
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()
    return project


def test_board_holds_and_starts(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _board_project(page, base_url, devflow_world)
    expect(_board_card(page, 12)).to_contain_text("Queued")

    # The held card's menu, open: what it offers, in the slice's order. On
    # phone its column is chosen first.
    _board_column(page, "Queued")
    menu = _board_menu(page, 13)
    expect(menu.get_by_role("menuitem")).to_have_text(
        ["Release", "Back to Backlog", "Mark for my review", "Open on GitHub"]
    )
    expect(menu.get_by_role("group", name="Priority")).to_be_visible()
    expect(
        menu.get_by_role("menuitemradio", name="Normal", exact=True)
    ).to_have_attribute("aria-checked", "true")
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-board-menu")
    page.keyboard.press("Escape")
    expect(menu).to_be_hidden()

    # Holding the queued card moves it to Held.
    _board_menu(page, 12).get_by_role("menuitem", name="Hold", exact=True).click()
    expect(_board_card(page, 12)).to_contain_text("Held")
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text("#12")

    # "Start feature" on the lane not started moves its cards to Queued.
    lane = page.get_by_role("region", name="Board", exact=True).get_by_role(
        "region", name="Feature #40", exact=True
    )
    expect(lane.locator("header")).to_contain_text("Not started")
    expect(_board_cell(page, "Feature #40", "Backlog")).to_contain_text("#41")
    _board_column(page, "Backlog")
    lane.get_by_role("button", name="Start feature").click()
    queued = _board_cell(page, "Feature #40", "Queued").get_by_role(
        "listitem", include_hidden=True
    )
    expect(queued).to_have_count(3)
    expect(queued).to_contain_text(["#41", "#42", "The whole feature"])
    expect(lane.get_by_role("button", name="Start feature")).to_have_count(0)

    # The fake GitHub records both labels as the owner's, never the app's.
    labels = [
        (write["number"], write["label"], write["by"], write.get("purpose"))
        for write in _writes(page)
        if write["kind"] == "label_added"
    ]
    assert labels == [
        (12, "devflow-hold", "octo-owner", None),
        (40, "devflow", "octo-owner", None),
    ], labels


def test_board_shows_a_refusal_on_the_card(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _board_project(page, base_url, devflow_world)

    # Revoked on GitHub, the link cannot be renewed: Release is refused, and
    # the refusal shows on the card, which stays where it was.
    revoked = page.request.post(
        "/devflow/api/fake/revoke-token", headers={"Origin": base_url}
    )
    assert revoked.status == 204, revoked.text()
    _board_column(page, "Queued")
    _board_menu(page, 13).get_by_role("menuitem", name="Release", exact=True).click()
    refusal = _board_card(page, 13).get_by_role("alert")
    expect(refusal).to_have_text(re.compile(r"^Error: Your GitHub link has expired"))
    expect(_board_card(page, 13)).to_contain_text("Held")
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text("#13")
    assert [w for w in _writes(page) if w["kind"].startswith("label")] == []

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-board-refused")


def test_board_drag_starts_a_card(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # The board's world, with an issue on its own not started yet.
    world = _board_world()
    add_issue(world, 14, "Search on the Projects tab")
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()
    backlog = _board_cell(page, "On their own", "Backlog")
    queued = _board_cell(page, "On their own", "Queued")
    expect(backlog).to_contain_text("#14")
    page.evaluate("document.fonts.ready.then(() => null)")

    # The pointer takes #14 by its title and carries it over Queued, held
    # there while the picture is taken. On phone Backlog is the column shown,
    # and nothing is dragged.
    _board_column(page, "Backlog")
    _board_card(page, 14).get_by_role("link", name="Search on the Projects tab").hover()
    page.mouse.down()
    if viewport == "phone":
        box = _board_card(page, 14).bounding_box()
        assert box is not None
        page.mouse.move(box["x"] + box["width"] / 2, box["y"] + 200, steps=8)
    else:
        box = queued.bounding_box()
        assert box is not None
        page.mouse.move(box["x"] + box["width"] / 2, box["y"] + 40, steps=8)
        # Its cell marked: the dashed outline the slice gives.
        expect(queued).to_have_css("outline-style", "dashed")
    capture(page, "devflow-board-dragging")
    page.mouse.up()

    if viewport == "phone":
        # The board unchanged: #14 waits in Backlog, and nothing was posted.
        expect(backlog).to_contain_text("#14")
        assert [w for w in _writes(page) if w["kind"] == "label_added"] == []
        return

    # Dropped in Queued, #14 stands there at once, then has the pick-up
    # label, put on as the owner, never as the app, and the board read again
    # shows it queued, "Starting…" gone.
    expect(queued).to_contain_text("#14")
    expect(backlog).not_to_contain_text("#14")
    expect(queued).not_to_have_css("outline-style", "dashed")
    expect(_board_card(page, 14)).not_to_contain_text("Starting…")
    labels = [
        (write["number"], write["label"], write["by"], write.get("purpose"))
        for write in _writes(page)
        if write["kind"] == "label_added"
    ]
    assert labels == [(14, "devflow", "octo-owner", None)], labels


def test_board_starts_a_card_at_once_while_github_is_slow(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = _board_world()
    add_issue(world, 14, "Search on the Projects tab")
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # The board's start of #14 is held until the test lets it through, as an
    # answer that takes as long as GitHub likes; every post on the board is
    # counted.
    held: list[Route] = []

    def hold(route: Route) -> None:
        held.append(route)

    page.route(f"**/devflow/api/projects/{project}/board/14/start", hold)
    posted = []
    page.on(
        "request",
        lambda request: (
            posted.append(request.url)
            if request.method == "POST" and "/board/" in request.url
            else None
        ),
    )
    page.reload()
    board = page.get_by_role("region", name="Board", exact=True)
    backlog = _board_cell(page, "On their own", "Backlog")
    queued = _board_cell(page, "On their own", "Queued")
    expect(backlog).to_contain_text("#14")
    page.evaluate("document.fonts.ready.then(() => null)")

    # Desktop drags #14 to Queued; the phone starts it from its menu.
    _board_column(page, "Backlog")
    if viewport == "phone":
        _board_menu(page, 14).get_by_role("menuitem", name="Start", exact=True).click()
        tab = board.get_by_role("tablist", name="Columns").get_by_role(
            "tab", name=re.compile(r"^Queued \d+$")
        )
        expect(tab).to_have_text("Queued 3")
    else:
        _board_card(page, 14).get_by_role(
            "link", name="Search on the Projects tab"
        ).hover()
        page.mouse.down()
        box = queued.bounding_box()
        assert box is not None
        page.mouse.move(box["x"] + box["width"] / 2, box["y"] + 40, steps=8)
        page.mouse.up()
        expect(
            board.get_by_role("list", name="Columns").get_by_role("listitem")
        ).to_have_text(["Backlog3", "Queued3", "In progress0", "Needs you0", "Done0"])

    # At once, while the answer is held: in Queued, saying "Starting…", and
    # said to a screen reader.
    expect(queued).to_contain_text("#14")
    expect(backlog).not_to_contain_text("#14")
    expect(_board_card(page, 14)).to_contain_text("Starting…")
    expect(board.get_by_role("status")).to_have_text("Starting #14")
    expect(
        board.get_by_role("button", name="Actions for #14", exact=True)
    ).to_have_attribute("aria-disabled", "true")
    if viewport == "phone":
        # Started from the menu, the focus stays on its menu button.
        expect(
            board.get_by_role("button", name="Actions for #14", exact=True)
        ).to_be_focused()
    _board_column(page, "Queued")
    capture(page, "devflow-board-starting")

    # A read of the board in the meantime, which still shows it in Backlog,
    # leaves it where it was put.
    with page.expect_response(
        lambda answer: answer.url.endswith(f"/devflow/api/projects/{project}/board")
    ):
        page.evaluate("window.dispatchEvent(new Event('focus'))")
    expect(queued).to_contain_text("#14")
    expect(_board_card(page, 14)).to_contain_text("Starting…")

    # A second try does nothing and shows no error: its menu does not open,
    # its button disabled, and on desktop it is not dragged back.
    board.get_by_role("button", name="Actions for #14", exact=True).focus()
    page.keyboard.press("Enter")
    expect(page.get_by_role("menu", name="Actions for #14")).to_have_count(0)
    if viewport != "phone":
        _board_card(page, 14).get_by_role(
            "link", name="Search on the Projects tab"
        ).hover()
        page.mouse.down()
        box = backlog.bounding_box()
        assert box is not None
        page.mouse.move(box["x"] + box["width"] / 2, box["y"] + 40, steps=8)
        page.mouse.up()
        expect(queued).to_contain_text("#14")
    assert len(held) == 1
    assert len(posted) == 1, posted
    expect(board.get_by_role("alert")).to_have_count(0)

    # Let through, the label is put on once, the board read again shows it
    # queued, and "Starting…" is gone without the card ever going back.
    held[0].continue_()
    expect(_board_card(page, 14)).not_to_contain_text("Starting…")
    expect(queued).to_contain_text("#14")
    expect(backlog).not_to_contain_text("#14")
    expect(board.get_by_role("alert")).to_have_count(0)
    labels = [
        (write["number"], write["label"], write["by"])
        for write in _writes(page)
        if write["kind"] == "label_added"
    ]
    assert labels == [(14, "devflow", "octo-owner")], labels


def test_board_marks_a_step_done_while_github_is_slow(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # The board's world, with a step of mine that nothing blocks.
    world = _board_world()
    add_issue(world, 91, "Change the branch protection", labels=["owner-task"])
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # Closing #91 is held until the test lets it through, as an answer that
    # takes as long as GitHub likes; every post on the board is counted.
    held: list[Route] = []

    def hold(route: Route) -> None:
        held.append(route)

    page.route(f"**/devflow/api/projects/{project}/board/91/done", hold)
    posted = []
    page.on(
        "request",
        lambda request: (
            posted.append(request.url)
            if request.method == "POST" and "/board/" in request.url
            else None
        ),
    )
    page.reload()
    board = page.get_by_role("region", name="Board", exact=True)
    step = _board_card(page, 91)
    _board_column(page, "Needs you")
    done = step.get_by_role("button", name="Mark as done #91", exact=True)
    expect(done).to_be_visible()
    page.evaluate("document.fonts.ready.then(() => null)")

    # Pressed, while the answer is held: "Closing…" on its line and on the
    # button, which cannot be pressed, and said to a screen reader.
    done.click()
    busy = step.locator("button[aria-busy='true']")
    expect(busy).to_have_text("Closing…")
    expect(busy).to_have_attribute("aria-disabled", "true")
    expect(step.locator("p").first).to_have_text("Closing…")
    expect(board.get_by_role("status")).to_have_text("Closing #91")
    expect(
        board.get_by_role("button", name="Actions for #91", exact=True)
    ).to_have_attribute("aria-disabled", "true")
    # It has not moved: only a read moves it.
    expect(_board_cell(page, "On their own", "Needs you")).to_contain_text("#91")
    for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
        check(page)
    capture(page, "devflow-board-closing")

    # A second press does nothing and shows no error. Playwright counts
    # aria-disabled as disabled, so the press is forced.
    busy.click(force=True)
    assert len(held) == 1
    assert len(posted) == 1, posted
    expect(board.get_by_role("alert")).to_have_count(0)

    # Let through, the issue is closed once, as me, and the board read again
    # shows it in Done, with the toast.
    held[0].continue_()
    expect(_board_cell(page, "On their own", "Done")).to_contain_text("#91")
    expect(page.get_by_role("status").filter(has_text="#91 is done")).to_be_visible()
    expect(board.get_by_role("alert")).to_have_count(0)
    closed = [
        (write["number"], write["by"])
        for write in _writes(page)
        if write["kind"] == "issue_closed"
    ]
    assert closed == [(91, "octo-owner")], closed


def test_board_shows_done_and_merge_as_buttons(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A card waiting for my merge, and beside it a step of mine.
    project, _ = _built_card(page, base_url, devflow_world)
    staged = page.request.get("/devflow/api/fake/world").json()
    add_issue(staged, 91, "Change the branch protection", labels=["owner-task"])
    devflow_world(staged)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    page.goto(f"/devflow/projects/{project}")
    _board_column(page, "Needs you")
    needs_you = _board_cell(page, "On their own", "Needs you")
    expect(needs_you).to_contain_text(f"#{CARD}")
    expect(needs_you).to_contain_text("#91")
    card = _board_card(page, CARD)
    step = _board_card(page, 91)
    merge = card.get_by_role("button", name=f"Merge #{CARD}", exact=True)
    done = step.get_by_role("button", name="Mark as done #91", exact=True)
    # Buttons at both sizes, each beside Open, Merge the page's one primary.
    for button in (
        merge,
        done,
        card.get_by_role("button", name=f"Open #{CARD}", exact=True),
        step.get_by_role("button", name="Open #91", exact=True),
    ):
        expect(button).to_be_visible()
    assert "primary" in (merge.get_attribute("class") or "")
    assert "primary" not in (done.get_attribute("class") or "")
    # Within the card, whose column it wraps in.
    for item, button in ((card, merge), (step, done)):
        box = item.bounding_box()
        inner = button.bounding_box()
        assert box is not None and inner is not None
        assert inner["x"] >= box["x"] and (
            inner["x"] + inner["width"] <= box["x"] + box["width"] + 0.5
        ), (box, inner)
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-board-needs-you")


def test_board_on_the_phone(page: Page, invite_code: str, base_url: str, devflow_world):
    page.set_viewport_size(VIEWPORTS["phone"])
    register_and_log_in(page, invite_code, base_url)
    # The board's world, with a step of mine that nothing blocks.
    world = _board_world()
    add_issue(world, 91, "Change the branch protection", labels=["owner-task"])
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    # One column at a time: the tabs, each with its count, in place of the
    # header row; Needs you chosen first, as it holds my step.
    board = page.get_by_role("region", name="Board", exact=True)
    tabs = board.get_by_role("tablist", name="Columns")
    expect(tabs.get_by_role("tab")).to_have_text(
        ["Backlog 3", "Queued 2", "In progress 0", "Needs you 1", "Done 0"]
    )
    expect(board.get_by_role("list", name="Columns")).to_be_hidden()
    needs_you = tabs.get_by_role("tab", name=re.compile(r"^Needs you \d+$"))
    expect(needs_you).to_have_attribute("aria-selected", "true")
    step = _board_card(page, 91)
    expect(step).to_be_visible()
    expect(_board_card(page, 12)).to_be_hidden()
    # The feature with nothing there folds to one line.
    expect(
        board.get_by_text("Features and their cards has nothing here", exact=True)
    ).to_be_visible()

    # Choosing Queued shows the queued cards, and not my step.
    _board_column(page, "Queued")
    expect(_board_card(page, 12)).to_be_visible()
    expect(_board_card(page, 13)).to_be_visible()
    expect(step).to_be_hidden()
    assert_nothing_scrolls_sideways(page)

    # Back in Needs you, my step has Done beside Open, each 44px high at
    # least; Done closes it, as the menu's does.
    _board_column(page, "Needs you")
    done = step.get_by_role("button", name="Mark as done #91", exact=True)
    opened = step.get_by_role("button", name="Open #91", exact=True)
    expect(done).to_be_visible()
    expect(opened).to_be_visible()
    for button in (done, opened):
        assert button.bounding_box()["height"] >= 44, button.bounding_box()
    done.click()
    expect(needs_you).to_have_text("Needs you 0")
    expect(_board_cell(page, "On their own", "Done")).to_contain_text("#91")
    closed = [
        (write["number"], write["by"], write.get("purpose"))
        for write in _writes(page)
        if write["kind"] == "issue_closed"
    ]
    assert closed == [(91, "octo-owner", None)], closed


def test_board_folds_a_cell_to_ten_cards(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # The board's world, with twelve issues on their own not started.
    world = _board_world()
    for number in range(101, 113):
        add_issue(world, number, f"Issue to sort {number}")
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    # Backlog on their own holds the twelve: its first ten show, then a button
    # for the other two. The count is every Backlog card, #41, #42 and the whole
    # of feature #40 with them.
    _board_column(page, "Backlog")
    backlog = _board_cell(page, "On their own", "Backlog")
    cards = backlog.get_by_role("listitem")
    expect(cards).to_have_count(10)
    expect(cards.first).to_contain_text("#101")
    expect(cards.last).to_contain_text("#110")
    more = backlog.get_by_role(
        "button", name="Show 2 more in Backlog, On their own", exact=True
    )
    expect(more).to_have_attribute("aria-expanded", "false")
    count = re.compile(r"^Backlog ?15$")
    board = page.get_by_role("region", name="Board", exact=True)
    counted = (
        board.get_by_role("tab", name=count)
        if viewport == "phone"
        else board.get_by_role("list", name="Columns")
        .get_by_role("listitem")
        .filter(has_text=count)
    )
    expect(counted).to_have_count(1)

    # Opened, every card shows, and the button folds them again, keeping the
    # focus and staying in view.
    more.click()
    expect(cards).to_have_count(12)
    less = backlog.get_by_role(
        "button", name="Show less in Backlog, On their own", exact=True
    )
    expect(less).to_have_attribute("aria-expanded", "true")
    expect(counted).to_have_count(1)
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-board-unfolded")
    less.click()
    expect(cards).to_have_count(10)
    expect(cards.last).to_contain_text("#110")
    expect(more).to_be_focused()
    expect(more).to_be_in_viewport()


def test_board_merges_a_card_from_its_menu(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world)
    pull = _opened(page)

    page.goto(f"/devflow/projects/{project}")
    expect(_board_cell(page, "On their own", "Needs you")).to_contain_text(f"#{CARD}")
    _board_menu(page, CARD).get_by_role("menuitem", name="Merge", exact=True).click()
    # The confirmation "Needs you" has: the pull request and its base,
    # the commit, and the decision merging confirms.
    dialog = page.get_by_role("dialog", name=f"Merge #{pull['number']} into main?")
    expect(dialog).to_contain_text(CARD_TITLE)
    expect(dialog).to_contain_text(ran["head_commit"][:7])
    expect(dialog).to_contain_text("This confirms 1 decision the agent made.")
    dialog.get_by_role("button", name="Merge").click()

    # Merged as "Needs you" merges it: as the owner, naming the commit
    # shown, never as the app; and the card is done.
    expect(_board_cell(page, "On their own", "Done")).to_contain_text(f"#{CARD}")
    expect(_board_card(page, CARD)).to_contain_text("Merged ·")
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert len(merges) == 1, merges
    assert merges[0]["by"] == "octo-owner"
    assert merges[0]["commit"] == ran["head_commit"]
    assert "purpose" not in merges[0]


def _entries(page: Page):
    """The entries of a card's timeline, How it got here, oldest first, its
    own and none nested in them."""
    return page.get_by_role("list", name="How it got here").locator(":scope > li")


def _line(entry: Locator) -> Locator:
    """A line of a card's timeline with its details opened in place, if they
    are closed: its facts, its check, its log and what else it holds."""
    details = entry.locator("details").first
    if details.get_attribute("open") is None:
        details.locator("summary").first.click()
    return entry


def test_a_card_page_tells_its_story(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    read_once = {
        "blocking": True,
        "file": "web/src/list.tsx",
        "line": 42,
        "what": "The empty state is read once",
        "why": "A list emptied later shows nothing",
    }
    # A build, a review asking for changes, a fix, and a review approving it.
    project, ran = _built_card(
        page, base_url, devflow_world, verdict=_verdict("changes", [read_once])
    )
    fixed = _fake_fix(page, base_url, project, _fix_report())
    # CI passed on it, and the project waits for me, so the approved card is mine.
    _waits_for_me(page, base_url, project, "always")
    _stage_ci(page, devflow_world, fixed["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    pull = _opened(page)

    # From the project's cards list to the card's page.
    page.goto(f"/devflow/projects/{project}")
    _board_card(page, CARD).get_by_role("link", name=CARD_TITLE).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/cards/{CARD}")
    expect(_path(page).get_by_role("link", name="Projects", exact=True)).to_be_visible()

    # The header: its path, a card on its own, the title and its links.
    expect(page.get_by_role("heading", name=CARD_TITLE, level=1)).to_be_visible()
    expect(_path(page).get_by_role("listitem")).to_have_text(
        ["Projects", f"/{NAME}", f"/Card #{CARD}"]
    )
    expect(page.get_by_role("link", name=f"Issue #{CARD}")).to_have_attribute(
        "href", f"https://github.com/{OWNER}/{NAME}/issues/{CARD}"
    )
    expect(
        page.get_by_role("link", name=f"Pull request #{pull['number']}")
    ).to_have_attribute("href", pull["url"])

    # What the agent did, the fix's report, before how it got here.
    did = page.get_by_role("article", name="What the agent did")
    expect(did).to_contain_text(
        "Read the empty state on every change, with a test that empties the list."
    )
    expect(did.get_by_role("list", name="Decisions")).to_contain_text("For you")

    # How it got here: the reading, then the build, the review asking for
    # changes, the fix and the approval, oldest first, ending in now.
    entries = _entries(page)
    expect(entries.locator("h3")).to_have_text(
        [
            "Reading",
            "Build",
            f"Review of {ran['head_commit'][:7]}",
            "Fix, round 1 of 3",
            f"Review of {fixed['head_commit'][:7]}",
            "Now",
        ]
    )
    build = _line(entries.nth(1))
    expect(build).to_contain_text("devflow-fake-worker")
    # Tokens by the one definition, 41 + 6,113, with cache reads beside them.
    expect(build).to_contain_text("6,154 tokens · 0 cache reads")
    expect(build).to_contain_text("logged in with oauth_token")
    # The check passed, in words; its exit code is under Technical details.
    expect(build).to_contain_text(f"Check passed on {ran['head_commit'][:7]}")
    expect(build.get_by_text("Tests: 12 passed")).to_be_hidden()
    build.get_by_role("button", name="Show output").click()
    expect(build.get_by_text("Tests: 12 passed")).to_be_visible()
    expect(_line(entries.nth(2)).get_by_role("list", name="Findings")).to_contain_text(
        "Blocking web/src/list.tsx:42 The empty state is read once"
    )
    expect(
        _line(entries.nth(3)).get_by_role("list", name="The developer's replies")
    ).to_contain_text("Fixed: it is read on every change")
    expect(entries.nth(4)).to_contain_text("Approved")
    expect(entries.nth(5)).to_contain_text("Needs you")

    # At a glance, under Technical details: the check and the review of the
    # head, and one round used.
    glance = _technical(page).get_by_role("article", name="At a glance")
    expect(glance).to_contain_text("Approved")
    expect(glance).to_contain_text("exit 0")
    expect(glance.get_by_role("img", name="Fix rounds: 1 of 3 used")).to_be_visible()

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-waiting")

    # What is asked of me comes first, with the actions of its item, and no
    # banner sends me to Needs you.
    asked = page.get_by_role("article", name="What is asked of you")
    expect(asked).to_contain_text(
        "It passed its check and its review, and waits for you."
    )
    expect(asked.get_by_role("button", name="Merge")).to_be_enabled()
    expect(asked.get_by_role("button", name="Send back")).to_be_enabled()
    expect(page.get_by_role("link", name="Decide in Needs you")).to_have_count(0)


def test_a_cards_run_has_its_log(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """After the fake worker's run, the card's page opens that run's log with
    the lines the fake posted, the view of "Running now", not live. See "A
    card's page" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project, _ = _built_card(page, base_url, devflow_world, review=False)

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    build = _entries(page).filter(has=page.locator("h3", has_text="Build"))
    expect(build).to_have_count(1)
    expect(build.get_by_role("log")).to_have_count(0)
    log_button = _line(build).get_by_role("button", name="Log", exact=True)
    expect(log_button).to_have_attribute("aria-expanded", "false")
    log_button.click()

    log = build.get_by_role("log", name="Log of Build")
    expect(log.get_by_text(f"Cloning {OWNER}/{NAME} at main")).to_be_visible()
    expect(log.get_by_text("Reading the card and the code it touches.")).to_be_visible()
    # A tool's name in bold, as on Running now.
    expect(log.locator("strong", has_text="Read")).to_be_visible()
    expect(log.get_by_role("listitem")).to_have_count(3)
    # Three lines are the whole log, so there is nothing more to read.
    expect(build.get_by_role("button", name="Show more")).to_have_count(0)
    expect(build.get_by_role("button", name="Hide log")).to_be_visible()

    _looks_right(page)
    capture(page, "devflow-card-run-log")

    # Hide log closes it again.
    build.get_by_role("button", name="Hide log").click()
    expect(build.get_by_role("log")).to_have_count(0)


def test_a_check_on_its_own_recipe_links_its_trials_log(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A card whose build changes .devflow/ is checked by a trial of its head,
    on a worker built from its own recipe, and that check is killed: the
    card's page names the trial's run with its exit code and last lines, and
    opens that run's whole log, read as any run's. See "A card that changes
    `.devflow/`" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    built = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {"num_turns": 23},
                "duration_ms": 184213,
                "stderr": "",
            },
            "changes": {
                ".devflow/Dockerfile": (
                    RECIPE + b"RUN apt-get install -y redis\n"
                ).decode()
            },
        },
        headers={"Origin": base_url},
    )
    assert built.status == 200, built.text()
    head = built.json()["head_commit"]
    # The trial's worker reads the check from the head's own project file.
    staged = page.request.get("/devflow/api/fake/world").json()
    add_file(
        staged,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch=head,
    )
    devflow_world(staged)

    # The trial's check is killed.
    output = "> npm ci && npm test\nRUN  src/list.test.tsx\nKilled"
    tried = _fake_trial(
        page,
        base_url,
        project,
        for_check=True,
        result={
            "outcome": "succeeded",
            "report": None,
            "failure": None,
            "check": {"exit_code": 137, "output": output},
            "auth_method": None,
            "usage": {},
            "duration_ms": 61000,
            "stderr": "",
        },
    )
    assert tried["kind"] == "check" and tried["head_commit"] == head
    trial_run = tried["job_id"]

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    build = _entries(page).filter(has=page.locator("h3", has_text="Build"))
    expect(build).to_have_count(1)
    line = _line(build)
    expect(line.get_by_text("Checked on its own recipe", exact=False)).to_be_visible()
    expect(
        line.get_by_text(f"Its trial, run {trial_run[:8]}, exited with 137.")
    ).to_be_visible()
    line.get_by_role("button", name="Show output").click()
    expect(line.get_by_text("Killed", exact=False).first).to_be_visible()
    line.get_by_role("button", name="The trial's log").click()
    log = build.get_by_role("log", name="Log of the trial")
    expect(log.get_by_text(f"at {head}, a trial of its recipe")).to_be_visible()
    expect(log.get_by_text("The check exited with 137.")).to_be_visible()

    _looks_right(page)
    capture(page, "card-own-recipe-check")


def test_the_card_page_shows_which_pages_the_agent_looked_at(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    # The developer looks at its own pages before it reports, and says which in
    # the report's `looked`: the card's page marks the one it did not look at,
    # and so does the pull request's body. See "Screenshots" in
    # devflow/README.md.
    register_and_log_in(page, invite_code, base_url)
    report = _report()
    report["pages"] = [
        {"path": "/habits", "why": "The empty state shows there", "looked": True},
        {"path": "/settings", "why": "The toggle moved", "looked": False},
    ]
    project, _ = _built_card(page, base_url, devflow_world, report=report)

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    pages = (
        _technical(page)
        .get_by_role("article", name="Tasks and tests")
        .get_by_role("list", name="Pages")
        .get_by_role("listitem")
    )
    expect(pages).to_have_count(2)
    expect(pages.first).to_contain_text("/habits")
    expect(pages.first).to_contain_text("Looked at")
    expect(pages.first).not_to_contain_text("did not look")
    expect(pages.nth(1)).to_contain_text("/settings")
    expect(pages.nth(1)).to_contain_text("The agent did not look at this page")

    # The pull request's body marks it too.
    body = _opened(page)["body"]
    assert "- `/habits`: The empty state shows there.\n" in body, body
    assert (
        "- `/settings`: The toggle moved. **The agent did not look at this page.**"
        in body
    ), body

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-looked")


def test_a_built_card_is_reviewed(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world, review=False)
    commit = ran["head_commit"]
    pull = _opened(page)

    # Its pull request opened, so the card goes through Reviewing, the reviewer
    # reading it next.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Reviewing", exact=True).first).to_be_visible()
    expect(
        page.get_by_text("Its pull request is open; the reviewer reads it next").first
    ).to_be_visible()

    # The fake worker reviews it: changes, with two findings.
    reviewed = _fake_review(
        page,
        base_url,
        project,
        _verdict(
            "changes",
            [
                {
                    "blocking": True,
                    "file": "web/src/list.tsx",
                    "line": 42,
                    "what": "The empty state is read once",
                    "why": "A list emptied later shows nothing",
                },
                {
                    "blocking": False,
                    "file": "web/src/list.css",
                    "line": 3,
                    "what": "A colour by hand",
                    "why": "The tokens hold it",
                },
            ],
        ),
    )
    assert reviewed["head_commit"] == commit

    # The card's page shows the verdict for its commit, the findings and the
    # reviewer's view of the owner's decision; the changes send the card to its
    # first fix round.
    page.reload()
    expect(page.get_by_text("Fixing", exact=True).first).to_be_visible()
    expect(
        page.get_by_text(
            "Round 1 of 3: the reviewer asked for changes; a fix runs next"
        ).first
    ).to_be_visible()
    reviews = _entries(page).filter(
        has=page.get_by_role("heading", name=f"Review of {commit[:7]}")
    )
    expect(reviews).to_have_count(1)
    expect(reviews.get_by_text("Changes asked for")).to_be_visible()
    _line(reviews)
    expect(reviews).to_contain_text("for the pull request's head")
    expect(reviews).to_contain_text(
        "The empty state shows on an empty list only after a reload."
    )
    findings = reviews.get_by_role("list", name="Findings").get_by_role("listitem")
    expect(findings).to_have_count(2)
    expect(findings.first).to_contain_text(
        "Blocking web/src/list.tsx:42 The empty state is read once"
    )
    expect(findings.first).to_contain_text("A list emptied later shows nothing")
    expect(findings.nth(1)).to_contain_text("Not blocking web/src/list.css:3")
    expect(reviews.get_by_role("list", name="For the owner")).to_contain_text(
        "Agreed: the lists share one component."
    )
    expect(_entries(page).locator("h3")).to_have_text(
        ["Reading", "Build", f"Review of {commit[:7]}", "Now"]
    )

    # The pull request in the fake world has the review's comment, by the app.
    conversation = [
        each
        for each in repository(page.request.get("/devflow/api/fake/world").json())[
            "conversations"
        ]
        if each["number"] == pull["number"]
    ]
    assert len(conversation) == 1, conversation
    comments = conversation[0]["comments"]
    assert len(comments) == 1, comments
    assert comments[0]["author"] == APP_LOGIN
    assert comments[0]["body"].startswith(f"Review of {commit[:7]}: changes\n")
    assert (
        "- **Blocking.** `web/src/list.tsx:42` The empty state is read once."
        in comments[0]["body"]
    )

    # It is not on Needs you while it is fixed.
    page.goto("/devflow")
    expect(_waiting_row(page)).to_have_count(0)

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(_entries(page).nth(2)).to_contain_text("Changes asked for")
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-review")


def test_a_cards_pictures_are_on_its_page_and_the_list(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    sizes = {"habits-desktop": (640, 400), "habits-phone": (195, 422)}
    project, ran = _built_card(
        page,
        base_url,
        devflow_world,
        pictures={
            "habits-desktop": png(640, 400, (96, 140, 200)),
            "habits-phone": png(195, 422, (200, 150, 90)),
        },
    )
    head = ran["head_commit"]

    # The pull request's body embeds each at its address on pr-screenshots.
    body = _opened(page)["body"]
    for name in sizes:
        assert (
            f"![{name}](https://github.com/{OWNER}/{NAME}/blob/pr-screenshots/"
            f"devflow/{CARD}/{head[:7]}/{name}.png?raw=true)"
        ) in body

    def shown(shots) -> None:
        """The one pair, under its page's name, each thumbnail read from
        Dev flow as the PNG the worker took, at most 160px high."""
        expect(shots.get_by_role("listitem")).to_have_count(1)
        expect(shots.get_by_text("habits", exact=True)).to_be_visible()
        for name, (width, _) in sizes.items():
            thumbnail = shots.get_by_role("img", name=name)
            expect(thumbnail).to_be_visible()
            page.wait_for_function(
                "img => img.complete && img.naturalWidth > 0",
                arg=thumbnail.element_handle(),
            )
            assert thumbnail.evaluate("img => img.naturalWidth") == width
            assert thumbnail.bounding_box()["height"] <= 160

    # The card's page: its Screenshots, of the head commit, paired desktop and
    # phone.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    panel = page.get_by_role("article", name="Screenshots")
    expect(panel).to_contain_text(f"Taken by the worker of {head[:7]}")
    shown(panel.get_by_role("list", name="Screenshots"))
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-screenshots")

    # One opens large, at its natural size.
    panel.get_by_role("button", name="habits-desktop").click()
    dialog = page.get_by_role("dialog", name="habits-desktop")
    large = dialog.get_by_role("img", name="habits-desktop")
    expect(large).to_be_visible()
    box = large.bounding_box()
    assert (box["width"], box["height"]) == sizes["habits-desktop"]
    dialog.get_by_role("button", name="Close").click()
    expect(page.get_by_role("dialog")).to_have_count(0)

    # And its item on Needs you, the same pair.
    page.goto("/devflow")
    card = _waiting_card(page)
    shown(card.get_by_role("list", name="Screenshots"))
    assert _axe_violations(page) == []
    capture(page, "devflow-card-waiting-screenshots")


def test_a_cards_many_pictures_do_not_scroll_sideways(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    pictures = {}
    for index in range(5):
        pictures[f"part{index}-desktop"] = png(640, 400, (96, 140, 200))
        pictures[f"part{index}-phone"] = png(195, 422, (200, 150, 90))
    _built_card(page, base_url, devflow_world, pictures=pictures)

    page.goto("/devflow")

    card = _waiting_card(page)
    shots = card.get_by_role("list", name="Screenshots")
    expect(shots.get_by_role("listitem")).to_have_count(5)
    thumbnails = shots.get_by_role("img")
    expect(thumbnails).to_have_count(10)
    for thumbnail in thumbnails.all():
        page.wait_for_function(
            "img => img.complete && img.naturalWidth > 0",
            arg=thumbnail.element_handle(),
        )

    # They wrap onto further lines, each inside the item.
    item = card.bounding_box()
    boxes = [thumbnail.bounding_box() for thumbnail in thumbnails.all()]
    assert len({round(box["y"]) for box in boxes}) > 1, boxes
    for box in boxes:
        assert box["x"] >= item["x"] - 0.5, box
        assert box["x"] + box["width"] <= item["x"] + item["width"] + 0.5, box
    assert card.evaluate("e => e.scrollWidth <= e.clientWidth")
    assert_nothing_scrolls_sideways(page)
    capture(page, "devflow-item-screenshots-wrapped")


def _fix_report(to: str = "B1") -> dict:
    """A fix's report in its form, with a reply to `to`: B1, the review's one
    blocking finding, unless given, or C1 for a fix of my comment alone."""
    report = _report()
    report["summary"] = (
        "Read the empty state on every change, with a test that empties the list."
    )
    report["replies"] = [
        {
            "to": to,
            "answer": "Fixed: it is read on every change, and list.test.tsx empties it.",
        }
    ]
    return report


def _fake_fix(
    page: Page,
    base_url: str,
    project: str,
    report: dict,
    leave_no_commit=False,
    kind="fix",
) -> dict:
    """The fake worker takes the project's next job, a fix of the card on its
    branch, or of `kind`, and ends it with `report` and a passing check; with
    `leave_no_commit`, nothing is pushed. What it answered."""
    fixed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": report,
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 13 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 30, "output_tokens": 2104},
                    "num_turns": 14,
                },
                "duration_ms": 98000,
                "stderr": "",
            },
            "leave_no_commit": leave_no_commit,
        },
        headers={"Origin": base_url},
    )
    assert fixed.status == 200, fixed.text()
    assert fixed.json()["kind"] == kind, fixed.json()
    return fixed.json()


def test_i_send_a_card_back_with_a_comment(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world)
    pull = _opened(page)

    # From Needs you, Send back with a comment.
    page.goto("/devflow")
    card = _waiting_card(page)
    card.get_by_role("button", name="Send back").click()
    said = "Name it EmptyList, as the other lists are named."
    card.get_by_role("textbox", name="What should the developer change?").fill(said)
    card.get_by_role("button", name="Send", exact=True).click()
    expect(page.get_by_text(f"Sent back #{pull['number']}")).to_be_visible()
    expect(_waiting_row(page)).to_have_count(0)

    # Posted as the owner on the card's pull request, never as the app.
    mine = [
        write
        for write in _writes(page)
        if write["kind"] == "comment" and write["by"] == "octo-owner"
    ]
    assert len(mine) == 1, mine
    assert mine[0]["number"] == pull["number"]
    assert mine[0]["body"] == said
    assert "purpose" not in mine[0]

    # The read that followed took it: the card is being fixed for his comment,
    # which is not a review round.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Fixing", exact=True).first).to_be_visible()
    expect(
        page.get_by_text("You commented on its pull request; a fix runs next").first
    ).to_be_visible()

    # Its fix is the next job, on the card's branch, and leaves a new commit
    # that the reviewer reads next.
    fixed = _fake_fix(page, base_url, project, _fix_report(to="C1"))
    assert fixed["branch"] == ran["branch"]
    assert fixed["head_commit"] != ran["head_commit"]
    assert _staged_pull(page, pull["number"])["head_commit"] == fixed["head_commit"]
    page.reload()
    expect(page.get_by_text("Reviewing", exact=True).first).to_be_visible()


def test_a_round_shows_each_reply_under_its_finding(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    read_once = {
        "blocking": True,
        "file": "web/src/list.tsx",
        "line": 42,
        "what": "The empty state is read once",
        "why": "A list emptied later shows nothing",
    }
    by_hand = {
        "blocking": False,
        "file": "web/src/list.css",
        "line": 3,
        "what": "A colour by hand",
        "why": "The tokens hold it",
    }
    project, _ = _built_card(
        page,
        base_url,
        devflow_world,
        verdict=_verdict("changes", [read_once, by_hand]),
    )

    # Round 1's fix replies to B1, the blocking finding, and N1, the nit, by
    # their labels; the review of its commit asks for changes again.
    report = _fix_report()
    report["replies"].append(
        {"to": "N1", "answer": "Left: the tokens have no such colour yet."}
    )
    _fake_fix(page, base_url, project, report)
    _fake_review(page, base_url, project, _verdict("changes", [read_once]))

    # Each reply on the card's page: its label, the finding it names, and the
    # answer.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    one = _line(page.get_by_role("listitem", name="Fix, round 1 of 3"))
    replies = one.get_by_role("list", name="The developer's replies").get_by_role(
        "listitem"
    )
    expect(replies).to_have_count(2)
    expect(replies.nth(0).locator("code").first).to_have_text("B1")
    expect(replies.nth(0)).to_contain_text("B1 The empty state is read once")
    expect(replies.nth(0)).to_contain_text("Fixed: it is read on every change")
    expect(replies.nth(1).locator("code").first).to_have_text("N1")
    expect(replies.nth(1)).to_contain_text("N1 A colour by hand")
    expect(replies.nth(1)).to_contain_text("Left: the tokens have no such colour yet.")

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-rounds-labels")


def test_a_card_with_changes_is_fixed_and_reviewed_again(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    read_once = {
        "blocking": True,
        "file": "web/src/list.tsx",
        "line": 42,
        "what": "The empty state is read once",
        "why": "A list emptied later shows nothing",
    }
    project, ran = _built_card(
        page, base_url, devflow_world, verdict=_verdict("changes", [read_once])
    )

    # Round 1's fix, and a review of its commit that asks for changes again.
    first = _fake_fix(page, base_url, project, _fix_report())
    assert first["branch"] == ran["branch"]
    no_test = {
        "blocking": True,
        "file": "",
        "line": 0,
        "what": "No test empties the list after it was shown",
        "why": "The bug comes back unseen",
    }
    again = _fake_review(page, base_url, project, _verdict("changes", [no_test]))
    assert again["head_commit"] == first["head_commit"]

    # In round 2, the card's page shows round 1: the review that sent it back,
    # the developer's reply, and the review of the commit it left.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Fixing", exact=True).first).to_be_visible()
    expect(
        page.get_by_text(
            "Round 2 of 3: the reviewer asked for changes; a fix runs next"
        ).first
    ).to_be_visible()
    one = _line(page.get_by_role("listitem", name="Fix, round 1 of 3"))
    expect(one).to_contain_text(
        f"The review of {ran['head_commit'][:7]} asked for changes."
    )
    replies = one.get_by_role("list", name="The developer's replies")
    expect(replies).to_contain_text("B1")
    expect(replies).to_contain_text("Fixed: it is read on every change")
    expect(one).to_contain_text(
        f"It left {first['head_commit'][:7]}, and the review of it asked for changes."
    )
    # Oldest first: the reading, the build, its review, round 1, its review.
    expect(_entries(page).locator("h3")).to_have_text(
        [
            "Reading",
            "Build",
            f"Review of {ran['head_commit'][:7]}",
            "Fix, round 1 of 3",
            f"Review of {first['head_commit'][:7]}",
            "Now",
        ]
    )
    expect(_entries(page).nth(2)).to_contain_text(
        "for an older commit, so it does not count"
    )

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-fixing")

    # Round 2's fix, and a review that approves it: the card waits for the
    # owner, and its page shows both rounds.
    second = _fake_fix(page, base_url, project, _fix_report())
    # CI passed on it, and the project waits for me, so the approved card is mine.
    _waits_for_me(page, base_url, project, "always")
    _stage_ci(page, devflow_world, second["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    page.reload()
    expect(page.get_by_text("Needs you", exact=True).first).to_be_visible()
    expect(
        _entries(page).filter(
            has=page.get_by_role("heading", name=re.compile("^Fix, round"))
        )
    ).to_have_count(2)
    expect(page.get_by_role("listitem", name="Fix, round 2 of 3")).to_contain_text(
        f"It left {second['head_commit'][:7]}, and the review of it approved it."
    )

    # On Needs you, the approve on the commit the second fix left.
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_contain_text("Approved")
    expect(card).to_contain_text(f"on {second['head_commit'][:7]}")


def test_a_card_page_of_no_project_is_not_found(
    page: Page, invite_code: str, base_url: str
):
    register_and_log_in(page, invite_code, base_url)
    page.goto(f"/devflow/projects/{'0' * 8}-0000-7000-8000-{'0' * 12}/cards/1")
    expect(page.get_by_text("There is no such card")).to_be_visible()


# Stops: a card that cannot be made to work stops, is marked on its issue and shows under Stopped
# with why, and the owner's comment runs it again; a project whose runs keep failing outside their
# cards says it cannot run them. See "Stops" in devflow/README.md.

TURNS = "it reached the most turns, 200 turns"
TWICE = f"Failed twice in a row with no new commit: The run failed: {TURNS}"
LOGGED_OUT = "Claude Code is not logged in with the token"


def _failure(in_card: bool, reason: str) -> dict:
    """A run that failed, in the card or outside it, as a worker sends one."""
    return {
        "outcome": "failed",
        "report": None,
        "failure": {"reason": reason, "in_card": in_card},
        "check": None,
        "auth_method": "oauth_token",
        "usage": {},
        "duration_ms": 1000,
        "stderr": "",
    }


def _fake_run(
    page: Page, base_url: str, project: str, result: dict, leave_no_commit=False
) -> dict:
    """The fake worker takes the project's next job and ends it with `result`;
    with `leave_no_commit`, nothing is pushed. What it answered."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": result,
            "leave_no_commit": leave_no_commit,
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    return ran.json()


def _stopped_region(page: Page):
    """The rows of the list whose word is Stopped."""
    return _queue(page).locator("li").filter(has_text=re.compile(r"Stopped$"))


def test_a_stopped_card_tells_me_why_and_i_run_it_again(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    # The fake worker fails twice in the card, with nothing pushed between,
    # Claude Code's error output the last lines of each.
    failed = _failure(True, TURNS)
    failed["stderr"] = "Starting Claude Code\nError: Reached max turns (200)"
    for _ in range(2):
        _fake_run(page, base_url, project, failed, leave_no_commit=True)

    # The app marked it on its issue: the attention label and one comment.
    world = repository(page.request.get("/devflow/api/fake/world").json())
    issue = next(each for each in world["issues"] if each["number"] == CARD)
    assert "devflow-attention" in issue["labels"]
    said = [
        comment
        for conversation in world["conversations"]
        if conversation["number"] == CARD
        for comment in conversation["comments"]
        if comment["author"] == APP_LOGIN
    ]
    assert len(said) == 1, said
    assert said[0]["body"].startswith(f"Dev flow stopped this card: {TWICE}.")
    assert "Comment here to run it again." in said[0]["body"]

    # "Needs you" shows it under Stopped, with why, and no Merge.
    page.goto("/devflow")
    stopped = _item(page, CARD_TITLE)
    expect(stopped).to_be_visible()
    expect(stopped.get_by_text("Stopped", exact=True)).to_be_visible()
    expect(stopped).to_contain_text(f"{OWNER}/{NAME}")
    expect(stopped).to_contain_text(TWICE)
    expect(stopped.get_by_role("button", name="Merge")).to_have_count(0)
    expect(stopped.get_by_role("link", name="Open on GitHub")).to_have_attribute(
        "href", f"https://github.com/{OWNER}/{NAME}/issues/{CARD}"
    )
    expect_page_count(page, "/devflow", "Needs you", 1)

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-inbox-stopped")

    # On its item, the hint is what runs it again: Run again waits for it.
    again = stopped.get_by_role("button", name="Run again")
    expect(again).to_be_disabled()
    expect(stopped).to_contain_text("Run again waits for a hint")
    stopped.get_by_label("A hint for the agent, if you have one").fill(
        "Leave the sorting out and try again."
    )
    again.click()
    expect(page.get_by_text(f"Commented on #{CARD}; it runs again")).to_be_visible()
    expect(_stopped_region(page)).to_have_count(0)
    cards = page.request.get(f"/devflow/api/projects/{project}/cards").json()["cards"]
    assert [card["state"] for card in cards if card["number"] == CARD] == ["queued"]
    world = repository(page.request.get("/devflow/api/fake/world").json())
    assert any(
        comment["author"] == OWNER_LOGIN
        and comment["body"] == "Leave the sorting out and try again."
        for conversation in world["conversations"]
        if conversation["number"] == CARD
        for comment in conversation["comments"]
    )


def _tell_now(page: Page, base_url: str) -> None:
    """Dev flow's loop that tells the owner looks at this account now, as it
    does every 30 seconds, with the fake mode's address for it."""
    looked = page.request.post("/devflow/api/fake/look", headers={"Origin": base_url})
    assert looked.status == 204, looked.text()


def test_i_am_told_when_a_card_stops(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    """A card that stops is told to the owner a minute later, in the list at
    /notifications, and a press there opens that card's item under Needs you.
    See "Telling the owner" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    # The first look at the account, before anything stopped: what waited then
    # is recorded as told without telling it.
    _tell_now(page, base_url)

    # The fake world stops the card: it fails twice with nothing pushed.
    failed = _failure(True, TURNS)
    for _ in range(2):
        _fake_run(page, base_url, project, failed, leave_no_commit=True)

    # Seen, it is told once it has waited a minute, which the test does not
    # wait for: what the loop saw is made two minutes older.
    _tell_now(page, base_url)
    aged = page.request.post(
        "/devflow/api/fake/told-age", data={"minutes": 2}, headers={"Origin": base_url}
    )
    assert aged.status == 204, aged.text()
    _tell_now(page, base_url)

    title = f"Card stopped: {CARD_TITLE}"
    told = None
    for _ in range(60):
        answer = page.request.get("/notifications/api/notifications")
        assert answer.status == 200, answer.text()
        told = next(
            (each for each in answer.json()["notifications"] if each["title"] == title),
            None,
        )
        if told is not None:
            break
        page.wait_for_timeout(250)
    assert told is not None, "the stopped card was never told"
    assert told["path"] == f"/devflow?item=card/{project}/{CARD}"
    assert told["source_name"] == "Dev flow"
    assert told["group_name"] == "Something stopped"

    # In the list, with the project and why, and a press opens its item.
    page.goto("/notifications")
    row = page.get_by_role("main").get_by_role(
        "link", name=re.compile(f"^{re.escape(title)}")
    )
    expect(row).to_contain_text(f"{NAME} · {TWICE}")
    row.click()
    expect(page).to_have_url(f"{base_url}/devflow?item=card/{project}/{CARD}")
    stopped = page.get_by_role("article", name=CARD_TITLE)
    expect(stopped).to_be_visible()
    expect(stopped).to_contain_text(TWICE)

    # Looked at again, it is not told twice.
    _tell_now(page, base_url)
    again = page.request.get("/notifications/api/notifications").json()
    assert [each["title"] for each in again["notifications"]].count(title) == 1


def test_a_stopped_card_is_run_again_from_its_page(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A card Dev flow stopped says on its own page why it stopped and what
    was tried, and runs again from there with my hint, posted as my comment
    on its issue. See "A card's page" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    failed = _failure(True, TURNS)
    failed["stderr"] = "Starting Claude Code\nError: Reached max turns (200)"
    for _ in range(2):
        _fake_run(page, base_url, project, failed, leave_no_commit=True)

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    # Why it stopped comes first, in words, then what was tried, one row per
    # run, oldest first.
    first = page.locator("main article").first
    expect(first.get_by_role("heading", name="Why it stopped")).to_be_visible()
    expect(first).to_contain_text(TWICE)
    tried = first.get_by_role("list", name="What was tried").get_by_role("listitem")
    expect(tried).to_have_count(2)
    for row in (tried.nth(0), tried.nth(1)):
        expect(row).to_contain_text("Built it")
        expect(row).to_contain_text("Failed")
    # No banner sends me elsewhere; the error output is in its line's details.
    expect(page.get_by_role("link", name="Decide in Needs you")).to_have_count(0)
    expect(page.locator("[data-banner]")).to_have_count(0)
    builds = _entries(page).filter(has=page.locator("h3", has_text="Build"))
    expect(builds).to_have_count(2)
    expect(page.get_by_text("Error: Reached max turns (200)")).to_have_count(0)
    last = _line(builds.nth(1))
    last.get_by_role("button", name="Show Claude Code's error output").click()
    expect(last.get_by_text("Error: Reached max turns (200)")).to_be_visible()

    # Beside it, what now: the hint, and Run again, which waits for it.
    now = page.get_by_role("article", name="What now?")
    again = now.get_by_role("button", name="Run again")
    expect(again).to_be_disabled()
    expect(now).to_contain_text("Run again waits for a hint")
    expect(now.get_by_role("link", name="Open on GitHub")).to_have_attribute(
        "href", f"https://github.com/{OWNER}/{NAME}/issues/{CARD}"
    )
    expect(now.get_by_role("button", name=re.compile("^Drop"))).to_have_count(0)
    _looks_right(page)
    capture(page, "card-stopped")

    # Its item under Needs you draws the same actions, the one component.
    page.goto(f"/devflow?item=card/{project}/{CARD}")
    item = page.locator("main")
    expect(item.get_by_label("A hint for the agent, if you have one")).to_be_visible()
    expect(item.get_by_role("button", name="Run again")).to_be_disabled()
    expect(item).to_contain_text("Run again waits for a hint")
    _looks_right(page)
    capture(page, "needs-you-stopped-card")
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")

    now.get_by_label("A hint for the agent, if you have one").fill(
        "Read the list once, and leave the sorting out."
    )
    expect(again).to_be_enabled()
    again.click()
    expect(page.get_by_text(f"Commented on #{CARD}; it runs again")).to_be_visible()
    # The page is read again: the card is queued, and nothing is asked of me.
    expect(page.get_by_text("Queued", exact=True).first).to_be_visible()
    expect(page.get_by_role("article", name="What now?")).to_have_count(0)
    cards = page.request.get(f"/devflow/api/projects/{project}/cards").json()["cards"]
    assert [card["state"] for card in cards if card["number"] == CARD] == ["queued"]
    world = repository(page.request.get("/devflow/api/fake/world").json())
    assert any(
        comment["author"] == OWNER_LOGIN
        and comment["body"] == "Read the list once, and leave the sorting out."
        for conversation in world["conversations"]
        if conversation["number"] == CARD
        for comment in conversation["comments"]
    )
    expect_page_count(page, "/devflow", "Needs you", 0)


def test_a_stopped_card_is_dropped_from_its_page(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A card on its own that I stopped is dropped from its own page, with
    the confirmation its item has, and no hint, since nothing went wrong in
    it. See "Stops" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    _fake_run(page, base_url, project, _stopped_result())

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    now = page.get_by_role("article", name="What now?")
    expect(now.get_by_role("button", name="Run again")).to_be_enabled()
    expect(now.get_by_label("A hint for the agent, if you have one")).to_have_count(0)
    drop = now.get_by_role("button", name="Drop the card")
    expect(drop).to_be_enabled()

    # It asks first; cancelled, nothing is sent.
    drop.click()
    dialog = page.get_by_role("dialog", name=f"Drop #{CARD}?")
    expect(
        dialog.get_by_text("Dev flow takes its label off and leaves its branch.")
    ).to_be_visible()
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_have_count(0)
    cards = page.request.get(f"/devflow/api/projects/{project}/cards").json()["cards"]
    assert [card["state"] for card in cards if card["number"] == CARD] == ["stopped"]

    drop.click()
    dialog.get_by_role("button", name="Drop", exact=True).click()
    expect(page.get_by_text(f"Dropped #{CARD}")).to_be_visible()
    # Its label is off as me, and the page, read again, holds no action.
    world = repository(page.request.get("/devflow/api/fake/world").json())
    issue = next(each for each in world["issues"] if each["number"] == CARD)
    assert "devflow" not in issue["labels"], issue["labels"]
    expect(page.get_by_role("article", name="What now?")).to_have_count(0)
    cards = page.request.get(f"/devflow/api/projects/{project}/cards").json()["cards"]
    assert [card["state"] for card in cards if card["number"] == CARD] == ["ignored"]
    expect_page_count(page, "/devflow", "Needs you", 0)


def test_a_building_card_says_what_is_done_now(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A card under way starts with what is done to it now and since when,
    with its log one press away. See "A card's page" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert taken.json()["kind"] == "build", taken.json()

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    first = page.locator("main article").first
    expect(first.get_by_role("heading", name="What is done now")).to_be_visible()
    expect(first).to_contain_text(
        re.compile(r"Building since \d+ \w+ \d{4}, \d\d:\d\d\.")
    )
    expect(first.get_by_role("button", name="Show the log")).to_be_visible()
    expect(page.get_by_text("Technical details", exact=True)).to_be_visible()
    _looks_right(page)
    capture(page, "card-building")


# The fake worker's id, the same in every project, which holds a job it keeps
# running; FakeWorkerEndpoints.WorkerId.
FAKE_WORKER = "0190a8f0-0000-7000-8000-00000000fa4e"
ON_ITS_OWN = 70
ON_ITS_OWN_TITLE = "Sort the list by name"


def _stopped_result() -> dict:
    """What a worker sends for a run the owner stopped: nothing judged, no
    report, failure or check."""
    return {
        "outcome": "stopped",
        "report": None,
        "failure": None,
        "check": None,
        "auth_method": "oauth_token",
        "usage": {"usage": {"input_tokens": 12, "output_tokens": 34}},
        "duration_ms": 5000,
        "stderr": "",
    }


def _looks_right(page: Page) -> None:
    """The look checks every page is held to, and no accessibility
    violation, once the fonts are in."""
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []


def test_i_stop_and_run_again(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    """A run I stop leaves its card "Stopped by you" under Stopped, beside a
    feature whose review I stopped, with Run again and Drop in place of a
    comment; Run again queues the card where its run started, and releases
    the feature. See "Stops" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    # A feature whose whole review I stopped: its worker ended it stopped.
    project, _ = _published_feature(page, base_url, devflow_world)
    held = _fake_run(page, base_url, project, _stopped_result())
    assert (held["kind"], held["card"]) == ("feature_review", 60), held

    # A card on its own beside it, read as ready, whose build the fake worker
    # takes and keeps running.
    staged = page.request.get("/devflow/api/fake/world").json()
    add_issue(staged, ON_ITS_OWN, ON_ITS_OWN_TITLE, labels=["devflow"])
    devflow_world(staged)
    _read(page, base_url, project)
    _fake_read(page, base_url, project, [_ready(ON_ITS_OWN)])
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert (taken.json()["kind"], taken.json()["card"]) == ("build", ON_ITS_OWN)
    run = taken.json()["job_id"]

    # I stop it through the route; the worker's next post to the run's log is
    # answered stop, and it ends the run stopped.
    stop = page.request.post(
        f"/devflow/api/projects/{project}/runs/{run}/stop",
        headers={"Origin": base_url},
    )
    assert stop.status == 202, stop.text()
    key, _ = _slot_key(page, playwright, base_url, project)
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        posted = worker.post(
            f"/devflow/api/worker/jobs/{run}/log",
            data={"worker_id": FAKE_WORKER, "lines": []},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert posted.status == 200, posted.text()
        assert posted.json() == {"stop": True}
        ended = worker.post(
            f"/devflow/api/worker/jobs/{run}/result",
            data={
                **_stopped_result(),
                "worker_id": FAKE_WORKER,
                "branch": taken.json()["branch"],
                "head_commit": None,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert ended.status == 204, ended.text()
    finally:
        worker.dispose()

    # Both wait under Stopped, said to be mine, and nothing is marked on the
    # card's issue.
    page.goto("/devflow")
    expect_page_count(page, "/devflow", "Needs you", 3)
    stopped = _stopped_region(page)
    expect(
        stopped.get_by_role("link", name=re.compile("stopped by you", re.IGNORECASE))
    ).to_have_count(2)
    if viewport == "phone":
        # On a phone the queue is a screen of its own, and it lists both.
        _looks_right(page)
        capture(page, "devflow-stopped-by-you")
    feature = _item(page, "The feature's branch")
    expect(feature.get_by_text("Stopped by you", exact=True)).to_be_visible()
    expect(feature.get_by_text("You stopped its review")).to_be_visible()
    expect(feature.get_by_role("button", name="Run again")).to_be_visible()
    expect(feature.get_by_role("button", name="Drop")).to_have_count(0)
    page.goto("/devflow")
    card = _item(page, ON_ITS_OWN_TITLE)
    expect(card.get_by_text("Stopped by you", exact=True)).to_be_visible()
    expect(card.get_by_role("button", name="Run again")).to_be_visible()
    expect(card.get_by_role("button", name="Drop")).to_be_enabled()
    expect(card.get_by_role("button", name="Comment to run again")).to_have_count(0)
    expect(card.get_by_role("button", name="Merge")).to_have_count(0)
    world = repository(page.request.get("/devflow/api/fake/world").json())
    issue = next(each for each in world["issues"] if each["number"] == ON_ITS_OWN)
    assert "devflow-attention" not in issue["labels"]
    if viewport == "desktop":
        # The queue with both, and the card I stopped open beside it.
        _looks_right(page)
        capture(page, "devflow-stopped-by-you")
    else:
        _looks_right(page)

    # Drop asks first; cancelled, nothing is sent.
    card.get_by_role("button", name="Drop").click()
    dialog = page.get_by_role("dialog", name=f"Drop #{ON_ITS_OWN}?")
    expect(
        dialog.get_by_text("Dev flow takes its label off and leaves its branch.")
    ).to_be_visible()
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_have_count(0)

    # Run again queues the card where its build started.
    card.get_by_role("button", name="Run again").click()
    expect(page.get_by_text(f"Running #{ON_ITS_OWN} again")).to_be_visible()
    expect_page_count(page, "/devflow", "Needs you", 2)
    cards = page.request.get(f"/devflow/api/projects/{project}/cards").json()["cards"]
    assert [each["state"] for each in cards if each["number"] == ON_ITS_OWN] == [
        "queued"
    ]

    # And the feature, from its page, says so and is released too.
    page.goto(f"/devflow/projects/{project}/features/60")
    expect(
        page.get_by_text(
            "Stopped by you. None of its jobs is handed out until you run it again."
        )
    ).to_be_visible()
    page.get_by_role("button", name="Run again").click()
    expect(page.get_by_text("Running #60 again")).to_be_visible()
    expect(page.get_by_text("Stopped by you.")).to_have_count(0)


SHARING = 80
SHARING_TITLE = "Share a plan by link"
DECKS = 81
DECKS_TITLE = "Decks and cards, the pages"


def _running_panel(page: Page, number: int, title: str) -> Locator:
    return page.get_by_role("article", name=f"#{number} {title}")


def test_running_now_opens_and_closes_a_log(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    """Two busy workers are two panels on Running now, each with its log as
    it arrives; Stop now asks, the panel says it is stopping, and once the
    worker ends the run its card is "Stopped by you". See "The pages" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, SHARING, SHARING_TITLE, labels=["devflow"])
    add_issue(world, DECKS, DECKS_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    # Each card on its own is read by a reading of its own, the older first.
    assert _fake_read(page, base_url, project, [_ready(SHARING)])["card"] == SHARING
    assert _fake_read(page, base_url, project, [_ready(DECKS)])["card"] == DECKS

    # The fake worker takes the first card and keeps it running, its first
    # lines posted.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert (taken.json()["kind"], taken.json()["card"]) == ("build", SHARING)
    run = taken.json()["job_id"]

    # A second worker, on the fake's recipe and image, takes the other card
    # through the worker API, and posts a line and its tokens so far.
    key, _ = _slot_key(page, playwright, base_url)
    fake = next(
        each
        for each in page.request.get(f"/devflow/api/projects/{project}/workers").json()[
            "workers"
        ]
        if each["name"] == "devflow-fake-worker"
    )
    second = "0190a8f0-0000-7000-8000-0000000000f7"
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        hello = worker.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": second,
                "name": "platform-2",
                "recipe_version": fake["recipe_version"],
                "base_image": fake["base_image"],
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 204, hello.text()
        asked = worker.post(
            "/devflow/api/worker/jobs/next",
            data={"worker_id": second},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert asked.status == 200, asked.text()
        assert asked.json()["card"]["number"] == DECKS
        other = asked.json()["job_id"]

        def log(job: str, worker_id: str, lines: list[dict], usage=None) -> dict:
            body = {"worker_id": worker_id, "lines": lines}
            if usage is not None:
                body["usage"] = usage
            posted = worker.post(
                f"/devflow/api/worker/jobs/{job}/log",
                data=body,
                headers={"Authorization": f"Bearer {key}"},
            )
            assert posted.status == 200, posted.text()
            return posted.json()

        def line(seq: int, kind: str, text: str) -> dict:
            return {
                "seq": seq,
                "at": "2026-11-27T08:00:00Z",
                "kind": kind,
                "text": text,
            }

        log(
            other,
            second,
            [
                line(1, "system", "Cloning Adamniels/Personal-platform at main"),
                line(2, "text", "Reading the card and the diff, 14 files."),
                line(3, "tool", "Bash npm test"),
                line(4, "check", "Tests: 12 passed, 1 failed"),
            ],
            usage={
                "input_tokens": 1_000,
                "cache_creation_input_tokens": 20_000,
                "cache_read_input_tokens": 2_100_000,
                "output_tokens": 64_000,
            },
        )

        page.goto("/devflow/running")
        expect(page.get_by_role("heading", level=1)).to_have_text("Running now")
        expect_page_count(page, "/devflow/running", "Running now", 2)
        sharing = _running_panel(page, SHARING, SHARING_TITLE)
        decks = _running_panel(page, DECKS, DECKS_TITLE)
        # Each run says its card, its project, what is done to it and for how
        # long; its log and the technical parts are folded, closed.
        expect(sharing.get_by_text("Building")).to_be_visible()
        expect(sharing.get_by_text("Personal-platform", exact=True)).to_be_visible()
        expect(sharing.get_by_text(re.compile(r"^for \d"))).to_be_visible()
        expect(sharing.get_by_role("log")).to_have_count(0)
        expect(sharing.get_by_text("devflow-fake-worker")).to_have_count(0)
        expect(sharing.get_by_role("link", name="Open the card")).to_be_visible()
        _looks_right(page)
        capture(page, "running-now")

        # The worker, its id, the model and the tokens are under Technical
        # details.
        decks.get_by_role("button", name="Technical details").click()
        expect(decks.get_by_text("platform-2")).to_be_visible()
        expect(decks.get_by_text("85 k", exact=True)).to_be_visible()
        expect(decks.get_by_text("2.1 M", exact=True)).to_be_visible()

        # A log opened shows its lines, and a line the fake's run posts now
        # arrives while it is open.
        decks_log = decks.get_by_role("log", name=f"Log of #{DECKS}")
        decks.get_by_role("button", name="Show the log").click()
        expect(decks_log.get_by_text("Tests: 12 passed, 1 failed")).to_be_visible()
        sharing.get_by_role("button", name="Show the log").click()
        sharing_log = sharing.get_by_role("log", name=f"Log of #{SHARING}")
        expect(
            sharing_log.get_by_text("Reading the card and the code it touches.")
        ).to_be_visible()
        log(run, FAKE_WORKER, [line(4, "text", "Writing the failing test first.")])
        expect(
            sharing_log.get_by_text("Writing the failing test first.")
        ).to_be_visible()
        _looks_right(page)
        page.evaluate("window.scrollTo(0, 0)")
        capture(page, "running-now-log")

        # Closed again, the log goes; the other stays open.
        sharing.get_by_role("button", name="Hide the log").click()
        expect(sharing.get_by_role("log")).to_have_count(0)
        expect(decks_log).to_be_visible()

        # Stop now asks first; then the panel says it is stopping.
        sharing.get_by_role("button", name="Stop now").click()
        dialog = page.get_by_role("dialog", name="Stop this run?")
        expect(
            dialog.get_by_text(
                "What it did is kept on its branch, and it waits for you."
            )
        ).to_be_visible()
        dialog.get_by_role("button", name="Stop now").click()
        expect(sharing.get_by_text("Stopping…")).to_be_visible()

        # The worker's next post is answered stop, and it ends the run stopped.
        assert log(run, FAKE_WORKER, []) == {"stop": True}
        ended = worker.post(
            f"/devflow/api/worker/jobs/{run}/result",
            data={
                **_stopped_result(),
                "worker_id": FAKE_WORKER,
                "branch": taken.json()["branch"],
                "head_commit": None,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert ended.status == 204, ended.text()
    finally:
        worker.dispose()

    # Its panel goes, the other stays, and the card waits, stopped by me.
    expect(sharing).to_have_count(0)
    expect(decks).to_be_visible()
    expect_page_count(page, "/devflow/running", "Running now", 1)
    page.goto("/devflow")
    card = _item(page, SHARING_TITLE)
    expect(card.get_by_text("Stopped by you", exact=True)).to_be_visible()


BLOCKED = 90
BLOCKED_TITLE = "Revoke a shared link"
BUILDING = 91
BUILDING_TITLE = "Share a plan by link"
BUSY = 92
BUSY_TITLE = "Scheduling"
FODR = 1002
TICK = 1003


def _another_repository(
    world: dict, repository_id: int, name: str, number: int, title: str
) -> dict:
    """Adds a repository of the owner's to the world's installation, holding
    project.json and one card on its own, `number`, labelled. Returns it."""
    added = {
        "id": repository_id,
        "owner": OWNER,
        "name": name,
        "pull_requests": [],
        "conversations": [],
        "commits": [],
        "files": [
            {
                "path": ".devflow/project.json",
                "branch": "main",
                "content": base64.b64encode(
                    json.dumps(
                        {"version": 1, "check": CHECK, "start": "", "url": ""}
                    ).encode()
                ).decode("ascii"),
            }
        ],
        "issues": [
            {
                "number": number,
                "title": title,
                "author": "octo-owner",
                "labels": ["devflow"],
                "body": f"The card {title}.",
                "url": f"https://github.com/{OWNER}/{name}/issues/{number}",
                "created_at": "2026-11-15T09:30:00+00:00",
                "open": True,
                "blocked_by": [],
                "edits": [],
            }
        ],
    }
    world["installations"][0]["repositories"].append(added)
    return added


def _connect(page: Page, base_url: str, repository_id: int) -> str:
    """Connects a staged repository and reads it now, as the loop would.
    Answers the project's id."""
    connected = page.request.post(
        "/devflow/api/projects",
        data={"installation_id": INSTALLATION, "repository_id": repository_id},
        headers={"Origin": base_url},
    )
    assert connected.status == 201, connected.text()
    project = connected.json()["id"]
    _read(page, base_url, project)
    return project


def test_next_up_says_why(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """Under the panels of Running now, the cards that come next, each with
    why it is not running yet, linked to where that is acted on: a card
    blocked by the one being built, one next for the busy worker, one of a
    stopped project and one of a project with no worker. See "The pages" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, BLOCKED, BLOCKED_TITLE, labels=["devflow"], blocked_by=[BUILDING])
    add_issue(world, BUILDING, BUILDING_TITLE, labels=["devflow"])
    add_issue(world, BUSY, BUSY_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _another_repository(world, FODR, "fodr", 12, "Dark mode")
    _another_repository(world, TICK, "tick", 9, "Sync conflict on wake")
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    fodr = _connect(page, base_url, FODR)
    stopped = _connect(page, base_url, TICK)

    # tick stops: a push on its main that Dev flow did not make.
    staged = page.request.get("/devflow/api/fake/world").json()
    tick = next(
        each
        for each in staged["installations"][0]["repositories"]
        if each["id"] == TICK
    )
    tick["activity"] = [
        {
            "id": 1,
            "branch": "main",
            "before": "0" * 40,
            "after": LANDED,
            "at": LATER,
            "kind": "push",
            "actor": "mallory",
        }
    ]
    devflow_world(staged)
    _read(page, base_url, stopped)

    # Personal-platform's free cards are read, and the fake worker takes the
    # first and keeps it running, so the other waits for it.
    assert _fake_read(page, base_url, project, [_ready(BUILDING)])["card"] == BUILDING
    assert _fake_read(page, base_url, project, [_ready(BUSY)])["card"] == BUSY
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert (taken.json()["kind"], taken.json()["card"]) == ("build", BUILDING)

    page.goto("/devflow/running")
    expect(_running_panel(page, BUILDING, BUILDING_TITLE)).to_be_visible()
    next_up = page.get_by_role("article", name=re.compile("^Next up"))
    expect(next_up.get_by_role("heading", name="Next up 4")).to_be_visible()
    table = next_up.get_by_role("table", name="Next up")
    expect(table.get_by_role("link", name=re.compile(r"^#\d+ "))).to_have_count(4)

    # A card blocked by another says so, linked to the card it waits for.
    waits = table.get_by_role(
        "link", name=f"Waits for #{BUILDING}, which it depends on"
    )
    expect(waits).to_have_attribute(
        "href", f"/devflow/projects/{project}/cards/{BUILDING}"
    )
    expect(
        table.get_by_text("Next for devflow-fake-worker, after its current run").filter(
            visible=True
        )
    ).to_be_visible()
    expect(
        table.get_by_role("link", name="The project is stopped: resume it")
    ).to_have_attribute("href", f"/devflow/projects/{stopped}")
    # One of a project with no worker says so, with a link to its page.
    no_worker = table.get_by_role("link", name="No worker is running for fodr")
    expect(no_worker).to_have_attribute("href", f"/devflow/projects/{fodr}")
    if viewport == "desktop":
        expect(table.get_by_role("columnheader")).to_have_text(
            ["Card", "Project", "What it waits for"]
        )
    else:
        # On a phone a list: the card, its project, then what it waits for.
        expect(table.get_by_role("columnheader")).to_have_text(["Card"])
        expect(
            table.get_by_text("fodr", exact=True).filter(visible=True)
        ).to_be_visible()

    _looks_right(page)
    capture(page, "devflow-next-up")

    no_worker.click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{fodr}")
    expect(page.get_by_role("heading", name="fodr", exact=True)).to_be_visible()


def _thin(number: int, missing: list[str]) -> dict:
    """A card read as too thin to build, lacking `missing`."""
    return {
        "number": number,
        "outcome": "too_thin",
        "questions": [],
        "missing": missing,
    }


THIN = ["Which page shows the list", "What an empty list says"]


def test_a_thin_card_is_refused_and_read_again(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A card read as too thin is refused: marked on its issue, listed under
    Refused on "Needs you" with what is missing, and read again once I
    edit it. See "Reading a card" under "Jobs" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    _fake_read(page, base_url, project, [_thin(CARD, THIN)])

    # The app marked it on its issue: the attention label and one comment
    # listing what is missing.
    world = repository(page.request.get("/devflow/api/fake/world").json())
    issue = next(each for each in world["issues"] if each["number"] == CARD)
    assert "devflow-attention" in issue["labels"]
    said = [
        comment
        for conversation in world["conversations"]
        if conversation["number"] == CARD
        for comment in conversation["comments"]
        if comment["author"] == APP_LOGIN
    ]
    assert len(said) == 1, said
    assert said[0]["body"].startswith(
        "Dev flow read this card and will not build it as it is written"
    )
    assert "- Which page shows the list\n- What an empty list says\n" in said[0]["body"]

    # "Needs you" lists it under Refused, with what is missing and its
    # issue, and counts it.
    page.goto("/devflow")
    refused = _item(page, CARD_TITLE)
    expect(refused).to_be_visible()
    expect(refused).to_contain_text(f"{OWNER}/{NAME}")
    missing = refused.get_by_role("list", name="What is missing")
    expect(missing.get_by_role("listitem")).to_have_text(THIN)
    expect(refused.get_by_role("link", name="Open on GitHub")).to_have_attribute(
        "href", f"https://github.com/{OWNER}/{NAME}/issues/{CARD}"
    )
    expect(refused.get_by_role("button")).to_have_count(0)
    expect_page_count(page, "/devflow", "Needs you", 1)
    _look(page, "devflow-waiting-refused")

    # My edit of it on GitHub reads it again; read as ready, it is Queued, its
    # label comes off and it no longer waits for me.
    staged = page.request.get("/devflow/api/fake/world").json()
    issue = next(
        each for each in repository(staged)["issues"] if each["number"] == CARD
    )
    issue["body"] = 'Show "No habits yet" on the habits list when it is empty.'
    issue["edits"].append(edit("edit-1", OWNER_LOGIN, at=LATER))
    devflow_world(staged)
    _read(page, base_url, project)
    ran = _fake_read(page, base_url, project, [_ready(CARD)])
    assert ran["card"] == CARD
    cards = page.request.get(f"/devflow/api/projects/{project}/cards").json()["cards"]
    assert [card["state"] for card in cards if card["number"] == CARD] == ["queued"]
    world = repository(page.request.get("/devflow/api/fake/world").json())
    issue = next(each for each in world["issues"] if each["number"] == CARD)
    assert "devflow-attention" not in issue["labels"]
    page.goto("/devflow")
    expect(_queue(page).get_by_text("Too thin to build")).to_have_count(0)
    page.goto(f"/devflow/projects/{project}")
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text(CARD_TITLE)


def test_an_edited_card_is_read_again(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    """A card I edit after it was read, before it starts, is read again,
    alone, as it is now: it shows Reading while a worker reads it, then Queued,
    and its page shows both readings. See "Reading a card" under "Jobs" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    _fake_read(page, base_url, project, [_ready(CARD)])

    # I edit it on GitHub before anything is built from it.
    edited = 'Show "No habits yet" on the habits list when it is empty.'
    staged = page.request.get("/devflow/api/fake/world").json()
    issue = next(
        each for each in repository(staged)["issues"] if each["number"] == CARD
    )
    issue["body"] = edited
    issue["edits"].append(edit("edit-1", OWNER_LOGIN, at=LATER))
    devflow_world(staged)
    _read(page, base_url, project)

    # A worker asking for work is handed its reading again, of it alone, as it
    # is now, not its build.
    key, image = _slot_key(page, playwright, base_url)
    worker_id = "0190a8f0-0000-7000-8000-0000000000f5"
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        hello = worker.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": worker_id,
                "name": "reader-worker-2",
                "recipe_version": "1",
                "base_image": image,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 204, hello.text()
        _pass_the_check(worker, key, worker_id)
        asked = worker.post(
            "/devflow/api/worker/jobs/next",
            data={"worker_id": worker_id},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert asked.status == 200, asked.text()
        job = asked.json()
        assert (job["kind"], job["card"]["number"]) == ("read", CARD)
        assert [card["body"] for card in job["to_read"]["cards"]] == [edited]
        assert "## Read again" in job["brief"]

        # While it is read, the card shows Reading.
        page.reload()
        row = _board_cell(page, "On their own", "In progress")
        expect(row).to_contain_text(CARD_TITLE)
        expect(row).to_contain_text("Being read")

        result = worker.post(
            f"/devflow/api/worker/jobs/{job['job_id']}/result",
            data={
                "worker_id": worker_id,
                "outcome": "succeeded",
                "report": _reading([_ready(CARD)]),
                "failure": None,
                "check": None,
                "branch": job["branch"],
                "head_commit": None,
                "auth_method": "oauth_token",
                "usage": {"num_turns": 3},
                "duration_ms": 30000,
                "stderr": "",
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert result.status == 204, result.text()
    finally:
        worker.dispose()

    # Read again as ready, it is Queued.
    page.reload()
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text(CARD_TITLE)

    # Its page shows both readings: the newest, and the one before it under
    # Earlier readings, and two readings among its runs.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    reading = _technical(page).get_by_role("article", name="The reading")
    expect(reading).to_contain_text("Ready to build")
    reading.get_by_role("button", name="Show the earlier reading").click()
    earlier = reading.get_by_role("list", name="Earlier readings")
    expect(earlier.get_by_role("listitem", name=re.compile("^Read on "))).to_have_count(
        1
    )
    expect(earlier).to_contain_text("Ready")
    expect(_entries(page).locator("h3")).to_have_text(["Reading", "Reading", "Now"])
    _look(page, "devflow-card-read-again")


def test_a_project_that_cannot_run_its_cards_says_so(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _card_project(page, base_url, devflow_world)
    # Six runs in a row fail outside the card, each once the project's wait is over.
    for failure in range(6):
        if failure > 0:
            ended = page.request.post(
                "/devflow/api/fake/end-wait",
                data={"project_id": project},
                headers={"Origin": base_url},
            )
            assert ended.status == 204, ended.text()
        _fake_run(page, base_url, project, _failure(False, LOGGED_OUT))
    message = f"Dev flow cannot run {NAME}'s cards: {LOGGED_OUT}"

    page.goto("/devflow")
    failing = _item(page, message)
    expect(failing).to_be_visible()
    expect(failing.get_by_text("Cannot run", exact=True)).to_be_visible()
    expect(failing).to_contain_text("6 runs in a row failed outside their cards")
    expect_page_count(page, "/devflow", "Needs you", 1)
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-project-failing")

    # The project's page says it too, above its tabs.
    page.goto(f"/devflow/projects/{project}")
    holds = page.get_by_role("region", name="What holds its work back")
    expect(holds.get_by_text(message)).to_be_visible()
    assert_nothing_scrolls_sideways(page)
    capture(page, "devflow-project-cannot-run")


# The merge check: an approved card merges as the app when everything holds, or
# waits for the owner with why. See "The merge check" in devflow/README.md.


def _stage_ci(
    page: Page,
    devflow_world,
    commit: str,
    check_runs: list[dict],
    workflow_runs: list[dict] | None = None,
    jobs: list[dict] | None = None,
) -> None:
    """Stages `check_runs` on the commit in the fake world, and with
    `workflow_runs` the GitHub Actions runs they came from, and with `jobs`
    those runs' jobs and their logs, as CI posting them would leave GitHub,
    keeping everything else the world holds."""
    world = page.request.get("/devflow/api/fake/world").json()
    staged: dict = {"id": commit, "statuses": [], "check_runs": check_runs}
    if workflow_runs:
        staged["workflow_runs"] = workflow_runs
    if jobs:
        staged["jobs"] = jobs
    repository(world)["commits"] = [
        each for each in repository(world)["commits"] if each["id"] != commit
    ] + [staged]
    devflow_world(world)


def _minute(page: Page, base_url: str, project: str) -> None:
    """The project's next minute, as the fake worker asks for work there is
    none of: an approved card due for it is checked for a merge, and each
    finished feature's readiness decided."""
    asked = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert asked.status == 204, asked.text()


# Failed CI run again once, and what the card's and the feature's pages say of
# it. See "Failed CI is run again once" and "A card's page" in
# devflow/README.md.

CI_RUN = 7001


def _ci_failed_and_run_again(
    page: Page, base_url: str, devflow_world
) -> tuple[str, str]:
    """A card built, CI failing on its head's one workflow run, then approved:
    the merge check runs that run's failed jobs again, as the app, and the card
    says so. The project's id and the card's head."""
    project, ran = _built_card(page, base_url, devflow_world, review=False)
    head = ran["head_commit"]
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure")],
    )
    _fake_review(page, base_url, project, _verdict("approve"))
    reruns = [write for write in _writes(page) if write["kind"] == "rerun_failed_jobs"]
    assert [(write["run"], write["by"]) for write in reruns] == [(CI_RUN, APP_LOGIN)]
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(
        page.get_by_text(
            f"CI failed on ci-ok at {head[:7]}; Dev flow is running its failed jobs again."
        )
    ).to_be_visible()
    return project, head


def test_a_flaky_ci_is_run_again_and_the_card_merges(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, head = _ci_failed_and_run_again(page, base_url, devflow_world)

    # The run completes green on its second attempt, and the next minute
    # merges the card as the app.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok")],
        [workflow_run(CI_RUN, "CI", "success", attempt=2)],
    )
    _minute(page, base_url, project)
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert [(write["by"], write["commit"]) for write in merges] == [(APP_LOGIN, head)]

    # Its page says CI failed on ci-ok and passed when run again, as a plain
    # line in its history, and nothing waits for me.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Done", exact=True).first).to_be_visible()
    timeline = page.get_by_role("list", name="How it got here")
    expect(timeline).to_contain_text(
        f"CI failed on ci-ok at {head[:7]} and passed when Dev flow ran its failed"
        " jobs again: a check that fails only sometimes."
    )
    _look(page, "card-ci-run-again-passed")
    page.goto("/devflow")
    expect(_waiting_row(page)).to_have_count(0)


def test_ci_failing_twice_waits_for_me(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, head = _ci_failed_and_run_again(page, base_url, devflow_world)

    # It fails again on its second attempt: the next minute leaves it mine,
    # and nothing more is run again.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure", attempt=2)],
    )
    _minute(page, base_url, project)
    assert len([w for w in _writes(page) if w["kind"] == "rerun_failed_jobs"]) == 1
    assert not [w for w in _writes(page) if w["kind"] == "merge"]

    # "Needs you" shows it with why.
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_contain_text(
        "CI failed: ci-ok, again after Dev flow ran its failed jobs again"
    )

    # Its page says it failed again.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_role("list", name="How it got here")).to_contain_text(
        f"CI failed on ci-ok at {head[:7]}, and failed again when Dev flow ran its"
        " failed jobs again."
    )
    _look(page, "card-ci-run-again-failed")


# Why CI failed, as Dev flow read it from the failed jobs' logs, on a card's
# page, a feature's and "Needs you". See "A card's page" in
# devflow/README.md.

FAILED_TEST = "  Failed Fodr.Tests.Habits.TheListIsSortedByDate [12 ms]"


def _failed_jobs() -> list[dict]:
    """CI's two failed jobs, as GitHub writes their logs: one whose test
    failed, its message holding markup, and ci-ok, which judges the others and
    shows no failure Dev flow knows."""
    stamp = "2026-12-06T09:14:05.0000000Z "
    dotnet = "".join(
        f"{stamp}{line}\n"
        for line in [
            "##[group]Run dotnet test",
            "Build succeeded.",
            FAILED_TEST,
            "  Error Message:",
            "   Assert.Equal() Failure: <b>Values differ</b>",
            "Failed!  - Failed:     1, Passed:   900, Skipped:     0, Total:   901",
            "##[error]Process completed with exit code 1.",
        ]
    )
    ci_ok = (
        f"{stamp}dotnet: failure\n{stamp}##[error]Process completed with exit code 1.\n"
    )
    return [
        {
            "id": 11,
            "run": CI_RUN,
            "name": "ci-ok",
            "conclusion": "failure",
            "log": ci_ok,
        },
        {
            "id": 12,
            "run": CI_RUN,
            "name": "dotnet (fodr)",
            "conclusion": "failure",
            "log": dotnet,
        },
    ]


def _fails_for_good(
    page: Page, base_url: str, devflow_world, project: str, head: str
) -> None:
    """CI fails again on the head's second attempt, with its two jobs' logs:
    the next minute reads them, and the card or the feature waits for me."""
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure", attempt=2)],
        _failed_jobs(),
    )
    _minute(page, base_url, project)


def _assert_why_ci_failed(section: Locator) -> None:
    """The section with its two jobs: the one whose test failed first and open,
    its lines as text with the markup in them shown, and ci-ok folded; each with
    its link to the job on GitHub."""
    expect(section.get_by_role("heading", name="Why CI failed")).to_have_count(1)
    first = section.get_by_role("button", name="dotnet (fodr)")
    second = section.get_by_role("button", name="ci-ok")
    expect(first).to_have_attribute("aria-expanded", "true")
    expect(second).to_have_attribute("aria-expanded", "false")
    lines = section.locator("pre")
    expect(lines).to_have_count(1)
    expect(lines).to_contain_text(FAILED_TEST.strip())
    expect(lines).to_contain_text("Assert.Equal() Failure: <b>Values differ</b>")
    expect(section.locator("b")).to_have_count(0)
    links = section.get_by_role("link", name="Open on GitHub")
    expect(links).to_have_count(2)
    expect(links.first).to_have_attribute(
        "href", re.compile(rf"^https://github\.com/.+/actions/runs/{CI_RUN}/job/12$")
    )
    expect(links.nth(1)).to_have_attribute(
        "href", re.compile(rf"^https://github\.com/.+/actions/runs/{CI_RUN}/job/11$")
    )


def test_a_card_shows_why_its_ci_failed(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, head = _ci_failed_and_run_again(page, base_url, devflow_world)
    # With no fix round to give, it waits for me rather than go back to its
    # developer.
    _fix_rounds(page, base_url, project, 0)
    _fails_for_good(page, base_url, devflow_world, project, head)

    # Its page shows why, with the head's CI, the first job open; its history
    # keeps the one line of the re-run.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    panel = page.get_by_role("article", name="Why CI failed")
    expect(panel).to_be_visible()
    _assert_why_ci_failed(panel)
    expect(page.get_by_role("list", name="How it got here")).to_contain_text(
        f"CI failed on ci-ok at {head[:7]}, and failed again when Dev flow ran its"
        " failed jobs again."
    )
    _look(page, "card-ci-failed")

    # The folded job opens.
    panel.get_by_role("button", name="ci-ok").click()
    expect(panel.locator("pre")).to_have_count(2)
    expect(panel.locator("pre").nth(1)).to_contain_text("dotnet: failure")
    expect(panel).to_contain_text(
        "Dev flow did not recognise what failed; these are the log's last lines."
    )
    assert_nothing_scrolls_sideways(page)

    # "Needs you" shows it in the item's detail, under why it waits.
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_contain_text("CI failed: ci-ok; the fix rounds are used up")
    section = card.get_by_role("region", name="Why CI failed")
    expect(section).to_be_visible()
    _assert_why_ci_failed(section)
    _look(page, "waiting-ci-failed")


def _fix_rounds(
    page: Page, base_url: str, project: str, rounds: int | bool, of="fix_rounds_card"
) -> None:
    """Sets the project's Fix rounds for a card, or the setting `of` to
    `rounds`, keeping every other setting as it is."""
    current = page.request.get(f"/devflow/api/projects/{project}/settings")
    assert current.status == 200, current.text()
    settings = current.json()
    _waits_for_me(page, base_url, project, settings["waits_for_owner"], **{of: rounds})


FLAKY = (
    "Not the card's: TheListIsSortedByDate reads the clock, and fails only"
    " sometimes, near midnight. Run the job again, or give the test a fixed clock."
)
CI_OK = "Not the card's: ci-ok judges the others, and passes once dotnet does."


def test_a_card_shows_what_its_developer_said_about_ci(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, head = _ci_failed_and_run_again(page, base_url, devflow_world)

    # CI fails again, with its two jobs' logs: the next minute reads them,
    # and the card goes back to its developer, told what failed, who finds
    # neither job the card's, changes nothing and says why, one reply to each.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure", attempt=2)],
        _failed_jobs(),
    )
    report = _report()
    report["replies"] = [{"to": "F1", "answer": FLAKY}, {"to": "F2", "answer": CI_OK}]
    fixed = _fake_fix(page, base_url, project, report, leave_no_commit=True)
    assert fixed["head_commit"] == head
    assert (
        "This is fix round 1 of 3: the card was reviewed and approved"
        in (fixed["brief"])
    )
    assert "### The CI that failed" in fixed["brief"]

    # It waits for me, and nothing is merged.
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_contain_text("CI failed: ci-ok; the developer changed nothing")
    section = card.get_by_role("region", name="Why CI failed")
    expect(section).to_contain_text(FLAKY)
    assert not [w for w in _writes(page) if w["kind"] == "merge"]

    # Its page shows each answer under the job it answers.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    panel = page.get_by_role("article", name="Why CI failed")
    jobs = panel.get_by_role("listitem")
    expect(jobs).to_have_count(2)
    first = jobs.filter(has=page.get_by_role("button", name="dotnet (fodr)"))
    second = jobs.filter(has=page.get_by_role("button", name="ci-ok"))
    expect(first).to_contain_text("The developer said")
    expect(first).to_contain_text(FLAKY)
    expect(first).not_to_contain_text(CI_OK)
    expect(second).to_contain_text(CI_OK)
    expect(second.locator("pre")).to_have_count(0)
    expect(page.get_by_role("list", name="How it got here")).to_contain_text(
        f"It left {head[:7]}, which the review already approved."
    )
    _look(page, "card-ci-answered")


QUESTIONS = [
    {
        "question": "Is the list sorted by name or by date?",
        "recommendation": "By date, newest first",
        "why": "The habits page beside it sorts so",
    },
    {
        "question": "Does an empty list show a sentence or nothing?",
        "recommendation": "A sentence saying there are no habits yet",
        "why": "An empty page looks broken",
    },
    {
        "question": "Is the count shown beside the heading?",
        "recommendation": "Yes, in the mono font",
        "why": "Every group on the platform shows its count so",
    },
]


def _stage_pull_files(page: Page, devflow_world, paths: list[str]) -> None:
    """Stages the files the app's one pull request changes, as GitHub lists
    them, keeping everything else the world holds."""
    world = page.request.get("/devflow/api/fake/world").json()
    number = _opened(page)["number"]
    repository(world)["pull_request_files"] = [
        {
            "number": number,
            "files": [{"path": path, "previous_path": None} for path in paths],
        }
    ]
    devflow_world(world)


def test_a_workflow_change_with_failed_ci_cannot_be_merged(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world, review=False)
    head = ran["head_commit"]
    _stage_pull_files(page, devflow_world, [".github/workflows/ci.yml"])
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure")],
    )
    _fake_review(page, base_url, project, _verdict("approve"))

    # CI decides before what changes under .github/: its failed jobs run again,
    # and while they do the card is Dev flow's, in progress, not mine.
    reruns = [write for write in _writes(page) if write["kind"] == "rerun_failed_jobs"]
    assert [write["run"] for write in reruns] == [CI_RUN]
    page.goto("/devflow")
    expect(_waiting_row(page)).to_have_count(0)
    page.goto(f"/devflow/projects/{project}")
    expect(_board_cell(page, "On their own", "In progress")).to_contain_text(f"#{CARD}")

    # It fails again: mine, with why, and no Merge.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure", attempt=2)],
    )
    _minute(page, base_url, project)
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_contain_text(
        "CI failed: ci-ok, again after Dev flow ran its failed jobs again"
    )
    glance = card.get_by_role("list", name="At a glance")
    expect(glance.get_by_role("listitem").nth(1)).to_have_text(
        f"CINot passedon {head[:7]}"
    )
    expect(card.get_by_role("button", name="Merge")).to_have_count(0)
    expect(card.get_by_role("button", name="Send back")).to_be_enabled()
    expect(card.get_by_role("link", name="Open on GitHub")).to_be_visible()
    _look(page, "card-ci-failed-no-merge")
    refused = page.request.post(
        f"/devflow/api/projects/{project}/cards/{CARD}/merge",
        data={"head_commit": head},
        headers={"Origin": base_url},
    )
    assert refused.status == 409, refused.text()
    assert refused.json()["title"] == "This card cannot be merged yet"

    # I run it again on GitHub and it passes on that commit: the card is
    # checked again, and it waits for me for its .github/ change, with Merge.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok")],
        [workflow_run(CI_RUN, "CI", "success", attempt=3)],
    )
    _minute(page, base_url, project)
    _minute(page, base_url, project)
    assert len([w for w in _writes(page) if w["kind"] == "rerun_failed_jobs"]) == 1
    assert not [w for w in _writes(page) if w["kind"] == "merge"]
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_contain_text(
        "It changes .github/workflows/ci.yml, which is under .github/: a change"
        " there always waits for you"
    )
    glance = card.get_by_role("list", name="At a glance")
    expect(glance.get_by_role("listitem").nth(1)).to_have_text(f"CIPassedon {head[:7]}")
    expect(card.get_by_role("button", name="Merge")).to_be_enabled()
    _look(page, "card-ci-passed-merge")


def test_i_answer_a_cards_questions(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """With questions on, as a new project has them, a card read with
    questions waits for me under "Questions before starting" on "Waiting for
    you". I accept two recommendations and write the third answer myself, and
    send them: they are posted on the card's issue as my comment, and the card
    is Queued. See "Reading a card" under "Jobs" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    _fake_read(
        page,
        base_url,
        project,
        [
            {
                "number": CARD,
                "outcome": "questions",
                "questions": QUESTIONS,
                "missing": [],
            }
        ],
    )

    # Nothing is posted on the card while it waits for me.
    world = repository(page.request.get("/devflow/api/fake/world").json())
    assert not [
        conversation
        for conversation in world["conversations"]
        if conversation["number"] == CARD and conversation["comments"]
    ]

    # "Needs you" lists it first, under "Questions before starting",
    # each question with the recommendation and why, and counts it.
    page.goto("/devflow")
    group = _queue(page).locator("li").filter(has_text=re.compile(r"Answer$"))
    asked = _item(page, CARD_TITLE)
    expect(asked).to_be_visible()
    expect(asked).to_contain_text(f"{OWNER}/{NAME}")
    questions = asked.get_by_role("group")
    expect(questions).to_have_count(3)
    for at, question in enumerate(QUESTIONS):
        expect(questions.nth(at)).to_contain_text(question["question"])
        expect(questions.nth(at)).to_contain_text(question["recommendation"])
        expect(questions.nth(at)).to_contain_text(question["why"])
    expect_page_count(page, "/devflow", "Needs you", 1)
    send = asked.get_by_role("button", name="Send answers")
    expect(send).to_be_disabled()

    # One answer written; the look of the three questions with it.
    questions.nth(1).get_by_role("button", name="Write another answer").click()
    questions.nth(1).get_by_label("Another answer").fill(
        "Nothing at all, the page hides the list"
    )
    _look(page, "devflow-waiting-questions")

    # The other two accepted, and sent.
    questions.nth(0).get_by_role("button", name="Accept").click()
    questions.nth(2).get_by_role("button", name="Accept").click()
    expect(send).to_be_enabled()
    send.click()
    expect(page.get_by_text(f"Answers sent; #{CARD} is queued")).to_be_visible()
    expect(group).to_have_count(0)

    # The card is Queued, and my answers are on its issue as my comment.
    page.goto(f"/devflow/projects/{project}")
    expect(_board_cell(page, "On their own", "Queued")).to_contain_text(f"#{CARD}")
    world = repository(page.request.get("/devflow/api/fake/world").json())
    mine = [
        comment
        for conversation in world["conversations"]
        if conversation["number"] == CARD
        for comment in conversation["comments"]
        if comment["author"] == OWNER_LOGIN
    ]
    assert len(mine) == 1, mine
    body = mine[0]["body"]
    assert (
        "1. Is the list sorted by name or by date?\n"
        "   - Answer: By date, newest first (recommended)\n"
    ) in body
    assert (
        "2. Does an empty list show a sentence or nothing?\n"
        "   - Answer: Nothing at all, the page hides the list\n"
    ) in body
    assert "   - Answer: Yes, in the mono font (recommended)\n" in body


def _merges_by_itself(page: Page, base_url: str, project: str) -> None:
    """Sets the project to merge an approved card by itself, never waiting for
    me, which the tests of what follows a review are about. A new project's
    own is "Only I merge", test_i_choose_a_preset."""
    _waits_for_me(page, base_url, project, "never")


def _waits_for_me(
    page: Page, base_url: str, project: str, waits: str, **changes
) -> None:
    """Sets the project's Pull requests wait for you, and any other setting
    named in `changes`, keeping every other as it is."""
    current = page.request.get(f"/devflow/api/projects/{project}/settings")
    assert current.status == 200, current.text()
    settings = current.json()
    saved = page.request.put(
        f"/devflow/api/projects/{project}/settings",
        data={
            **settings,
            "trusted_logins": [entry["login"] for entry in settings["trusted_logins"]],
            "waits_for_owner": waits,
            **changes,
        },
        headers={"Origin": base_url},
    )
    assert saved.status == 200, saved.text()


def test_an_approved_card_merges_by_itself(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world, review=False, green=True)
    pull = _opened(page)

    # Reviewing, then the reviewer approves, and with the project on never and
    # CI green the card is Done without the owner.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Reviewing", exact=True).first).to_be_visible()
    _fake_review(page, base_url, project, _verdict("approve"))
    page.reload()
    expect(page.get_by_text("Done", exact=True).first).to_be_visible()
    # What the agent did comes first, with the technical parts folded.
    first = page.locator("main article").first
    expect(first.get_by_role("heading", name="What the agent did")).to_be_visible()
    expect(first).to_contain_text("Added the empty state to the habits list")
    _looks_right(page)
    capture(page, "card-done")
    merge = _technical(page).get_by_role("article", name="At a glance")
    expect(merge.get_by_role("heading", name="The merge")).to_be_visible()
    expect(merge).to_contain_text("Into main, by Dev flow as the app.")
    expect(merge).to_contain_text(f"approved {ran['head_commit'][:7]}")

    # The fake world shows the merge, by the app with a key for merging,
    # naming the approved commit, and never as the owner.
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert len(merges) == 1, merges
    assert merges[0]["by"] == APP_LOGIN
    assert merges[0]["purpose"] == "merge"
    assert merges[0]["commit"] == ran["head_commit"]
    assert _staged_pull(page, pull["number"])["state"] == "merged"

    # Nothing waits for the owner on its account.
    page.goto("/devflow")
    expect(_waiting_row(page)).to_have_count(0)

    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(_technical(page).get_by_role("heading", name="The merge")).to_be_visible()
    expect(page.get_by_role("link", name="Decide in Needs you")).to_have_count(0)
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-card-merged")


def test_i_choose_a_preset(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, ran = _built_card(page, base_url, devflow_world, review=False, green=True)
    _opened(page)
    # Back to what a new project starts as, questions on and always.
    _waits_for_me(page, base_url, project, "always", questions=True)

    page.goto(f"/devflow/projects/{project}")
    header = page.locator("header").filter(has=page.get_by_role("heading", level=1))
    expect(header).to_contain_text("Only I merge")
    settings = _edit_settings(page)
    alone = settings.get_by_role("article", name="How much happens alone")
    matched = settings.get_by_role("article", name="These settings").locator("p").first
    expect(matched).to_have_text("Only I merge")
    expect(alone.get_by_role("radio", name="Only I merge")).to_be_checked()

    # Guided fills in its settings in the form, and nothing is saved yet.
    alone.get_by_role("radio", name="Guided").check()
    expect(matched).to_have_text("Guided")
    expect(alone.get_by_label("Pull requests wait for you")).to_have_value("sometimes")
    expect(
        alone.get_by_role("switch", name="Questions before starting")
    ).not_to_be_checked()
    conditions = alone.get_by_role("group", name="Waits for you when")
    for condition in (
        "The card or its feature is marked for your review",
        "The change touches a path on the list",
        "The agent made a decision for you",
    ):
        expect(conditions.get_by_label(condition)).to_be_checked()
    saved = page.request.get(f"/devflow/api/projects/{project}/settings").json()
    assert saved["preset"] == "only_i_merge"
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-settings")

    # One covered setting changed by hand is Custom, with no preset chosen.
    conditions.get_by_label("The agent made a decision for you").uncheck()
    expect(matched).to_have_text("Custom")
    expect(alone.get_by_role("radio", checked=True)).to_have_count(0)

    # Fully automatic, saved: the project's heading shows it once back, and so
    # does a fresh load.
    alone.get_by_role("radio", name="Fully automatic").check()
    expect(matched).to_have_text("Fully automatic")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    _back_to_project(page)
    expect(header).to_contain_text("Fully automatic")
    page.reload()
    expect(header).to_contain_text("Fully automatic")
    expect(
        _edit_settings(page).get_by_label("Pull requests wait for you")
    ).to_have_value("never")
    _back_to_project(page)
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-project-preset")

    # The card merges without waiting for me once the reviewer approves.
    _fake_review(page, base_url, project, _verdict("approve"))
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Done", exact=True).first).to_be_visible()
    expect(_technical(page).get_by_role("article", name="At a glance")).to_contain_text(
        "Into main, by Dev flow as the app."
    )
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert [merge["commit"] for merge in merges] == [ran["head_commit"]]
    page.goto("/devflow")
    expect(_waiting_row(page)).to_have_count(0)


def test_with_always_an_approved_card_waits_for_me(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, _ = _built_card(page, base_url, devflow_world, review=False, green=True)
    _waits_for_me(page, base_url, project, "always")
    _fake_review(page, base_url, project, _verdict("approve"))

    # It waits on Needs you, saying why, with Merge offered as his own.
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_be_visible()
    expect(card).to_contain_text("This project waits for you on every pull request")
    expect(card.get_by_role("button", name="Merge")).to_be_enabled()
    assert [write for write in _writes(page) if write["kind"] == "merge"] == []

    # Its page says the same.
    page.goto(f"/devflow/projects/{project}/cards/{CARD}")
    expect(page.get_by_text("Needs you", exact=True).first).to_be_visible()
    expect(
        page.get_by_text("This project waits for you on every pull request").first
    ).to_be_visible()


# "Sometimes": a card's pull request waits for the owner only when a condition
# he ticked holds. See "The merge check" in devflow/README.md.

OTHER_CARD = 22


def _build(page: Page, base_url: str, project: str, decisions: list[dict]) -> dict:
    """The fake worker takes the project's next job, a build, and ends it with
    a passing check and a report holding `decisions`. What it answered."""
    built = _fake_run(
        page,
        base_url,
        project,
        {
            "outcome": "succeeded",
            "report": {**_report(), "decisions": decisions},
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests: 12 passed"},
            "auth_method": "oauth_token",
            "usage": {"usage": {"input_tokens": 41, "output_tokens": 6113}},
            "duration_ms": 184213,
            "stderr": "",
        },
    )
    assert built["kind"] == "build", built
    return built


def test_a_card_marked_for_my_review_waits(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    # The marked card is the older, so it is built first.
    add_issue(
        world,
        CARD,
        CARD_TITLE,
        labels=["devflow", "devflow-review"],
        created_at="2026-11-15T09:00:00+00:00",
    )
    add_issue(world, OTHER_CARD, "Count the habits", labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _waits_for_me(page, base_url, project, "sometimes")
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    # Each card on its own is read alone, the older first.
    _fake_read(page, base_url, project, [_ready(CARD)])
    _fake_read(page, base_url, project, [_ready(OTHER_CARD)])

    # Both built with nothing marked for the owner, CI green, and approved.
    plain = [decision | {"for_owner": False} for decision in _report()["decisions"]]
    marked = _build(page, base_url, project, plain)
    _stage_ci(page, devflow_world, marked["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    other = _build(page, base_url, project, plain)
    assert other["head_commit"] != marked["head_commit"]
    _stage_ci(page, devflow_world, other["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))

    # The card with the review label waits on Needs you, saying why,
    # with Merge offered as his own.
    page.goto("/devflow")
    card = _waiting_card(page)
    expect(card).to_have_count(1)
    # Titled on its page, which the card is named by.
    expect(
        page.get_by_role("heading", name=CARD_TITLE, exact=True, level=1)
    ).to_be_visible()
    expect(card).to_contain_text("This card is marked for your review")
    expect(card.get_by_role("button", name="Merge")).to_be_enabled()

    # The one without it merged by itself, as the app, naming its commit.
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert len(merges) == 1, merges
    assert merges[0]["by"] == APP_LOGIN
    assert merges[0]["commit"] == other["head_commit"]
    page.goto(f"/devflow/projects/{project}/cards/{OTHER_CARD}")
    expect(page.get_by_text("Done", exact=True).first).to_be_visible()


def test_i_set_the_models_and_limits(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    _card_project(page, base_url, devflow_world)
    settings = _edit_settings(page)
    runs = settings.get_by_role("article", name="Runs", exact=True)

    # A new project's: opus for each job, 90 minutes, 200 turns, 25 USD, and 3
    # fix rounds a card and 3 a feature.
    for label, value in (
        ("Reading model", "opus"),
        ("Building model", "opus"),
        ("Reviewing model", "opus"),
        ("Minutes a run may take", "90"),
        ("Turns a run may take", "200"),
        ("Spend per run, USD", "25"),
        ("Fix rounds a card gets", "3"),
        ("Fix rounds a feature gets", "3"),
    ):
        expect(runs.get_by_label(label)).to_have_value(value)

    # A time Dev flow refuses is named under its field, and nothing is saved.
    runs.get_by_label("Minutes a run may take").fill("5")
    settings.get_by_role("button", name="Save").click()
    expect(runs.get_by_label("Minutes a run may take")).to_have_attribute(
        "aria-invalid", "true"
    )
    expect(runs.get_by_text("must be from 10 to 240")).to_be_visible()

    runs.get_by_label("Building model").select_option("sonnet")
    runs.get_by_label("Reviewing model").select_option("haiku")
    runs.get_by_label("Minutes a run may take").fill("45")
    runs.get_by_label("Turns a run may take").fill("300")
    runs.get_by_label("Spend per run, USD").fill("40")
    runs.get_by_label("Fix rounds a card gets").fill("1")
    runs.get_by_label("Fix rounds a feature gets").fill("0")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    expect(runs.get_by_label("Minutes a run may take")).not_to_have_attribute(
        "aria-invalid", "true"
    )
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
        check(page)
    assert _axe_violations(page) == []
    runs.scroll_into_view_if_needed()
    capture(page, "devflow-settings-runs")
    if viewport == "phone":
        # The full page at phone width puts the sticky Save bar and the nav
        # over the card's last fields, so the spend field and its help as
        # they are seen, scrolled clear of them.
        runs.get_by_label("Spend per run, USD").evaluate(
            "field => field.scrollIntoView({block: 'center'})"
        )
        page.screenshot(
            path=str(SCREENSHOTS / "devflow-settings-runs-detail-phone.png")
        )

    # Kept: a fresh load reads them back.
    page.reload()
    runs = _edit_settings(page).get_by_role("article", name="Runs", exact=True)
    for label, value in (
        ("Reading model", "opus"),
        ("Building model", "sonnet"),
        ("Reviewing model", "haiku"),
        ("Minutes a run may take", "45"),
        ("Turns a run may take", "300"),
        ("Spend per run, USD", "40"),
        ("Fix rounds a card gets", "1"),
        ("Fix rounds a feature gets", "0"),
    ):
        expect(runs.get_by_label(label)).to_have_value(value)

    # The next job carries them: a worker on the image released asks for work
    # and is handed the card's build on the building model, with the time, the
    # turns and the spend set.
    _back_to_project(page)
    key, image = _slot_key(page, playwright, base_url)
    worker = playwright.request.new_context(base_url=base_url, ignore_https_errors=True)
    try:
        worker_id = "0190a8f0-0000-7000-8000-0000000000f3"
        hello = worker.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": worker_id,
                "name": "platform-worker-1",
                "recipe_version": "1",
                "base_image": image,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 204, hello.text()
        _pass_the_check(worker, key, worker_id)
        asked = worker.post(
            "/devflow/api/worker/jobs/next",
            data={"worker_id": worker_id},
            headers={"Authorization": f"Bearer {key}"},
        )
        assert asked.status == 200, asked.text()
        job = asked.json()
    finally:
        worker.dispose()
    assert (job["kind"], job["card"]["number"]) == ("build", CARD)
    assert job["model"] == "sonnet"
    # The check's limit rides along, a new project's 30 minutes, untouched here.
    assert job["limits"] == {
        "turns": 300,
        "budget_usd": 40,
        "minutes": 45,
        "check_minutes": 30,
    }


def test_i_set_sometimes(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    settings = _edit_settings(page)

    # Sometimes shows its conditions, all three ticked, and an empty list of
    # paths; the review label it reads is with the other labels.
    expect(settings.get_by_label("Paths")).to_have_count(0)
    settings.get_by_label("Pull requests wait for you").select_option("sometimes")
    conditions = settings.get_by_role("group", name="Waits for you when")
    for condition in (
        "The card or its feature is marked for your review",
        "The change touches a path on the list",
        "The agent made a decision for you",
    ):
        expect(conditions.get_by_label(condition)).to_be_checked()
    expect(settings.get_by_label("Review label")).to_have_value("devflow-review")
    expect(settings.get_by_label("Paths")).to_have_value("")

    # A pattern Dev flow refuses is named under the list, and nothing is saved.
    settings.get_by_label("Paths").fill("!src/**")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_label("Paths")).to_have_attribute("aria-invalid", "true")

    conditions.get_by_label("The agent made a decision for you").uncheck()
    settings.get_by_label("Paths").fill("src/auth/**\ninfra/hosted/compose.yaml")
    settings.get_by_role("button", name="Save").click()
    expect(settings.get_by_text("Saved.")).to_be_visible()
    expect(settings.get_by_label("Paths")).not_to_have_attribute("aria-invalid", "true")
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
        check(page)
    assert _axe_violations(page) == []
    settings.scroll_into_view_if_needed()
    capture(page, "devflow-settings-sometimes")

    # Kept: a fresh load reads them back.
    page.reload()
    settings = _edit_settings(page)
    expect(settings.get_by_label("Pull requests wait for you")).to_have_value(
        "sometimes"
    )
    conditions = settings.get_by_role("group", name="Waits for you when")
    expect(
        conditions.get_by_label("The agent made a decision for you")
    ).not_to_be_checked()
    expect(settings.get_by_label("Paths")).to_have_value(
        "src/auth/**\ninfra/hosted/compose.yaml"
    )


def test_a_decision_for_me_becomes_an_issue(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, _ = _built_card(page, base_url, devflow_world, green=True)
    pull = _opened(page)

    # The card merged, and the decision the agent marked for the owner became
    # an issue by the app, with the attention label.
    issues = [
        issue
        for issue in repository(page.request.get("/devflow/api/fake/world").json())[
            "issues"
        ]
        if issue["author"] == APP_LOGIN
    ]
    assert len(issues) == 1, issues
    issue = issues[0]
    assert issue["title"] == f"Decision in #{pull['number']}: {ASKED}"
    assert issue["labels"] == ["devflow-attention"]

    # Under Decisions to look at on Needs you, with what was decided,
    # the alternative, why and the reviewer's view.
    page.goto("/devflow")
    decisions = _queue(page).locator("li").filter(has_text="Decision of #")
    decision = _item(page, ASKED)
    expect(decision).to_contain_text("Chosen Show it on every list")
    expect(decision).to_be_visible()
    expect(decision).to_contain_text("Only on habits")
    expect(decision).to_contain_text("The lists look the same")
    expect(decision).to_contain_text("Agreed: the lists share one component.")
    expect(decision).to_contain_text(f"{OWNER}/{NAME}")
    expect(
        decision.get_by_role("link", name="Open the issue on GitHub")
    ).to_have_attribute("href", issue["url"])
    expect_page_count(page, "/devflow", "Needs you", 1)

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-attention-issue")

    # Closed on GitHub, it is gone at the next read.
    world = page.request.get("/devflow/api/fake/world").json()
    for each in repository(world)["issues"]:
        if each["number"] == issue["number"]:
            each["open"] = False
    devflow_world(world)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()
    expect(decisions.get_by_role("link")).to_have_count(0)


def test_a_features_card_lands_in_its_branch(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A labelled feature of two cards, and the project's .devflow/project.json.
    world = one_repository()
    add_issue(
        world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61, 62]
    )
    add_issue(world, 61, "Make the feature's branch")
    add_issue(world, 62, "Close a landed card's issue")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61), _ready(62)])

    # The fake worker builds the first card with a passing check, on a branch
    # of its own from the feature's, and its pull request goes into the
    # feature's branch. The project is read, so the feature's branch is watched.
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 41, "output_tokens": 6113},
                    "num_turns": 23,
                },
                "duration_ms": 184213,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    assert ran.json()["card"] == 61
    pull = _opened(page)
    assert pull["base_branch"] == FEATURE_BRANCH
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # CI green and the reviewer's approve: with the project on never, Dev flow
    # merges it into the feature's branch as the app.
    _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    merges = [write for write in _writes(page) if write["kind"] == "merge"]
    assert len(merges) == 1, merges
    assert (merges[0]["by"], merges[0]["purpose"]) == (APP_LOGIN, "merge")
    assert merges[0]["commit"] == ran.json()["head_commit"]

    # Its issue is closed in the fake world, after the app's one comment
    # saying where it landed.
    staged = repository(page.request.get("/devflow/api/fake/world").json())
    card = next(issue for issue in staged["issues"] if issue["number"] == 61)
    assert card["open"] is False
    said = [
        comment["body"]
        for conversation in staged["conversations"]
        if conversation["number"] == 61
        for comment in conversation["comments"]
        if comment["author"] == APP_LOGIN
    ]
    landed = (
        f"Built and merged into the feature's branch `{FEATURE_BRANCH}` in "
        f"#{pull['number']}. It reaches `main` with its feature, #60."
    )
    assert said == [landed]

    # The second card is handed out next, from the feature's branch.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert taken.json()["card"] == 62

    # The project's page shows the first card Done and the second Building.
    page.goto(f"/devflow/projects/{project}")
    done = _board_cell(page, "Feature #60", "Done").get_by_role(
        "listitem", include_hidden=True
    )
    expect(done).to_have_count(1)
    expect(done.first).to_contain_text("#61")
    expect(done.first).to_contain_text("Merged ·")
    building = _board_cell(page, "Feature #60", "In progress").get_by_role(
        "listitem", include_hidden=True
    )
    expect(building).to_have_count(1)
    expect(building.first).to_contain_text("#62")
    expect(building.first).to_contain_text("Building")

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    capture(page, "devflow-feature-card-landed")


def _landed_feature(
    page: Page,
    base_url: str,
    devflow_world,
    next_running: bool = True,
    fixed: dict | None = None,
) -> str:
    """Connects a repository with a labelled feature of three cards, 61, 62 and
    63 under 60, and the project's .devflow/project.json; the fake worker
    builds 61 with `_report()`, which marks a decision for the owner, and two
    pictures of one page, CI passes on it and the reviewer approves, so Dev
    flow merges it into the feature's branch; with `fixed`, a fix's report,
    the reviewer asks for changes first, and the fix ends with that report,
    whose commit CI passes on and the reviewer approves; then 62 is handed out and kept
    running, unless `next_running` is false, when it stays queued. The
    project's id."""
    world = one_repository()
    add_issue(
        world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61, 62, 63]
    )
    add_issue(world, 61, "Read the sub-issues")
    add_issue(world, 62, "Show each feature")
    add_issue(world, 63, "The feature's page")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61), _ready(62), _ready(63)])

    pictures = {
        "plan-desktop": png(640, 400, (96, 140, 200)),
        "plan-phone": png(195, 422, (200, 150, 90)),
    }
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 41, "output_tokens": 6113},
                    "num_turns": 23,
                },
                "duration_ms": 184213,
                "stderr": "",
                "screenshots": {"names": list(pictures), "note": None},
            },
            "pictures": {
                name: base64.b64encode(content).decode()
                for name, content in pictures.items()
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    assert ran.json()["card"] == 61
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    if fixed is not None:
        _fake_review(page, base_url, project, _verdict("changes", [READ_ONCE]))
        fix = _fake_fix(page, base_url, project, fixed)
        refreshed = page.request.post(
            f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
        )
        assert refreshed.status == 204, refreshed.text()
        _stage_ci(page, devflow_world, fix["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    assert len([write for write in _writes(page) if write["kind"] == "merge"]) == 1
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    if not next_running:
        return project

    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert taken.json()["card"] == 62
    return project


def _feature_header(page: Page) -> Locator:
    """A feature's page's header: its path, its title with its state beside
    it, and its links; its reason is straight under it. A card's label is no
    header, so it is the one."""
    return page.locator("header").filter(has=page.locator("h1"))


def _way(page: Page) -> Locator:
    """The steps of a feature's way to done, in their order."""
    return page.get_by_role("list", name="The way to done").locator(":scope > li")


def _current_step(page: Page) -> Locator:
    """The current step of a feature's way to done."""
    return page.get_by_role("list", name="The way to done").locator(
        ':scope > li[aria-current="step"]'
    )


def _technical(page: Page) -> Locator:
    """A feature's "Technical details", opened if it is closed: its links, its
    head, the branch with its command, the reviews and rounds and its own
    runs."""
    fold = page.locator("details").filter(
        has=page.get_by_text("Technical details", exact=True)
    )
    if fold.get_attribute("open") is None:
        fold.locator("summary").click()
    return fold


def _every_review_and_round(page: Page) -> Locator:
    """Every review and round of a feature, opened in place in its side
    column, newest first."""
    panel = _technical(page).get_by_role("article", name="Reviews and rounds")
    panel.get_by_role("button", name="Read every review and round").click()
    return panel.get_by_role("list", name="Every review and round")


def _look(page: Page, name: str, middle: Locator | None = None) -> None:
    """The look checks every page is held to, the accessibility check, and its
    screenshot. A full page capture draws the fixed bottom menu where the
    screen is, so with `middle` that element is brought to the middle of the
    screen first: on a phone the menu then sits below it rather than over it."""
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    if middle is not None:
        middle.evaluate("element => element.scrollIntoView({ block: 'center' })")
    capture(page, name)


def test_a_features_page_shows_its_cards_and_decisions(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    page.context.grant_permissions(
        ["clipboard-read", "clipboard-write"], origin=base_url
    )
    project = _landed_feature(page, base_url, devflow_world)

    # From the project's page to the feature's, by its title.
    page.goto(f"/devflow/projects/{project}")
    page.get_by_role("region", name="Board", exact=True).get_by_role(
        "link", name="The feature's branch"
    ).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/features/60")
    expect(page.get_by_role("heading", name="The feature's branch")).to_be_visible()
    expect(_path(page).get_by_role("link", name="Projects", exact=True)).to_be_visible()
    feature = _feature_header(page)
    expect(feature).to_contain_text("Building")

    # The decision the first card's report marked for me, with the
    # reviewer's view, and the one not marked left out.
    wants = page.get_by_role("article", name="What the agents want you to know")
    decisions = wants.get_by_role("list", name="Decisions for you").get_by_role(
        "listitem"
    )
    expect(decisions).to_have_count(1)
    expect(decisions.first).to_contain_text("#61 · Read the sub-issues")
    expect(decisions.first).to_contain_text(ASKED)
    # One row, which opens its page under Needs you, where it is answered.
    expect(decisions.first).to_contain_text("Decide")
    expect(decisions.first.get_by_role("link")).to_have_attribute(
        "href", re.compile(rf"^/devflow\?item=decision/{project}/61/")
    )
    expect(wants.get_by_role("button")).to_have_count(0)
    expect(wants).not_to_contain_text("A plain sentence")

    # The branch and the command to check it out, copied with one tap.
    command = f"git fetch origin {FEATURE_BRANCH} && git switch {FEATURE_BRANCH}"
    checkout = _technical(page).get_by_role("region", name="Check out the branch")
    expect(checkout).to_contain_text(command)
    checkout.get_by_role("button", name="Copy the command").click()
    expect(checkout.get_by_role("button", name="Copied")).to_be_visible()
    assert page.evaluate("navigator.clipboard.readText()") == command

    # The first card's screenshots, read from Dev flow through the card's
    # route.
    shots = page.get_by_role("region", name="Screenshots of #61")
    for name in ("plan-desktop", "plan-phone"):
        thumbnail = shots.get_by_role("img", name=name)
        expect(thumbnail).to_be_visible()
        assert thumbnail.get_attribute("src") == (
            f"/devflow/api/projects/{project}/cards/61/screenshots/{name}"
        )
        page.wait_for_function(
            "img => img.complete && img.naturalWidth > 0",
            arg=thumbnail.element_handle(),
        )

    # The cards in order, each with its state and a link to its page.
    cards = page.get_by_role("article", name="Cards")
    expect(cards).to_contain_text("1 of 3 landed")
    rows = cards.get_by_role("list", name="Cards of the feature").get_by_role(
        "listitem"
    )
    expect(rows).to_have_count(3)
    expect(rows.nth(0)).to_contain_text("#61Read the sub-issues")
    expect(rows.nth(0)).to_contain_text("Landed")
    expect(rows.nth(1)).to_contain_text("#62Show each feature")
    expect(rows.nth(1)).to_contain_text("Building")
    expect(rows.nth(2)).to_contain_text("#63The feature's page")
    expect(rows.nth(2)).to_contain_text("Queued")
    _look(page, "devflow-feature-page")

    # A card's path leads back to its feature.
    rows.nth(0).get_by_role("link", name="Read the sub-issues", exact=True).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/cards/61")
    _path(page).get_by_role("link", name="The feature's branch", exact=True).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/features/60")
    expect(page.get_by_role("heading", name="The feature's branch")).to_be_visible()


def test_a_decision_is_headed_by_its_question(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A decision is written as a question the owner can answer without having
    read the code, and the feature's page heads it with that question. A
    report without one is refused, and its decision is not shown."""
    register_and_log_in(page, invite_code, base_url)
    project = _landed_feature(page, base_url, devflow_world, next_running=False)

    # 62's build hands back a report whose decision has no question. The form
    # refuses it, so the card stops, and its report is kept as it came.
    before = {
        **_report(),
        "decisions": [
            {
                "chosen": "Keep the cards in the order they were planned",
                "alternative": "Sort them by number",
                "why": "The owner orders them himself",
                "for_owner": True,
            }
        ],
    }
    built = _fake_run(
        page,
        base_url,
        project,
        {
            "outcome": "succeeded",
            "report": before,
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests: 12 passed"},
            "auth_method": "oauth_token",
            "usage": {"usage": {"input_tokens": 41, "output_tokens": 6113}},
            "duration_ms": 184213,
            "stderr": "",
        },
    )
    assert built["card"] == 62, built

    page.goto(f"/devflow/projects/{project}/features/60")
    wants = page.get_by_role("article", name="What the agents want you to know")
    decisions = wants.get_by_role("list", name="Decisions for you").get_by_role(
        "listitem"
    )
    # 61's, headed by its question; what was chosen is on its page.
    expect(decisions).to_have_count(1)
    asked = decisions.nth(0)
    expect(asked).to_contain_text("#61 · Read the sub-issues")
    expect(asked).to_contain_text(ASKED)
    expect(asked).not_to_contain_text("Show it on every list")
    # 62's is not one for me: only the reports of builds and fixes that
    # succeeded count, as the merge check counts them, and the form refused
    # it. One stored before decisions had a question is headed by what was
    # chosen, which feature.test.tsx shows, since no run can store one now.
    expect(wants).not_to_contain_text("Keep the cards in the order they were planned")
    _look(page, "devflow-decision-question")


def test_i_answer_a_decision_fine_as_it_is(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _landed_feature(page, base_url, devflow_world)
    world_before = page.request.get("/devflow/api/fake/world").json()
    writes_before = _writes(page)

    # Kept on its page, which its row on the feature's page opens.
    page.goto(f"/devflow/projects/{project}/features/60")
    wants = page.get_by_role("article", name="What the agents want you to know")
    wants.get_by_role("link", name=re.compile(re.escape(ASKED))).click()
    page.get_by_role("button", name="Keep the agent's choice").click()
    expect(page.get_by_role("article", name="Your answer")).to_contain_text(
        "You kept the agent's choice."
    )

    # Its row says so, and when.
    page.goto(f"/devflow/projects/{project}/features/60")
    wants = page.get_by_role("article", name="What the agents want you to know")
    expect(wants.get_by_text("Kept", exact=True)).to_be_visible()
    expect(wants).to_contain_text("answered")
    expect(wants.get_by_role("button")).to_have_count(0)

    # Kept: a reload shows it answered still.
    page.reload()
    wants = page.get_by_role("article", name="What the agents want you to know")
    expect(wants.get_by_text("Kept", exact=True)).to_be_visible()

    # Nothing of it reached the code host.
    assert page.request.get("/devflow/api/fake/world").json() == world_before
    assert _writes(page) == writes_before
    _look(page, "devflow-feature-decision-answered")


READ_ONCE = {
    "blocking": True,
    "file": "web/src/list.tsx",
    "line": 42,
    "what": "The empty state is read once",
    "why": "A list emptied later shows nothing",
}

FIX_ASKED = "Should the count leave out the closed habits?"


def test_a_fix_keeps_the_builds_decision_for_the_owner(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """61's build marks a decision for me and its fix's report holds only one
    of its own: the feature's page, the card's page and Needs you all show the
    build's beside the fix's, and the build's is answered from its page."""
    register_and_log_in(page, invite_code, base_url)
    report = _fix_report()
    report["decisions"] = [
        {
            "question": FIX_ASKED,
            "chosen": "Count only the open habits",
            "alternative": "Count every habit",
            "why": "The closed ones are done",
            "for_owner": True,
        }
    ]
    project = _landed_feature(
        page, base_url, devflow_world, next_running=False, fixed=report
    )

    # The feature's page: the build's, then the fix's.
    page.goto(f"/devflow/projects/{project}/features/60")
    wants = page.get_by_role("article", name="What the agents want you to know")
    decisions = wants.get_by_role("list", name="Decisions for you").get_by_role(
        "listitem"
    )
    expect(decisions).to_have_count(2)
    expect(decisions.nth(0)).to_contain_text(ASKED)
    expect(decisions.nth(1)).to_contain_text(FIX_ASKED)
    _look(page, "feature-decisions-after-fix")

    # The card's page shows the same two for me.
    page.goto(f"/devflow/projects/{project}/cards/61")
    did = page.get_by_role("article", name="What the agent did")
    mine = did.get_by_role("list", name="Decisions").get_by_role("listitem")
    expect(mine).to_have_count(2)
    expect(mine.nth(0)).to_contain_text(ASKED)
    expect(mine.nth(1)).to_contain_text(FIX_ASKED)
    expect(did).to_contain_text("2 for you")
    _look(page, "card-decisions-after-fix")

    # Needs you lists both.
    page.goto("/devflow")
    expect_page_count(page, "/devflow", "Needs you", 2)
    queue = _queue(page)
    expect(
        queue.get_by_role("link", name=re.compile(f"^{re.escape(ASKED)} "))
    ).to_have_count(1)
    expect(
        queue.get_by_role("link", name=re.compile(f"^{re.escape(FIX_ASKED)} "))
    ).to_have_count(1)

    # The build's is answered from its page, opened from the feature's.
    page.goto(f"/devflow/projects/{project}/features/60")
    wants = page.get_by_role("article", name="What the agents want you to know")
    wants.get_by_role("link", name=re.compile(re.escape(ASKED))).click()
    page.get_by_role("button", name="Keep the agent's choice").click()
    expect(page.get_by_role("article", name="Your answer")).to_contain_text(
        "You kept the agent's choice."
    )
    page.goto("/devflow")
    expect_page_count(page, "/devflow", "Needs you", 1)


def test_i_send_a_card_back_from_the_features_page(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _landed_feature(page, base_url, devflow_world, next_running=False)

    # From the feature's page, on the card that landed, with a comment.
    page.goto(f"/devflow/projects/{project}/features/60")
    cards = page.get_by_role("article", name="Cards")
    expect(cards.get_by_role("button", name="Send back #62", exact=True)).to_have_count(
        0
    )
    # The toast names the pull request it landed in, as Needs you and the
    # board say it, never the card's own number.
    story = page.request.get(f"/devflow/api/projects/{project}/features/60").json()
    landed_in = next(card for card in story["cards"] if card["number"] == 61)[
        "pull_request"
    ]["number"]
    assert landed_in != 61
    cards.get_by_role("button", name="Send back #61", exact=True).click()
    said = "Read the sub-issues a hundred at a time, not all at once."
    cards.get_by_role("textbox", name="What should the developer change?").fill(said)
    cards.get_by_role("button", name="Send", exact=True).click()
    expect(page.get_by_text(f"Sent back #{landed_in}", exact=True)).to_be_visible()

    # Posted as me on the card's issue, never as the app.
    mine = [
        write
        for write in _writes(page)
        if write["kind"] == "comment" and write["by"] == "octo-owner"
    ]
    assert len(mine) == 1, mine
    assert (mine[0]["number"], mine[0]["body"]) == (61, said)

    # The read that followed took it: the card is queued with my words, and
    # the feature builds again.
    rows = cards.get_by_role("list", name="Cards of the feature").get_by_role(
        "listitem"
    )
    expect(rows.nth(0)).to_contain_text("Queued")
    expect(_feature_header(page)).to_contain_text("Building")
    expect(rows.nth(0)).to_contain_text("You sent it back once, from pull request #")
    expect(rows.nth(0)).to_contain_text(said)
    _look(page, "devflow-feature-card-sent-back")

    # The fake worker takes it next, on a new branch from the feature's, and
    # it is building.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert (taken.json()["card"], taken.json()["branch"]) == (
        61,
        "devflow/61-read-the-sub-issues-2",
    )
    page.reload()
    rows = (
        page.get_by_role("article", name="Cards")
        .get_by_role("list", name="Cards of the feature")
        .get_by_role("listitem")
    )
    expect(rows.nth(0)).to_contain_text("Building")
    expect(_feature_header(page)).to_contain_text("Building")


def test_a_finished_feature_gets_its_pull_request(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A labelled feature of one card, and the project's .devflow/project.json.
    world = one_repository()
    add_issue(world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61])
    add_issue(world, 61, "Bring main in")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61)])

    # The fake worker builds the one card into its own branch from the
    # feature's, with a passing check.
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 41, "output_tokens": 6113},
                    "num_turns": 23,
                },
                "duration_ms": 184213,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    assert ran.json()["card"] == 61

    # Meanwhile I push to main myself, and the project is read, so the watch
    # judges my push fine and the feature's branch is watched.
    pushed = page.request.post(
        "/devflow/api/fake/push",
        data={"repository": REPOSITORY, "branch": "main", "message": "Main moves on"},
        headers={"Origin": base_url},
    )
    assert pushed.status == 200, pushed.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # CI green and the reviewer's approve: the card lands in the feature's
    # branch, which ends the feature.
    _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))

    # The fake world holds main brought into the feature's branch by the app,
    # a merge commit, and then the feature's pull request into main.
    writes = _writes(page)
    brought = [write for write in writes if write["kind"] == "branch_merge"]
    assert len(brought) == 1, brought
    assert (brought[0]["by"], brought[0]["purpose"], brought[0]["method"]) == (
        APP_LOGIN,
        "merge",
        "merge",
    )
    assert (brought[0]["head"], brought[0]["base"]) == ("main", FEATURE_BRANCH)
    assert brought[0]["body"] == f"Bring main into {FEATURE_BRANCH}"
    opened = [
        write
        for write in writes
        if write["kind"] == "pull_request" and write.get("base") == "main"
    ]
    assert len(opened) == 1, opened
    assert writes.index(brought[0]) < writes.index(opened[0])
    pull = next(
        pull
        for pull in repository(page.request.get("/devflow/api/fake/world").json())[
            "pull_requests"
        ]
        if pull["number"] == opened[0]["number"]
    )
    assert (pull["author"], pull["state"], pull["draft"]) == (APP_LOGIN, "open", False)
    assert (pull["head_branch"], pull["base_branch"]) == (FEATURE_BRANCH, "main")
    assert pull["title"] == "The feature's branch"
    assert "\nCloses #60\n" in pull["body"]
    assert re.search(
        r"^- #61 Bring main in, landed in #\d+$", pull["body"], re.MULTILINE
    )

    # Read again, the watch finds both merges on the feature's branch fine.
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    workers = page.request.get(f"/devflow/api/projects/{project}/workers")
    assert workers.status == 200, workers.text()
    assert workers.json()["held"] is None

    # The feature's page says it is reviewed as a whole next, and links to its
    # pull request under its technical details.
    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Reviewing")
    expect(_current_step(page)).to_contain_text("Checked and reviewed")
    link = _technical(page).get_by_role("link", name=f"Pull request #{pull['number']}")
    expect(link).to_have_attribute("href", pull["url"])
    _look(page, "devflow-feature-pull-request")


def test_a_conflict_is_resolved_by_an_agent(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A labelled feature of one card, the project's .devflow/project.json, and
    # main conflicting with the feature's branch when it is brought in.
    world = one_repository()
    add_issue(world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61])
    add_issue(world, 61, "Bring main in")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    repository(world)["conflicts"] = [FEATURE_BRANCH]
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61)])

    # The fake worker builds the one card; meanwhile I push to main, and the
    # project is read, so the watch judges my push fine.
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 41, "output_tokens": 6113},
                    "num_turns": 23,
                },
                "duration_ms": 184213,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    pushed = page.request.post(
        "/devflow/api/fake/push",
        data={"repository": REPOSITORY, "branch": "main", "message": "Main moves on"},
        headers={"Origin": base_url},
    )
    assert pushed.status == 200, pushed.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # CI green and the reviewer's approve: the card lands, which ends the
    # feature, and bringing main in conflicts. Nothing is brought in, and the
    # feature is resolving, an agent's job.
    _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    assert [write for write in _writes(page) if write["kind"] == "branch_merge"] == []
    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Resolving a conflict")
    # The reason, straight under the header.
    expect(page.locator("main")).to_contain_text(
        "main conflicts with the feature's branch; an agent resolves it"
    )

    # The project's next read reads the feature's branch, so the conflict job
    # starts from its head. The fake worker takes it and answers a resolved
    # merge, a merge commit of main on the feature's branch, with its remerge
    # diff.
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    resolved = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 13 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 12, "output_tokens": 3400},
                    "num_turns": 9,
                },
                "duration_ms": 720000,
                "stderr": "",
                "remerge_diff": "diff --git a/README.md b/README.md\n",
            },
        },
        headers={"Origin": base_url},
    )
    assert resolved.status == 200, resolved.text()
    assert (resolved.json()["kind"], resolved.json()["card"]) == ("conflict", 60)
    assert resolved.json()["branch"] == FEATURE_BRANCH

    # The feature goes on as after a clean bringing in: its pull request into
    # main is opened, and it is reviewed as a whole next; the watch finds the
    # push fine.
    opened = [
        write
        for write in _writes(page)
        if write["kind"] == "pull_request" and write.get("base") == "main"
    ]
    assert len(opened) == 1, opened
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    workers = page.request.get(f"/devflow/api/projects/{project}/workers")
    assert workers.status == 200, workers.text()
    assert workers.json()["held"] is None

    # Its page shows the run that resolved it, newest first, after the reading
    # of its cards.
    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Reviewing")
    runs = _technical(page).get_by_role("article", name="Its own runs")
    expect(runs.locator("dt")).to_have_text(["Conflict", "Reading"])
    expect(runs.locator("dd").first).to_contain_text("Succeeded · ")
    _look(page, "devflow-feature-conflict-resolved")


def _published_feature(page: Page, base_url: str, devflow_world) -> tuple[str, int]:
    """A feature of one card, 61 under the parent 60, built, reviewed and
    landed by the fake worker while main moves on, so its end brings main in
    and opens its pull request; then read again, so its branch is watched at
    the merge and its whole review is the next job. The project's id and the
    feature's pull request."""
    # A labelled feature of one card, and the project's .devflow/project.json.
    world = one_repository()
    add_issue(world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61])
    add_issue(world, 61, "Review the whole feature")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61)])

    # The fake worker builds the one card; meanwhile I push to main, and the
    # project is read, so the watch judges my push fine.
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 41, "output_tokens": 6113},
                    "num_turns": 23,
                },
                "duration_ms": 184213,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    pushed = page.request.post(
        "/devflow/api/fake/push",
        data={"repository": REPOSITORY, "branch": "main", "message": "Main moves on"},
        headers={"Origin": base_url},
    )
    assert pushed.status == 200, pushed.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # CI green and the reviewer's approve: the card lands, which ends the
    # feature: main is brought in, and the feature's pull request opened.
    _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    opened = [
        write
        for write in _writes(page)
        if write["kind"] == "pull_request" and write.get("base") == "main"
    ]
    assert len(opened) == 1, opened
    pull = opened[0]["number"]

    # Read again, so the feature's branch is watched at the merge, and the
    # whole feature's review is the next job.
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    return project, pull


def _fake_job(
    page: Page, base_url: str, project: str, report: dict | None, check: dict | None
) -> dict:
    """The fake worker takes the project's next job and ends it with
    `report`, and `check` when a check ran; its answer."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": report,
                "failure": None,
                "check": check,
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 30, "output_tokens": 1200},
                    "num_turns": 11,
                },
                "duration_ms": 95000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    return ran.json()


def test_a_reviewed_feature_is_ready_for_me(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, pull = _published_feature(page, base_url, devflow_world)

    # The fake worker takes the next job, the whole feature's review, and
    # approves it.
    whole = _verdict(
        "approve",
        [
            {
                "blocking": False,
                "file": "devflow/src/DevFlow/Features/FeatureReady.cs",
                "line": 12,
                "what": "The card and the end both read the branch's head",
                "why": "One reader would do once the next card lands",
            }
        ],
    )
    whole["summary"] = (
        "The feature does what its parent asks, and its cards fit together."
    )
    reviewed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": whole,
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {
                    "usage": {"input_tokens": 30, "output_tokens": 1200},
                    "num_turns": 11,
                },
                "duration_ms": 95000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert reviewed.status == 200, reviewed.text()
    assert (reviewed.json()["kind"], reviewed.json()["card"]) == ("feature_review", 60)
    assert reviewed.json()["branch"] == FEATURE_BRANCH
    head = reviewed.json()["head_commit"]

    # Its copy is posted on the feature's pull request, by the app.
    posted = [
        write
        for write in _writes(page)
        if write["kind"] == "comment" and write["number"] == pull
    ]
    assert len(posted) == 1, posted
    assert posted[0]["by"] == APP_LOGIN
    assert posted[0]["body"].startswith(
        f"Review of the feature at {head[:7]}: approve\n"
    )

    # CI passes on the head; the next minute finds it ready, here as the fake
    # worker asks for work, which there is none of.
    _stage_ci(page, devflow_world, head, [check_run("ci")])
    asked = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert asked.status == 204, asked.text()

    # It shows under "Features ready for your review", with the review's
    # summary and the one decision the card marked for me.
    page.goto("/devflow")
    group = _queue(page).locator("li").filter(has_text="Feature ready to merge")
    expect(group).to_be_visible()
    item = _item(page, "The feature's branch")
    expect(item).to_contain_text("Ready for you")
    expect(item).to_contain_text(
        "The feature does what its parent asks, and its cards fit together."
    )
    decisions = item.get_by_role("list", name="At a glance").get_by_role("listitem")
    expect(decisions.nth(2)).to_have_text("Decisions1 for younot answered yet")
    expect(item.get_by_role("link", name="Open on GitHub")).to_have_attribute(
        "href", re.compile(rf"/pull/{pull}$")
    )
    _look(page, "devflow-feature-ready")

    # Its page shows the review, for the pull request's head.
    item.get_by_role("link", name="Open the feature").click()
    expect(page).to_have_url(re.compile(rf"/devflow/projects/{project}/features/60$"))
    feature = _feature_header(page)
    expect(feature).to_contain_text("Ready for you")
    reviews = _every_review_and_round(page)
    latest = reviews.locator(":scope > li").first
    expect(latest).to_contain_text(head[:7])
    expect(latest).to_contain_text("Approved")
    expect(latest).to_contain_text("For the pull request's head")
    expect(latest).to_contain_text("The card and the end both read the branch's head")
    _look(page, "devflow-feature-review")


def test_a_feature_is_fixed_after_its_review(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, _ = _published_feature(page, base_url, devflow_world)

    # The whole feature's review asks for changes: round 1 starts.
    changes = _verdict(
        "changes",
        [
            {
                "blocking": True,
                "file": "devflow/src/DevFlow/Features/FeatureReady.cs",
                "line": 12,
                "what": "The card and the end both read the branch's head",
                "why": "Two readers will drift apart",
            }
        ],
    )
    reviewed = _fake_job(page, base_url, project, changes, None)
    assert (reviewed["kind"], reviewed["card"]) == ("feature_review", 60)
    reviewed_head = reviewed["head_commit"]

    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Fixing")
    expect(page.locator("main")).to_contain_text(
        "Round 1 of 3: the review of the whole feature asked for changes; a fix runs next"
    )
    latest = _every_review_and_round(page).locator(":scope > li").first
    expect(latest).to_contain_text("The card and the end both read the branch's head")
    _look(page, "devflow-feature-fixing")

    # The fix is the next job, on the feature's branch, and leaves a new commit
    # there that Dev flow recorded as its own.
    fix = _fix_report()
    fix["replies"] = [
        {
            "to": "B1",
            "answer": "Fixed: one reader, in FeatureReady.",
        }
    ]
    fixed = _fake_job(
        page, base_url, project, fix, {"exit_code": 0, "output": "Tests: 13 passed"}
    )
    assert (fixed["kind"], fixed["card"], fixed["branch"]) == (
        "feature_fix",
        60,
        FEATURE_BRANCH,
    )
    assert fixed["head_commit"] != reviewed_head

    # Read again, so the watch finds the push its own; the new review reads the
    # fix's commit and approves it, and with CI green the feature is ready.
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    again = _fake_job(page, base_url, project, _verdict("approve"), None)
    assert (again["kind"], again["head_commit"]) == (
        "feature_review",
        fixed["head_commit"],
    )
    _stage_ci(page, devflow_world, again["head_commit"], [check_run("ci")])
    asked = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert asked.status == 204, asked.text()

    # Its page shows the round: the review that started it, the reply, the
    # commit it left and the review of it.
    page.reload()
    expect(_feature_header(page)).to_contain_text("Ready for you")
    expect(
        _technical(page)
        .get_by_role("article", name="Reviews and rounds")
        .get_by_role("img", name="Fix rounds: 1 of 3 used")
    ).to_be_visible()
    round_one = _every_review_and_round(page).get_by_role(
        "listitem", name="Round 1 of 3"
    )
    expect(round_one).to_contain_text(reviewed_head[:7])
    expect(round_one).to_contain_text("Fixed: one reader, in FeatureReady.")
    expect(round_one).to_contain_text(fixed["head_commit"][:7])
    expect(round_one).to_contain_text("the review of it approved it")


def test_i_send_the_whole_feature_back(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, pull = _published_feature(page, base_url, devflow_world)
    _fake_job(page, base_url, project, _verdict("approve"), None)

    # From the feature's page, with a comment.
    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Waiting for you")
    merging = page.get_by_role("main")
    merging.get_by_role("button", name="Send the whole feature back").click()
    said = "Read the branch's head in one place for the card and the end."
    merging.get_by_role(
        "textbox", name="What should the developer change in the whole feature?"
    ).fill(said)
    _look(page, "devflow-feature-send-back")
    merging.get_by_role("button", name="Send", exact=True).click()
    expect(page.get_by_text("Sent back feature #60")).to_be_visible()

    # Posted as me on the feature's pull request, never as the app.
    mine = [
        write
        for write in _writes(page)
        if write["kind"] == "comment" and write["by"] == "octo-owner"
    ]
    assert len(mine) == 1, mine
    assert (mine[0]["number"], mine[0]["body"]) == (pull, said)

    # The read that followed took it: the feature is being fixed, and its fix
    # is the next job, with my comment in its brief.
    expect(feature).to_contain_text("Fixing")
    expect(page.locator("main")).to_contain_text(
        "You commented on its pull request; a fix runs next"
    )
    fixed = _fake_job(
        page,
        base_url,
        project,
        _fix_report(),
        {"exit_code": 0, "output": "Tests: 13 passed"},
    )
    assert (fixed["kind"], fixed["card"]) == ("feature_fix", 60)


# Merging a feature into main, as the owner, from its item under "Features
# ready for your review" or from its page. See "Merging a feature" in
# devflow/README.md.


def _reviewed_feature(
    page: Page,
    base_url: str,
    devflow_world,
    whole: dict,
    titles: tuple[str, ...] = ("Merge the feature",),
    steps: tuple[str, ...] = (),
) -> tuple[str, int, str]:
    """A labelled feature of a card for each of `titles`, 61 onwards, one
    unless given, and after them one of my own steps for each of `steps`, carried to its end: each card built and landed in turn,
    only the first marking a decision for me, main brought in and the
    feature's pull request opened, its whole review answered `whole`, and CI
    green on its head, decided on the next minute. A verdict other than
    approve comes after every fix round is used, each a review asking for
    changes and its fix, so the feature waits for me, the one way one its
    review did not approve does. The project, the feature's pull request and
    its head."""
    numbers = [61 + at for at in range(len(titles))]
    world = one_repository()
    mine = [61 + len(titles) + at for at in range(len(steps))]
    add_issue(
        world,
        60,
        "The feature's branch",
        labels=["devflow"],
        sub_issues=numbers + mine,
    )
    for number, title in zip(numbers, titles, strict=True):
        add_issue(world, number, title)
    for number, title in zip(mine, steps, strict=True):
        add_issue(world, number, title, labels=["owner-task"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(number) for number in numbers])

    # The fake worker builds each card in turn, and each lands in the
    # feature's branch on CI green and the reviewer's approve; only the first
    # marks a decision for me. Before the last lands I push to main, and the
    # project is read, so the watch judges my push fine.
    for number in numbers:
        report = _report()
        if number != numbers[0]:
            report["decisions"] = [
                decision
                for decision in report["decisions"]
                if not decision["for_owner"]
            ]
        ran = page.request.post(
            "/devflow/api/fake/worker/run",
            data={
                "project_id": project,
                "result": {
                    "outcome": "succeeded",
                    "report": report,
                    "failure": None,
                    "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                    "auth_method": "oauth_token",
                    "usage": {
                        "usage": {"input_tokens": 41, "output_tokens": 6113},
                        "num_turns": 23,
                    },
                    "duration_ms": 184213,
                    "stderr": "",
                },
            },
            headers={"Origin": base_url},
        )
        assert ran.status == 200, ran.text()
        assert ran.json()["card"] == number, ran.json()
        if number == numbers[-1]:
            pushed = page.request.post(
                "/devflow/api/fake/push",
                data={
                    "repository": REPOSITORY,
                    "branch": "main",
                    "message": "Main moves on",
                },
                headers={"Origin": base_url},
            )
            assert pushed.status == 200, pushed.text()
        refreshed = page.request.post(
            f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
        )
        assert refreshed.status == 204, refreshed.text()
        _stage_ci(page, devflow_world, ran.json()["head_commit"], [check_run("test")])
        _fake_review(page, base_url, project, _verdict("approve"))
        if number != numbers[-1]:
            refreshed = page.request.post(
                f"/devflow/api/projects/{project}/refresh",
                headers={"Origin": base_url},
            )
            assert refreshed.status == 204, refreshed.text()

    # The last card landing ends the feature: main is brought in, and the
    # feature's pull request opened.
    opened = [
        write
        for write in _writes(page)
        if write["kind"] == "pull_request" and write.get("base") == "main"
    ]
    assert len(opened) == 1, opened
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # Short of an approve, the three fix rounds are used first: each review
    # asks for changes, its fix runs, and the project is read again so the
    # watch finds the fix's push its own.
    if whole["verdict"] != "approve":
        asked = _verdict(
            "changes",
            [
                {
                    "blocking": True,
                    "file": "devflow/src/DevFlow/Features/FeatureEnd.cs",
                    "line": 12,
                    "what": "The end reads the branch twice",
                    "why": "One read would do",
                }
            ],
        )
        for _ in range(3):
            asked_changes = _fake_job(page, base_url, project, asked, None)
            assert asked_changes["kind"] == "feature_review", asked_changes
            fixed = _fake_job(
                page,
                base_url,
                project,
                _fix_report(),
                {"exit_code": 0, "output": "Tests: 12 passed"},
            )
            assert fixed["kind"] == "feature_fix", fixed
            refreshed = page.request.post(
                f"/devflow/api/projects/{project}/refresh",
                headers={"Origin": base_url},
            )
            assert refreshed.status == 204, refreshed.text()

    # The fake worker takes the whole feature's review and answers `whole`.
    reviewed = _fake_job(page, base_url, project, whole, None)
    assert reviewed["kind"] == "feature_review", reviewed
    head = reviewed["head_commit"]

    # CI passes on the head; the next minute decides, here as the fake worker
    # asks for work, which there is none of.
    _stage_ci(page, devflow_world, head, [check_run("ci")])
    asked = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert asked.status == 204, asked.text()
    return project, opened[0]["number"], head


def test_a_features_flaky_ci_is_run_again(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """CI failing once on a feature's approved head is run again; it passes,
    the feature is ready, and its page says so among its own runs."""
    register_and_log_in(page, invite_code, base_url)
    project, _ = _published_feature(page, base_url, devflow_world)
    reviewed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _verdict("approve"),
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {"usage": {"input_tokens": 30, "output_tokens": 1200}},
                "duration_ms": 95000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert reviewed.status == 200, reviewed.text()
    assert reviewed.json()["kind"] == "feature_review"
    head = reviewed.json()["head_commit"]

    # CI fails on the head: the next minute runs it again, as the app.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure")],
    )
    _minute(page, base_url, project)
    reruns = [write for write in _writes(page) if write["kind"] == "rerun_failed_jobs"]
    assert [(write["run"], write["by"]) for write in reruns] == [(CI_RUN, APP_LOGIN)]

    # It passes on its second attempt, and the feature is ready.
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok")],
        [workflow_run(CI_RUN, "CI", "success", attempt=2)],
    )
    _minute(page, base_url, project)
    page.goto(f"/devflow/projects/{project}/features/60")
    runs = _technical(page).get_by_role("article", name="Its own runs")
    expect(runs).to_contain_text(
        f"CI failed on ci-ok at {head[:7]} and passed when Dev flow ran its failed"
        " jobs again: a check that fails only sometimes."
    )
    _look(page, "feature-ci-run-again-passed")


def test_a_feature_shows_why_its_ci_failed(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """CI failing twice on a feature's approved head: its page shows why with
    the head's CI in its merge card, and so does "Needs you"."""
    register_and_log_in(page, invite_code, base_url)
    project, _ = _published_feature(page, base_url, devflow_world)
    reviewed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _verdict("approve"),
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {"usage": {"input_tokens": 30, "output_tokens": 1200}},
                "duration_ms": 95000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert reviewed.status == 200, reviewed.text()
    head = reviewed.json()["head_commit"]
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure")],
        _failed_jobs(),
    )
    # With no fix round to give, it waits for me rather than go back to a
    # developer.
    _fix_rounds(page, base_url, project, 0, "fix_rounds_feature")
    _minute(page, base_url, project)
    _fails_for_good(page, base_url, devflow_world, project, head)

    page.goto(f"/devflow/projects/{project}/features/60")
    merging = page.get_by_role("list", name="The way to done")
    section = merging.get_by_role("region", name="Why CI failed")
    expect(section).to_be_visible()
    _assert_why_ci_failed(section)
    expect(
        _technical(page).get_by_role("article", name="Its own runs")
    ).to_contain_text(
        f"CI failed on ci-ok at {head[:7]}, and failed again when Dev flow ran its"
        " failed jobs again."
    )
    _look(page, "feature-ci-failed")

    # "Needs you" shows it in the item's detail, under why it waits.
    page.goto("/devflow")
    item = _item(page, "The feature's branch")
    expect(item).to_contain_text(
        "CI failed: ci-ok, again after Dev flow ran its failed jobs again; the fix"
        " rounds are used up"
    )
    _assert_why_ci_failed(item.get_by_role("region", name="Why CI failed"))
    assert_nothing_scrolls_sideways(page)


FEATURE_FLAKY = (
    "Not the feature's: TheListIsSortedByDate reads the clock, and fails only"
    " sometimes, near midnight. Run the job again, or give the test a fixed clock."
)


def test_a_feature_shows_what_its_developer_said_about_ci(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """CI failing for good on a feature's approved head, with one job's log:
    the feature goes back to a developer, told what failed, who finds it not
    the feature's, changes nothing and says why. The feature waits for me, and
    its page and "Needs you" show the answer under the job."""
    register_and_log_in(page, invite_code, base_url)
    project, _ = _published_feature(page, base_url, devflow_world)
    reviewed = _fake_job(page, base_url, project, _verdict("approve"), None)
    assert reviewed["kind"] == "feature_review", reviewed
    head = reviewed["head_commit"]

    # CI not run again, failing with the one job, whose log the next minute
    # reads, here as the fake worker asks for work: the feature goes back to a
    # developer, whose fix is handed what failed.
    _fix_rounds(page, base_url, project, False, "rerun_failed_ci")
    _stage_ci(
        page,
        devflow_world,
        head,
        [check_run("ci-ok", "failure")],
        [workflow_run(CI_RUN, "CI", "failure")],
        _failed_jobs()[1:],
    )
    report = _report()
    report["replies"] = [{"to": "F1", "answer": FEATURE_FLAKY}]
    fixed = _fake_fix(
        page, base_url, project, report, leave_no_commit=True, kind="feature_fix"
    )
    assert fixed["head_commit"] == head
    assert (
        "This is fix round 1 of 3: the feature was reviewed and approved"
        in fixed["brief"]
    )
    assert "### The CI that failed" in fixed["brief"]
    _minute(page, base_url, project)

    # Its page shows the answer under the job it answers, and nothing is
    # offered to merge while CI has failed there.
    page.goto(f"/devflow/projects/{project}/features/60")
    expect(
        page.get_by_text("CI failed: ci-ok; the developer changed nothing")
    ).to_be_visible()
    merging = page.get_by_role("list", name="The way to done")
    section = merging.get_by_role("region", name="Why CI failed")
    jobs = section.get_by_role("listitem")
    expect(jobs).to_have_count(1)
    expect(jobs).to_contain_text("dotnet (fodr)")
    expect(jobs).to_contain_text("The developer said")
    expect(jobs).to_contain_text(FEATURE_FLAKY)
    expect(merging.get_by_role("button", name=re.compile("^Merge into"))).to_have_count(
        0
    )
    _look(page, "feature-ci-answered")

    # "Needs you" shows it in the item's detail, under why it waits.
    page.goto("/devflow")
    item = _item(page, "The feature's branch")
    expect(item).to_contain_text("CI failed: ci-ok; the developer changed nothing")
    expect(item.get_by_role("region", name="Why CI failed")).to_contain_text(
        FEATURE_FLAKY
    )
    assert not [
        w for w in _writes(page) if w["kind"] == "merge" and w["by"] != APP_LOGIN
    ]
    assert_nothing_scrolls_sideways(page)


def test_the_board_shows_the_whole_feature(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A feature whose cards have landed, reviewed and green, is mine to
    merge: its cards are in Done, and its lane ends with the whole feature in
    Needs you, which leads to the feature's page and offers nothing. See "The
    whole feature" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    project, _, _ = _reviewed_feature(
        page,
        base_url,
        devflow_world,
        _verdict("approve"),
        titles=("Merge the feature", "Show the merge"),
    )

    page.goto(f"/devflow/projects/{project}")
    lane = page.get_by_role("region", name="Board", exact=True).get_by_role(
        "region", name="Feature #60", exact=True
    )
    # The state beside its title stays.
    expect(lane.locator("header")).to_contain_text("Ready for you")
    _board_column(page, "Done")
    done = _board_cell(page, "Feature #60", "Done").get_by_role(
        "listitem", include_hidden=True
    )
    expect(done).to_have_count(2)
    # The newest done first.
    expect(done).to_contain_text(["#62", "#61"])

    _board_column(page, "Needs you")
    whole = _board_cell(page, "Feature #60", "Needs you").get_by_role(
        "listitem", include_hidden=True
    )
    expect(whole).to_have_count(1)
    expect(whole).to_contain_text("The whole feature")
    expect(whole).to_contain_text("Approved. Merge it from Needs you")
    for name in ("Feature #60", "The whole feature"):
        expect(whole.get_by_role("link", name=name, exact=True)).to_have_attribute(
            "href", f"/devflow/projects/{project}/features/60"
        )
    expect(whole.get_by_role("button")).to_have_count(0)
    # It counts in its column, and nothing is in progress.
    if viewport == "desktop":
        columns = (
            page.get_by_role("region", name="Board", exact=True)
            .get_by_role("list", name="Columns")
            .get_by_role("listitem")
        )
        # Needs you is the project's number in the list: the feature to
        # merge and the decision 61 marked for me.
        expect(columns).to_have_text(
            ["Backlog0", "Queued0", "In progress0", "Needs you2", "Done2"]
        )
    _look(page, "board-whole-feature")

    # It leads to the feature's page.
    whole.get_by_role("link", name="The whole feature", exact=True).click()
    expect(page).to_have_url(re.compile(rf"/devflow/projects/{project}/features/60$"))


def test_i_merge_a_feature_into_main(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, pull, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve")
    )

    # From "Features ready for your review", Merge into main asks first,
    # naming the pull request and its commit.
    page.goto("/devflow")
    group = _queue(page).locator("li").filter(has_text="Feature ready to merge")
    item = _item(page, "The feature's branch")
    expect(item).to_contain_text("Ready for you")
    item.get_by_role("button", name="Merge into main").click()
    dialog = page.get_by_role("dialog", name="Merge feature #60 into main?")
    expect(dialog).to_be_visible()
    expect(dialog).to_contain_text(f"Pull request #{pull}")
    expect(dialog.locator("code")).to_have_text(head[:7])
    expect(dialog).to_contain_text("The review approved this commit.")
    expect(dialog).to_contain_text("Merging confirms 1 decision you have not answered.")
    dialog.get_by_role("button", name="Merge").click()

    # Merged as me: the fake world holds my merge of its pull request, a merge
    # commit naming the head that was shown, and the item is gone.
    expect(page.get_by_text("Merged feature #60")).to_be_visible()
    expect(
        group.get_by_role("link", name=re.compile("^The feature's branch "))
    ).to_have_count(0)
    # A person's merges, with no key's purpose: the app's merge of the card into
    # the feature's branch is not among them.
    merges = [
        write
        for write in _writes(page)
        if write["kind"] == "merge" and "purpose" not in write
    ]
    assert merges == [
        {
            "kind": "merge",
            "repository": REPOSITORY,
            "number": pull,
            "commit": head,
            "method": "merge",
            "body": None,
            "by": OWNER_LOGIN,
        }
    ], merges
    assert _staged_pull(page, pull)["state"] == "merged"

    # Its page says it is merged, and offers the merge no more.
    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Merged")
    expect(page.get_by_role("button", name="Merge into main")).to_have_count(0)
    _look(page, "devflow-feature-merged")


def test_a_feature_is_followed_to_done(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A feature's page says how far it is from done, and its one button is on
    the current step: I answer its last decision, merge it, and do my step
    after it, each from the step that is current, until every step is done."""
    register_and_log_in(page, invite_code, base_url)
    project, pull, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve"), steps=("Tell the family",)
    )
    feature_page = f"/devflow/projects/{project}/features/60"

    # Built and approved, with one decision left: "Your decisions" is current,
    # with Answer the next one, and the merge beside it as a secondary.
    page.goto(feature_page)
    expect(_feature_header(page)).to_contain_text(
        "Built and approved. 1 decision is left before you can merge it."
    )
    steps = _way(page)
    expect(steps).to_have_count(5)
    expect(steps.nth(4)).to_contain_text("Tell the family")
    expect(steps.nth(4)).to_contain_text("Can start when the feature is merged")
    current = _current_step(page)
    expect(current).to_contain_text("Your decisions")
    expect(current).to_have_attribute("data-holder", "you")
    _look(page, "feature-decisions")
    current.get_by_role("button", name="Answer the next one").click()

    # The decision's page, where it is answered.
    expect(page.get_by_role("heading", name=ASKED, level=1)).to_be_visible()
    page.get_by_role("button", name="Keep the agent's choice").click()
    expect(page.get_by_role("article", name="Your answer")).to_contain_text(
        "You kept the agent's choice."
    )

    # Back on the feature, merging is the current step and its one button.
    page.goto(feature_page)
    current = _current_step(page)
    expect(current).to_contain_text("Merge into main")
    expect(_feature_header(page)).to_contain_text(
        "Built and approved. It is ready for you to merge into main."
    )
    primaries = [
        button.inner_text()
        for button in page.get_by_role("button").all()
        if button.is_visible()
        and re.search(r"(^|\s)_?primary", button.get_attribute("class") or "")
    ]
    assert primaries == ["Merge into main"], primaries
    _look(page, "feature-ready")
    current.get_by_role("button", name="Merge into main").click()
    dialog = page.get_by_role("dialog", name="Merge feature #60 into main?")
    expect(dialog).to_contain_text(f"Pull request #{pull}")
    expect(dialog.locator("code")).to_have_text(head[:7])
    dialog.get_by_role("button", name="Merge").click()
    expect(page.get_by_text("Merged feature #60")).to_be_visible()

    # Merged, my step after it is current, with Show me how.
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.goto(feature_page)
    current = _current_step(page)
    expect(current).to_contain_text("Tell the family")
    expect(steps.nth(3)).to_have_attribute("data-state", "done")
    expect(_feature_header(page)).to_contain_text(
        "Merged into main. One step is left for you: Tell the family."
    )
    _look(page, "feature-merged")
    current.get_by_role("button", name="Show me how").click()

    # The step's page, where it is marked done.
    expect(page.get_by_role("heading", name="Tell the family", level=1)).to_be_visible()
    page.get_by_role("article", name="Tell the family").get_by_role(
        "button", name="Mark as done"
    ).click()
    expect(page.get_by_text("This no longer needs you.")).to_be_visible(timeout=15_000)

    # Every step done, and nothing current.
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.goto(feature_page)
    expect(_feature_header(page)).to_contain_text(
        "Merged into main, and every step is done."
    )
    expect(
        page.get_by_role("list", name="The way to done").locator(
            ':scope > li[data-state="done"]'
        )
    ).to_have_count(5)
    expect(_current_step(page)).to_have_count(0)


def test_a_feature_merge_says_what_it_does_while_github_is_slow(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, _pull, _head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve")
    )

    # The merge is held until the test lets it through, as an answer that
    # takes as long as GitHub likes; the dialog's own read is not.
    held: list[Route] = []

    def hold(route: Route) -> None:
        if route.request.method == "POST":
            held.append(route)
        else:
            route.continue_()

    page.route(f"**/devflow/api/projects/{project}/features/60/merge", hold)
    page.goto(f"/devflow/projects/{project}/features/60")
    merging = page.get_by_role("article", name="The way to done")
    merging.get_by_role("button", name="Merge into main").click()
    dialog = page.get_by_role("dialog", name="Merge feature #60 into main?")
    expect(dialog).to_be_visible()
    dialog.get_by_role("button", name="Merge").click()

    # While held: "Merging…" in the dialog, which Escape does not close.
    busy = dialog.get_by_role("button", name="Merging…")
    expect(busy).to_have_attribute("aria-busy", "true")
    page.keyboard.press("Escape")
    expect(dialog).to_be_visible()
    expect(busy).to_be_visible()
    assert len(held) == 1
    page.evaluate("document.fonts.ready.then(() => null)")
    capture(page, "feature-merging")

    # Let through, GitHub merges and the route answers at once. The page's
    # reads of the feature are held now, so it shows "Updating…" on the
    # button, which cannot be pressed, until the result shows.
    reads: list[Route] = []
    page.route(
        f"**/devflow/api/projects/{project}/features/60",
        lambda route: reads.append(route),
    )
    with page.expect_response(
        lambda answer: (
            answer.url.endswith("/features/60/merge")
            and answer.request.method == "POST"
        )
    ) as answered:
        held[0].continue_()
    assert answered.value.status == 204
    expect(dialog).to_have_count(0)
    updating = merging.get_by_role("button", name="Updating…")
    expect(updating).to_have_attribute("aria-disabled", "true")
    expect(page.get_by_text("Merged feature #60")).to_have_count(0)
    _look(page, "feature-updating")

    # The reads let through, the page ends as merged, with its toast.
    page.unroute(f"**/devflow/api/projects/{project}/features/60")
    for route in reads:
        route.continue_()
    expect(page.get_by_text("Merged feature #60")).to_be_visible()
    expect(_feature_header(page)).to_contain_text("Merged")
    expect(page.get_by_role("button", name="Merge into main")).to_have_count(0)
    expect(page.get_by_role("alert")).to_have_count(0)


def test_project_board_shows_its_lanes(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A finished feature: built, reviewed and merged into main as me.
    project, _, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve")
    )
    merged = page.request.post(
        f"/devflow/api/projects/{project}/features/60/merge",
        data={"head_commit": head},
        headers={"Origin": base_url},
    )
    assert merged.ok, merged.text()

    # Then a feature to build, a feature not started with a step of mine that
    # waits for its other issue, and cards on their own: one held, a step of
    # mine nothing blocks, and one a stranger wrote.
    world = page.request.get("/devflow/api/fake/world").json()
    add_issue(world, 70, "Dev flow: the board", labels=["devflow"], sub_issues=[71, 72])
    add_issue(world, 71, "The board's route")
    add_issue(world, 72, "The board on the project page")
    add_issue(world, 80, "Dev flow: the platform moves over", sub_issues=[81, 82])
    add_issue(world, 81, "The setup run tries its recipe")
    add_issue(world, 82, "Release Dev flow", labels=["owner-task"], blocked_by=[81])
    add_issue(
        world, 90, "Search on the Projects tab", labels=["devflow", "devflow-hold"]
    )
    add_issue(world, 91, "Change the branch protection", labels=["owner-task"])
    add_issue(
        world, 92, "Add page analytics", author="octo-stranger", labels=["devflow"]
    )
    devflow_world(world)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    # The feature is read, and its first card built.
    _fake_read(page, base_url, project, [_ready(71), _ready(72)])
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    assert taken.json()["card"] == 71

    page.goto(f"/devflow/projects/{project}")
    board = page.get_by_role("region", name="Board", exact=True)
    expect(board).to_be_visible()

    # The five columns with their counts, the finished feature's card among
    # Done's: the header row on desktop, a tab per column on phone; and the
    # summary line says the same counts.
    if viewport == "desktop":
        columns = board.get_by_role("list", name="Columns").get_by_role("listitem")
        expect(columns).to_have_text(
            ["Backlog3", "Queued4", "In progress1", "Needs you1", "Done2"]
        )
    else:
        tabs = board.get_by_role("tablist", name="Columns").get_by_role("tab")
        expect(tabs).to_have_text(
            ["Backlog 3", "Queued 4", "In progress 1", "Needs you 1", "Done 2"]
        )
        expect(board.get_by_role("list", name="Columns")).to_be_hidden()
    expect(
        page.get_by_text(
            "11 cards: 1 being built, 1 needs you, 4 queued, 3 in backlog, 2 done."
        )
    ).to_be_visible()

    # The lanes with work left: the feature being built, the one not
    # started, and the cards on their own; the finished one is in the list
    # under them.
    lanes = board.get_by_role("region")
    expect(lanes).to_have_count(3)
    expect(lanes.nth(0)).to_have_attribute("aria-label", "Feature #70")
    expect(lanes.nth(1)).to_have_attribute("aria-label", "Feature #80")
    expect(lanes.nth(2)).to_have_attribute("aria-label", "On their own")

    # The feature being built: its title linking to its page, its state and
    # its steps; its first card in progress, the second queued after it. On
    # phone a column it has cards in is chosen, so its lane shows.
    _board_column(page, "In progress")
    building = lanes.nth(0)
    expect(building.get_by_role("link", name="Dev flow: the board")).to_have_attribute(
        "href", f"/devflow/projects/{project}/features/70"
    )
    expect(building.locator("header")).to_contain_text("Building")
    expect(building.get_by_role("img", name="0 of 2 merged")).to_be_visible()
    first = _board_cell(page, "Feature #70", "In progress")
    expect(first).to_contain_text("#71")
    expect(first).to_contain_text("Building")
    expect(first.get_by_role("link", name="#71")).to_have_attribute(
        "href", f"/devflow/projects/{project}/cards/71"
    )
    second = _board_cell(page, "Feature #70", "Queued")
    expect(second).to_contain_text("#72")
    expect(second).to_contain_text("Waits for #71, earlier in the feature")

    # The feature not started: its issue in Backlog, and last the whole
    # feature, waiting for its cards.
    _board_column(page, "Backlog")
    expect(lanes.nth(1).locator("header")).to_contain_text("Not started")
    backlog = _board_cell(page, "Feature #80", "Backlog")
    expect(backlog.get_by_role("listitem")).to_have_count(2)
    expect(backlog.get_by_role("listitem").last).to_contain_text("Waits for its cards")
    expect(_board_card(page, 81)).to_contain_text("Not started")
    # An issue that is no card links to GitHub, having no card's page.
    expect(_board_card(page, 81).get_by_role("link", name="#81")).to_have_attribute(
        "href", "https://github.com/Adamniels/Personal-platform/issues/81"
    )
    # My step, blocked by that issue, cannot be done yet, so it is in Queued,
    # not in Needs you.
    _board_column(page, "Queued")
    step = _board_cell(page, "Feature #80", "Queued")
    expect(step).to_contain_text("#82")
    expect(step).to_contain_text("Waits for The setup run tries its recipe")
    expect(step).to_contain_text("Your step")

    # The finished feature: a row of "Finished features (1)" under the
    # lanes, folded, with its title and Merged and its date.
    finished = board.locator("details")
    expect(finished.locator("summary")).to_have_text("Finished features (1)")
    expect(finished).not_to_have_attribute("open", "")
    finished.locator("summary").click()
    row = finished.get_by_role("listitem")
    expect(row).to_contain_text("The feature's branch")
    expect(row).to_contain_text(re.compile(r"Merged · \d{1,2} [A-Z][a-z]{2}"))
    expect(row.get_by_role("link")).to_have_attribute(
        "href", f"/devflow/projects/{project}/features/60"
    )
    # From the top, so the fixed menu sits where it does in the other pictures.
    page.evaluate("window.scrollTo(0, 0)")
    capture(page, "board-finished-features")
    finished.locator("summary").click()

    # The cards on their own: held in Queued, my step that nothing blocks in
    # Needs you with the accent outline, the stranger's in Backlog.
    held = _board_cell(page, "On their own", "Queued")
    expect(held).to_contain_text("#90")
    expect(held).to_contain_text("Held")
    mine = _board_cell(page, "On their own", "Needs you")
    expect(mine).to_contain_text("Nothing blocks it")
    expect(mine).to_contain_text("Your step")
    accent_border = page.evaluate(
        """() => {
            const probe = document.createElement("div");
            probe.style.borderTopColor = "var(--accent-border)";
            document.body.append(probe);
            const colour = getComputedStyle(probe).borderTopColor;
            probe.remove();
            return colour;
        }"""
    )
    expect(_board_card(page, 91)).to_have_css("border-top-color", accent_border)
    ignored = _board_cell(page, "On their own", "Backlog")
    expect(ignored).to_contain_text("Ignored")
    expect(ignored).to_contain_text("octo-stranger is not a trusted account")

    # Workers and Settings are tabs, not under the board.
    expect(page.get_by_role("article", name="Workers", exact=True)).to_have_count(0)
    expect(page.get_by_role("tablist", name="Project")).to_be_visible()
    # On phone the picture is of Needs you, the column chosen first.
    _board_column(page, "Needs you")
    _look(page, "devflow-board")


def test_project_board_never_scrolls_sideways(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # Long titles without a space in every place a title shows: a feature's
    # lane, its cards, and the cards on their own.
    long = "Averyveryverylongtitlewithoutanyspaceatallthatmustwrapsomewhere" * 2
    world = one_repository()
    add_issue(world, 40, f"Feature {long}", sub_issues=[41, 42])
    add_issue(world, 41, f"Card {long}")
    add_issue(world, 42, f"Step {long}", labels=["owner-task"], blocked_by=[41])
    for number in range(50, 55):
        add_issue(world, number, f"Own {number} {long}", labels=["devflow"])
    add_issue(world, 55, f"Mine {long}", labels=["owner-task"])
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    page.evaluate("document.fonts.ready.then(() => null)")
    # The page is no wider than the window, and nothing in it scrolls
    # sideways, with each long card shown; on phone, in its own column.
    for number, column in ((41, "Backlog"), (55, "Needs you")):
        _board_column(page, column)
        expect(_board_card(page, number)).to_be_visible()
        wide = page.evaluate(
            "() => [document.documentElement.scrollWidth, window.innerWidth]"
        )
        assert wide[0] <= wide[1], wide
        assert_nothing_scrolls_sideways(page)


ELEVEN_CARDS = (
    "Features and their cards",
    "The feature's branch, made once",
    "Watching a feature's branch",
    "A card lands in its feature",
    "The feature's page",
    "Bringing main in",
    "Resolving a conflict",
    "Reviewing the whole feature",
    "Fixing a feature",
    "Merging a feature into main",
    "Sending a card back",
)


def test_a_feature_page_puts_its_way_to_done_first(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project, pull, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve"), titles=ELEVEN_CARDS
    )

    # The header: its path, the title with its state, and its line, what the
    # current step is about.
    page.goto(f"/devflow/projects/{project}/features/60")
    expect(
        page.get_by_role("heading", name="The feature's branch", exact=True, level=1)
    ).to_be_visible()
    expect(_path(page).get_by_role("listitem")).to_have_text(
        ["Projects", f"/{NAME}", "/The feature's branch"]
    )
    expect(_feature_header(page)).to_contain_text(
        "Built and approved. 1 decision is left before you can merge it."
    )

    # The way to done first, the cards and the decisions beside it, under it
    # on phone.
    way = page.get_by_role("article", name="The way to done")
    wants = page.get_by_role("article", name="What the agents want you to know")
    cards = page.get_by_role("article", name="Cards")
    steps = _way(page)
    expect(steps).to_have_count(4)
    expect(steps.nth(0)).to_contain_text("11 of 11 cards are in")
    expect(steps.nth(1)).to_contain_text("CI passed, and the review approved it.")
    expect(steps.nth(2)).to_contain_text("1 of 1 is left")
    expect(_current_step(page)).to_contain_text("Your decisions")
    expect(steps.nth(3)).to_contain_text(
        "Merging confirms 1 decision you have not answered."
    )
    boxes = [box.bounding_box() for box in (way, cards, wants)]
    if viewport == "phone":
        tops = [box["y"] for box in boxes]
        assert tops == sorted(tops), tops
    else:
        assert boxes[1]["x"] > boxes[0]["x"] + boxes[0]["width"] - 1, boxes
        assert boxes[2]["y"] > boxes[1]["y"], boxes

    # Exactly one primary on the page: Answer the next one, with the merge
    # beside it as a secondary.
    primaries = [
        button.inner_text()
        for button in page.get_by_role("button").all()
        if button.is_visible()
        and re.search(r"(^|\s)_?primary", button.get_attribute("class") or "")
    ]
    assert primaries == ["Answer the next one"], primaries
    expect(steps.nth(3).get_by_role("button", name="Merge into main")).to_be_visible()

    # The one open decision, a row that opens its page, where it is answered.
    decision = wants.get_by_role("list", name="Decisions for you").get_by_role(
        "listitem"
    )
    expect(decision).to_have_count(1)
    expect(decision).to_contain_text("#61 · Features and their cards")
    expect(decision).to_contain_text(ASKED)
    expect(decision).to_contain_text("Decide")
    expect(decision.get_by_role("button")).to_have_count(0)

    # The eleven cards in order, all landed, each with Send back under its
    # title, since the cards stand in the narrower column beside the way.
    expect(cards).to_contain_text("11 of 11 landed")
    expect(cards.get_by_role("img", name="Cards: 11 of 11 landed")).to_be_visible()
    rows = cards.get_by_role("list", name="Cards of the feature").get_by_role(
        "listitem"
    )
    expect(rows).to_have_count(len(ELEVEN_CARDS))
    for at, title in enumerate(ELEVEN_CARDS):
        row = rows.nth(at)
        expect(row).to_contain_text(f"#{61 + at}")
        expect(row).to_contain_text("Landed")
        expect(
            row.get_by_role("button", name=f"Send back #{61 + at}", exact=True)
        ).to_be_visible()

    # Folded under Technical details: the links, the head, the branch with
    # its command, and the review.
    technical = _technical(page)
    expect(technical.get_by_role("link", name=f"Pull request #{pull}")).to_be_visible()
    expect(technical).to_contain_text(head[:7])
    expect(technical.get_by_role("article", name="The branch")).to_contain_text(
        FEATURE_BRANCH
    )
    expect(
        technical.get_by_role("article", name="Reviews and rounds").get_by_role(
            "img", name="Fix rounds: 0 of 3 used"
        )
    ).to_be_visible()
    _look(page, "devflow-feature")


def test_merging_warns_when_the_review_did_not_approve(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    findings = [
        {
            "blocking": True,
            "file": "devflow/src/DevFlow/Features/FeatureEnd.cs",
            "line": 40,
            "what": "The end reads the cards twice",
            "why": "A card added between the reads is missed",
        },
        {
            "blocking": True,
            "file": "devflow/web/src/feature.tsx",
            "line": 120,
            "what": "The branch line says main for every project",
            "why": "A project whose default branch is trunk reads wrong",
        },
        {
            "blocking": False,
            "file": "devflow/README.md",
            "line": 3000,
            "what": "A sentence could be shorter",
            "why": "It reads twice",
        },
    ]
    project, pull, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("changes", findings)
    )

    # It waits for me, since the review asked for changes with every round
    # used, and CI passed, so Merge into main is offered on its page.
    page.goto(f"/devflow/projects/{project}/features/60")
    feature = _feature_header(page)
    expect(feature).to_contain_text("Waiting for you")
    expect(page.locator("main")).to_contain_text("Review rounds used up")
    page.get_by_role("article", name="The way to done").get_by_role(
        "button", name="Merge into main"
    ).click()

    # The confirmation says the review asked for changes and lists the open
    # findings, and counts the decision I have not answered.
    dialog = page.get_by_role("dialog", name="Merge feature #60 into main?")
    expect(dialog).to_contain_text(f"Pull request #{pull}")
    expect(dialog.get_by_text(head[:7], exact=True)).to_be_visible()
    expect(dialog).to_contain_text("The review asked for changes: 2 open findings")
    listed = dialog.get_by_role("list", name="Open findings")
    expect(listed.get_by_role("listitem")).to_have_count(2)
    expect(listed).to_contain_text("The end reads the cards twice")
    expect(listed).to_contain_text("devflow/web/src/feature.tsx:120")
    expect(dialog).not_to_contain_text("A sentence could be shorter")
    expect(dialog).to_contain_text("Merging confirms 1 decision you have not answered.")
    _look(page, "devflow-feature-merge-dialog")

    # Cancelled, nothing is merged by me.
    dialog.get_by_role("button", name="Cancel").click()
    expect(dialog).to_have_count(0)
    assert [
        write
        for write in _writes(page)
        if write["kind"] == "merge" and "purpose" not in write
    ] == []
    assert _staged_pull(page, pull)["state"] == "open"


def _png() -> bytes:
    """A real one by one PNG, so a page showing it shows a picture."""

    def chunk(kind: bytes, data: bytes) -> bytes:
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body))

    header = struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)
    pixels = zlib.compress(b"\x00\x2b\x6c\xb0")
    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", header)
        + chunk(b"IDAT", pixels)
        + chunk(b"IEND", b"")
    )


def _pass_the_check(worker, key: str, worker_id: str) -> None:
    """A worker on a version no check has passed is handed that check before
    anything else: it takes it and ends it passed, as a working recipe's
    worker does, so its next job is the one the test is about."""
    asked = worker.post(
        "/devflow/api/worker/jobs/next",
        data={"worker_id": worker_id},
        headers={"Authorization": f"Bearer {key}"},
    )
    assert asked.status == 200, asked.text()
    job = asked.json()
    assert (job["kind"], job["card"]) == ("check", None), job["kind"]
    result = worker.post(
        f"/devflow/api/worker/jobs/{job['job_id']}/result",
        data={
            "worker_id": worker_id,
            "outcome": "succeeded",
            "report": None,
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests  1 passed"},
            "branch": job["branch"],
            "head_commit": None,
            "auth_method": None,
            "usage": {},
            "duration_ms": 61000,
            "stderr": "",
        },
        headers={"Authorization": f"Bearer {key}"},
    )
    assert result.status == 204, result.text()


def test_a_project_is_checked_before_its_first_card(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A repository with its recipe and project.json on its default branch, and
    # one card the owner labelled.
    world = one_repository(name="Fodr")
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"])
    add_file(world, ".devflow/Dockerfile", RECIPE)
    add_file(
        world,
        ".devflow/project.json",
        json.dumps(
            {
                "version": 1,
                "check": CHECK,
                "start": "npm run dev",
                "url": "http://localhost:5173",
            }
        ).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # Setting up: its page shows the steps of setting it up in place of its
    # cards, the recipe read and nothing else done yet.
    page.reload()
    setup = page.get_by_role("article", name="Setting it up", exact=True)
    steps = setup.get_by_role("list", name="Setup steps").locator(":scope > li")
    expect(steps).to_have_count(6)
    expect(steps.nth(0)).to_have_attribute("data-state", "done")
    expect(steps.nth(0)).to_contain_text("The setup run")
    expect(steps.nth(1)).to_have_attribute("data-state", "done")
    expect(steps.nth(1)).to_contain_text("The recipe on the default branch")
    expect(steps.nth(2)).to_have_attribute("data-state", "current")
    # No setup run listed a value, so the values step is done.
    expect(steps.nth(3)).to_have_attribute("data-state", "done")
    expect(steps.nth(3)).to_contain_text("The values its tests need")
    expect(steps.nth(4)).to_have_attribute("data-state", "to-come")
    expect(steps.nth(5)).to_have_attribute("data-state", "to-come")
    expect(page.get_by_role("region", name="Board", exact=True)).to_have_count(0)
    assert (
        page.request.get(f"/devflow/api/projects/{project}/setup").json()["state"]
        == "setting_up"
    )

    # Its worker's first job is the check, which fails: nothing else is handed
    # out, and the page shows the output and Check again. The fake worker takes
    # the settings as accepted, as the owner saving them would; their step is
    # test_i_accept_the_proposed_settings'.
    output = "\n".join(
        ["> fodr@1.0.0 test", "> vitest run", ""]
        + [f" ✓ src/habit-{n}.test.ts (3 tests)" for n in range(1, 9)]
        + [" × src/list.test.ts > shows the empty state", "Tests  1 failed | 24 passed"]
    )
    failed = fake_check(page, base_url, project, 1, output)
    assert failed["kind"] == "check"
    assert failed["card"] is None
    nothing = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert nothing.status == 204, nothing.text()
    page.reload()
    check = setup.get_by_role("region", name="The newest check")
    expect(check.get_by_text("Failed", exact=True)).to_be_visible()
    expect(check.get_by_text("exited with 1", exact=False)).to_be_visible()
    expect(check.locator("pre")).to_contain_text("Tests  1 failed | 24 passed")
    expect(steps.nth(2)).to_have_attribute("data-state", "done")
    expect(steps.nth(3)).to_have_attribute("data-state", "done")
    expect(steps.nth(4)).to_have_attribute("data-state", "done")
    expect(steps.nth(5)).to_have_attribute("data-state", "current")
    expect(steps.nth(5).get_by_role("button", name="Check again")).to_be_visible()
    assert _axe_violations(page) == []
    capture(page, "devflow-project-first-check-failed")

    # Needs you lists it under Setup.
    waiting = page.request.get("/devflow/api/waiting").json()
    (listed,) = waiting["setup_projects"]
    assert listed["project_id"] == project
    assert listed["state"] == "setting_up"

    # Check again: the next check passes, and takes the project's address.
    setup.get_by_role("button", name="Check again").click()
    expect(
        setup.get_by_text(
            "Another check was asked for: the next worker on this version runs it."
        )
    ).to_be_visible()
    picture = _png()
    passed = fake_check(
        page,
        base_url,
        project,
        0,
        "Tests  25 passed",
        {"home-desktop": picture, "home-phone": picture},
    )
    assert passed["kind"] == "check"
    answered = page.request.get(f"/devflow/api/projects/{project}/setup").json()
    assert answered["state"] == "registered"
    assert [step["done"] for step in answered["steps"]] == [True] * 6
    shown = page.request.get(
        f"/devflow/api/projects/{project}/setup/checks/{answered['check']['id']}"
        "/pictures/home-desktop"
    )
    assert shown.status == 200
    assert shown.headers["content-type"] == "image/png"
    assert shown.body() == picture
    assert page.request.get("/devflow/api/waiting").json()["setup_projects"] == []

    # Registered: the labelled card is read next, and the page shows its cards.
    read = _fake_read(page, base_url, project, [_ready(CARD)])
    assert read["kind"] == "read"
    assert read["card"] == CARD
    page.reload()
    expect(page.get_by_role("region", name="Board", exact=True)).to_be_visible()
    expect(page.get_by_role("article", name="Setting it up", exact=True)).to_have_count(
        0
    )


def _setup_report(check_minutes: int | None = None) -> dict:
    """A setup run's report in its form, with two things it could not
    settle, proposing the longest check given, or none."""
    return {
        "summary": "Wrote a recipe with Postgres, and a check that starts it.",
        "proposed": {
            "preset": "guided",
            "why": "Its migrations are worth a look before they merge.",
            "paths": ["migrations/**"],
            "check_minutes": check_minutes,
        },
        "variables": [
            {"name": "STRIPE_TEST_KEY", "why": "The payment tests call Stripe."}
        ],
        "unsettled": [
            {
                "kind": "real_secret",
                "detail": "The export tests upload to the real bucket.",
            },
            {
                "kind": "containers_in_tests",
                "detail": "The integration tests start Redis with Testcontainers.",
            },
        ],
        "decisions": [],
        "replies": [],
        "handover": "The check starts Postgres before the tests.",
    }


TRIAL_COMMIT = "1234567890abcdef1234567890abcdef12345678"


def test_trial_runs_in_the_fake_world(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    """A trial of a commit that is not on the default branch: the fake worker,
    built from that commit's .devflow/, is handed its one check, that commit's
    own, and its result shows in the run's log and on the trial. See "Trying a
    recipe" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    # The default branch's setup checks one thing; the commit tried, another.
    world = one_repository()
    with_setup(world)
    add_file(
        world,
        ".devflow/Dockerfile",
        b"ARG DEVFLOW_BASE\nFROM ${DEVFLOW_BASE}\nRUN apt-get install -y python3\n",
        branch=TRIAL_COMMIT,
    )
    add_file(
        world,
        ".devflow/project.json",
        json.dumps(
            {"version": 1, "check": "make trial-check", "start": "", "url": ""}
        ).encode(),
        branch=TRIAL_COMMIT,
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # A trial is asked for, as the slices after this one will: it waits.
    asked = page.request.post(
        "/devflow/api/fake/trials",
        data={"project_id": project, "commit": TRIAL_COMMIT},
        headers={"Origin": base_url},
    )
    assert asked.status == 200, asked.text()
    trial = asked.json()
    assert (trial["commit"], trial["state"]) == (TRIAL_COMMIT, "wanted")

    # The fake worker takes it as the trial's worker: a check of the commit,
    # whose check fails.
    output = "> make trial-check\npython3: found\n1 test failed"
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "trial": True,
            "for_check": True,
            "result": {
                "outcome": "succeeded",
                "report": None,
                "failure": None,
                "check": {"exit_code": 2, "output": output},
                "auth_method": None,
                "usage": {},
                "duration_ms": 42000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    assert ran.json()["kind"] == "check"
    assert ran.json()["card"] is None
    assert ran.json()["head_commit"] == TRIAL_COMMIT
    run = ran.json()["job_id"]

    # Its result shows in the run's log: the commit checked, the check's
    # lines, and how it exited.
    log = page.request.get(f"/devflow/api/projects/{project}/runs/{run}/log")
    assert log.status == 200, log.text()
    lines = [(line["kind"], line["text"]) for line in log.json()["lines"]]
    assert lines[0][0] == "system" and TRIAL_COMMIT in lines[0][1]
    assert [text for kind, text in lines if kind == "check"] == output.split("\n")
    assert lines[-1] == ("system", "The check exited with 2.")

    # And on the trial, stored against the commit.
    ended = page.request.get(f"/devflow/api/fake/trials/{trial['id']}").json()
    assert (ended["state"], ended["exit_code"], ended["output"]) == (
        "failed",
        2,
        output,
    )
    assert ended["worker"] == "devflow-fake-worker"


def _fake_trial(page: Page, base_url: str, project: str, **extra) -> dict:
    """The fake worker, built from the commit of the project's trial under
    way, takes that trial's check and passes it, unless `extra` says
    otherwise, as `keep_running` does. What it answered."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "trial": True, **extra},
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    return ran.json()


def _fake_setup(page: Page, base_url: str, project: str, report: dict) -> dict:
    """The fake worker, started from the base image with no recipe, takes
    the project's next setup job and ends it with `report`. What it
    answered."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "setup": True,
            "result": {
                "outcome": "succeeded",
                "report": report,
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {},
                "duration_ms": 61000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    return ran.json()


def test_a_project_is_set_up_by_an_agent(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A repository with no .devflow/ on its default branch; what its setup
    # run writes is staged on the setup's branch.
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE, branch="devflow/setup")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch="devflow/setup",
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # Its step shows why a setup run is due, and, placed on no machine, that
    # where its workers run is chosen first; no command to paste.
    page.reload()
    setup = page.get_by_role("article", name="Setting it up", exact=True)
    steps = setup.get_by_role("list", name="Setup steps").locator(":scope > li")
    expect(steps).to_have_count(6)
    expect(steps.nth(0)).to_have_attribute("data-state", "current")
    expect(steps.nth(0)).to_contain_text("The setup run")
    run = setup.get_by_role("region", name="The setup run")
    expect(run.get_by_text(".devflow/Dockerfile is missing.")).to_be_visible()
    expect(
        run.get_by_text(
            "Choose where its workers run, under Workers: its setup worker runs on"
            " the first machine you place it on."
        )
    ).to_be_visible()
    expect(run.get_by_text(re.compile("docker|dfw_|~/.devflow"))).to_have_count(0)

    # The fake worker's setup opens a pull request, which is reviewed, and
    # waits for me with what it could not settle.
    ran = _fake_setup(page, base_url, project, _setup_report())
    assert ran["kind"] == "setup"
    assert ran["branch"] == "devflow/setup"
    reviewed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "setup": True,
            "result": {
                "outcome": "succeeded",
                "report": _verdict("approve"),
                "failure": None,
                "check": None,
                "auth_method": "oauth_token",
                "usage": {},
                "duration_ms": 61000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert reviewed.status == 200, reviewed.text()
    assert reviewed.json()["kind"] == "review"
    page.reload()
    expect(run.get_by_text("Waits for you", exact=True)).to_be_visible()
    expect(
        run.get_by_role("link", name=re.compile(r"Pull request #\d+"))
    ).to_be_visible()
    unsettled = run.get_by_role("list", name="What it could not settle")
    expect(unsettled.get_by_role("listitem")).to_have_count(2)
    expect(unsettled.get_by_text("Needs a real secret")).to_be_visible()
    expect(unsettled.get_by_text("Its tests start containers")).to_be_visible()
    assert _axe_violations(page) == []
    capture(page, "devflow-project-setup-run")
    waiting = page.request.get("/devflow/api/waiting").json()
    (listed,) = waiting["setup_runs"]
    assert listed["project_id"] == project
    assert listed["state"] == "waiting_for_owner"

    # I merge it, and the next step is the value its tests need, the
    # settings taken as accepted by the fake worker; then a worker on the
    # recipe.
    run.get_by_role("button", name="Merge").click()
    expect(steps.nth(0)).to_have_attribute("data-state", "done")
    expect(steps.nth(1)).to_have_attribute("data-state", "done")
    expect(steps.nth(2)).to_have_attribute("data-state", "done")
    expect(steps.nth(3)).to_have_attribute("data-state", "current")
    expect(steps.nth(3)).to_contain_text("The values its tests need")
    expect(steps.nth(4)).to_have_attribute("data-state", "to-come")
    expect(steps.nth(4)).to_contain_text("A worker on the recipe")
    assert page.request.get("/devflow/api/waiting").json()["setup_runs"] == []


def test_setup_shows_its_trial(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A valid setup is tried before review: its step shows the trial while a
    worker built from its recipe runs the project's check, then how it ended,
    and only then its pull request. See "Setting up a project" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE, branch="devflow/setup")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch="devflow/setup",
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # The setup's run is valid: its head is tried, and no pull request opens.
    ran = _fake_setup(page, base_url, project, _setup_report())
    assert ran["kind"] == "setup"
    head = ran["head_commit"]
    answered = page.request.get(f"/devflow/api/projects/{project}/setup").json()
    assert answered["setup"]["state"] == "trying"
    assert answered["setup"]["trial"]["commit"] == head

    # The fake worker, built from the recipe at that head, takes the check
    # and keeps it running: the step says where and since when.
    taken = _fake_trial(page, base_url, project, keep_running=True)
    assert taken["kind"] == "check"
    page.reload()
    run = page.get_by_role("article", name="Setting it up", exact=True).get_by_role(
        "region", name="The setup run"
    )
    expect(run.get_by_text("Being tried", exact=True)).to_be_visible()
    trial = run.get_by_role("region", name="The trial")
    expect(
        trial.get_by_text(
            re.compile(r"^Trying the recipe on devflow-fake-worker since \d")
        )
    ).to_be_visible()
    expect(run.get_by_role("link", name=re.compile(r"Pull request"))).to_have_count(0)
    assert _axe_violations(page) == []
    capture(page, "devflow-setup-trial")

    # It passes: the step says so, and the pull request opens, saying it too.
    ended = _fake_trial(page, base_url, project)
    assert ended["job_id"] == taken["job_id"]
    page.reload()
    expect(
        trial.get_by_text(
            re.compile(r"^Tried on devflow-fake-worker: passed in \d+ min\.")
        )
    ).to_be_visible()
    expect(
        run.get_by_role("link", name=re.compile(r"Pull request #\d+"))
    ).to_be_visible()
    staged = page.request.get("/devflow/api/fake/world").json()
    (pull,) = repository(staged)["pull_requests"]
    assert "Tried on devflow-fake-worker: passed in" in pull["body"]


def test_a_stopped_setup_runs_again_on_my_comment(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    world = one_repository(name="Fodr")
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # The setup reaches its time limit with nothing pushed: it stops at once,
    # before it had a pull request, so there is nothing on GitHub to comment on.
    stopped = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "setup": True,
            "leave_no_commit": True,
            "result": {
                "outcome": "failed",
                "report": None,
                "failure": {
                    "reason": "The run reached its time limit, 90 minutes",
                    "in_card": True,
                    "timed_out": True,
                },
                "check": None,
                "auth_method": "oauth_token",
                "usage": {},
                "duration_ms": 5400000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert stopped.status == 200, stopped.text()
    assert stopped.json()["kind"] == "setup"
    (listed,) = page.request.get("/devflow/api/waiting").json()["setup_runs"]
    assert listed["state"] == "stopped"

    # Its step says why, and my comment from it runs it again.
    page.reload()
    run = page.get_by_role("article", name="Setting it up", exact=True).get_by_role(
        "region", name="The setup run"
    )
    expect(run.get_by_text("Stopped", exact=True)).to_be_visible()
    expect(run.get_by_text("reached its time limit", exact=False)).to_be_visible()
    expect(run.get_by_role("link", name=re.compile(r"Pull request"))).to_have_count(0)
    run.get_by_role("button", name="Comment to run again").click()
    run.get_by_label("A comment runs it again.").fill(
        "Give it more time: the test suite alone takes an hour."
    )
    assert _axe_violations(page) == []
    capture(page, "devflow-project-setup-stopped")
    run.get_by_role("button", name="Send").click()
    expect(run.get_by_text("Queued", exact=True)).to_be_visible()
    expect(run.get_by_text("You commented on it; it runs again next.")).to_be_visible()
    assert page.request.get("/devflow/api/waiting").json()["setup_runs"] == []


def _setup_result(report: dict) -> dict:
    """A setup job's result as its worker sends one: `report`, no check."""
    return {
        "outcome": "succeeded",
        "report": report,
        "failure": None,
        "check": None,
        "auth_method": "oauth_token",
        "usage": {},
        "duration_ms": 61000,
        "stderr": "",
    }


def test_i_accept_the_proposed_settings(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A repository with no .devflow/; what its setup run writes is staged on
    # the setup's branch.
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE, branch="devflow/setup")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch="devflow/setup",
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # The setup run proposes guided and its migrations, and is reviewed; the
    # fake worker leaves the settings for me in both runs.
    for result, kind in (
        (_setup_result(_setup_report(check_minutes=45)), "setup"),
        (_setup_result(_verdict("approve")), "review"),
    ):
        ran = page.request.post(
            "/devflow/api/fake/worker/run",
            data={
                "project_id": project,
                "setup": True,
                "settings_wait": True,
                "result": result,
            },
            headers={"Origin": base_url},
        )
        assert ran.status == 200, ran.text()
        assert ran.json()["kind"] == kind

    # While its pull request waits for me, the settings step is not offered:
    # it comes after the setup's pull request.
    page.reload()
    setup = page.get_by_role("article", name="Setting it up", exact=True)
    steps = setup.get_by_role("list", name="Setup steps").locator(":scope > li")
    expect(steps.nth(2)).to_contain_text("The settings")
    expect(steps.nth(2)).to_have_attribute("data-state", "to-come")
    run = setup.get_by_role("region", name="The setup run")
    expect(run.get_by_text("Waits for you", exact=True)).to_be_visible()
    expect(setup.get_by_role("region", name="The settings")).to_have_count(0)

    # I merge it, and the settings step waits with the proposal.
    run.get_by_role("button", name="Merge").click()
    expect(steps.nth(0)).to_have_attribute("data-state", "done")
    expect(steps.nth(2)).to_have_attribute("data-state", "current")
    step = setup.get_by_role("region", name="The settings")
    expect(step.get_by_text("Guided", exact=True)).to_be_visible()
    expect(
        step.get_by_text("Its migrations are worth a look before they merge.")
    ).to_be_visible()
    expect(
        step.get_by_role("list", name="Paths that wait for you").get_by_text(
            "migrations/**"
        )
    ).to_be_visible()
    expect(step.get_by_text("45 minutes", exact=True)).to_be_visible()
    assert _axe_violations(page) == []
    capture(page, "devflow-project-setup-settings")

    # I accept: the step is done, and the settings page shows the preset, the
    # path and the longest check it proposed.
    step.get_by_role("button", name="Accept").click()
    expect(steps.nth(2)).to_have_attribute("data-state", "done")
    expect(setup.get_by_role("region", name="The settings")).to_have_count(0)
    settings = _edit_settings(page)
    expect(
        settings.get_by_role("article", name="These settings").get_by_text(
            "Guided", exact=True
        )
    ).to_be_visible()
    expect(settings.get_by_label("Paths", exact=True)).to_have_value("migrations/**")
    expect(settings.get_by_label("Longest check, minutes")).to_have_value("45")
    saved = page.request.get(f"/devflow/api/projects/{project}/settings").json()
    assert saved["preset"] == "guided"
    assert saved["wait_paths"] == ["migrations/**"]
    assert saved["check_minutes"] == 45


def test_i_give_a_projects_values(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A repository with no .devflow/; what its setup run writes is staged on
    # the setup's branch.
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE, branch="devflow/setup")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch="devflow/setup",
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # The setup run lists one variable its tests need, and is reviewed; the
    # fake worker takes the settings as accepted.
    for result, kind in (
        (_setup_result(_setup_report()), "setup"),
        (_setup_result(_verdict("approve")), "review"),
    ):
        ran = page.request.post(
            "/devflow/api/fake/worker/run",
            data={"project_id": project, "setup": True, "result": result},
            headers={"Origin": base_url},
        )
        assert ran.status == 200, ran.text()
        assert ran.json()["kind"] == kind
    page.reload()
    setup = page.get_by_role("article", name="Setting it up", exact=True)
    setup.get_by_role("region", name="The setup run").get_by_role(
        "button", name="Merge"
    ).click()

    # The values step lists the one variable, with why, missing.
    steps = setup.get_by_role("list", name="Setup steps").locator(":scope > li")
    expect(steps.nth(3)).to_contain_text("The values its tests need")
    expect(steps.nth(3)).to_have_attribute("data-state", "current")
    values = setup.get_by_role("region", name="The values")
    rows = values.get_by_role("list", name="Values").get_by_role("listitem")
    expect(rows).to_have_count(1)
    expect(rows.nth(0)).to_contain_text("STRIPE_TEST_KEY")
    expect(rows.nth(0)).to_contain_text("The payment tests call Stripe.")
    expect(rows.nth(0).get_by_text("Missing", exact=True)).to_be_visible()

    # A value it did not list, which I add, does not do the step.
    values.get_by_role("button", name="Add a value").click()
    adding = values.get_by_role("form", name="Add a value")
    adding.get_by_label("Its name").fill("MAPS_TEST_KEY")
    adding.get_by_label("The value", exact=True).fill(MAPS_VALUE)
    adding.get_by_role("button", name="Give").click()
    expect(rows).to_have_count(2)
    expect(rows.nth(1)).to_contain_text("MAPS_TEST_KEY")
    expect(rows.nth(1).get_by_text("Given", exact=True)).to_be_visible()
    expect(steps.nth(3)).to_have_attribute("data-state", "current")
    assert _axe_violations(page) == []
    capture(page, "devflow-project-values")

    # I give the one it listed: the step is done.
    field = rows.nth(0).get_by_label("The value of STRIPE_TEST_KEY")
    expect(field).to_have_attribute("type", "password")
    field.fill(STRIPE_VALUE)
    rows.nth(0).get_by_role("button", name="Give").click()
    # The step is done, and closes to its one line: the worker is next.
    expect(steps.nth(3)).to_have_attribute("data-state", "done")
    expect(values).to_have_count(0)
    expect(steps.nth(4)).to_have_attribute("data-state", "current")

    # The page never shows a value again, nor does any route it reads.
    page.reload()
    expect(steps.nth(3)).to_have_attribute("data-state", "done")
    for value in (STRIPE_VALUE, MAPS_VALUE):
        assert value not in page.content()
    listed = page.request.get(f"/devflow/api/projects/{project}/values")
    assert listed.status == 200, listed.text()
    assert [(each["name"], each["asked"]) for each in listed.json()["values"]] == [
        ("STRIPE_TEST_KEY", True),
        ("MAPS_TEST_KEY", False),
    ]
    for path in (
        f"/devflow/api/projects/{project}/values",
        f"/devflow/api/projects/{project}/setup",
        "/devflow/api/projects",
        "/devflow/api/waiting",
    ):
        text = page.request.get(path).text()
        for value in (STRIPE_VALUE, MAPS_VALUE):
            assert value not in text, path


STRIPE_VALUE = "sk_test_throwaway-4f9a1c7e2b"
MAPS_VALUE = "maps-key-made-for-the-tests-71"


def test_i_send_a_failed_check_back(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A repository with its recipe and project.json on its default branch;
    # what the setup run sent back writes is staged on its branch.
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE)
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    add_file(
        world,
        ".devflow/Dockerfile",
        RECIPE + b"RUN apt-get install -y redis-server\n",
        branch="devflow/setup",
    )
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
        branch="devflow/setup",
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # Its check fails.
    output = (
        "> fodr@1.0.0 test\n"
        "> vitest run\n"
        " × src/cache.test.ts > connects to Redis\n"
        "Tests  1 failed | 24 passed"
    )
    failed = fake_check(page, base_url, project, 1, output)
    assert failed["kind"] == "check"

    # I send it back with a comment from the check.
    page.reload()
    setup = page.get_by_role("article", name="Setting it up", exact=True)
    check = setup.get_by_role("region", name="The newest check")
    expect(check.get_by_text("Failed", exact=True)).to_be_visible()
    check.get_by_role("button", name="Send back with a comment").click()
    comment = "The cache tests need Redis: install it and start it in the check."
    check.get_by_label("What should the setup do differently?").fill(comment)
    assert _axe_violations(page) == []
    capture(page, "devflow-project-check-failed")
    check.get_by_role("button", name="Send").click()
    run = setup.get_by_role("region", name="The setup run")
    expect(run.get_by_text("Queued", exact=True)).to_be_visible()
    expect(
        run.get_by_text("You sent the failed check back", exact=False)
    ).to_have_count(2)
    expect(check.get_by_role("button", name="Send back with a comment")).to_have_count(
        0
    )

    # The setup worker's run starts from the default branch with the output
    # and my comment in its brief, and its pull request opens.
    ran = _fake_setup(page, base_url, project, _setup_report())
    assert ran["kind"] == "setup"
    assert ran["branch"] == "devflow/setup"
    assert "## Sent back" in ran["brief"]
    assert "Tests  1 failed | 24 passed" in ran["brief"]
    assert comment in ran["brief"]
    # Valid, it is tried, and once that passed its pull request opens.
    assert _fake_trial(page, base_url, project)["kind"] == "check"
    page.reload()
    expect(
        run.get_by_role("link", name=re.compile(r"Pull request #\d+"))
    ).to_be_visible()
    expect(run.get_by_text("devflow/setup", exact=True)).to_be_visible()
    answered = page.request.get(f"/devflow/api/projects/{project}/setup").json()
    assert answered["setup"]["sent_back"] is True
    assert answered["setup"]["state"] == "reviewing"


# An item's detail, by kind: every kind in the same frame. See "What waits" in
# devflow/README.md.


def _claude_login_given(page: Page, base_url: str) -> None:
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()


def _read_card(page: Page, base_url: str, devflow_world, card: dict) -> str:
    """Connects a repository with one labelled card and its project.json,
    gives Dev flow a Claude login, and has the fake worker read the card as
    `card` says. The project's id."""
    world = one_repository()
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _claude_login_given(page, base_url)
    _read(page, base_url, project)
    _fake_read(page, base_url, project, [card])
    return project


def _a_waiting_card(page: Page, base_url: str, devflow_world) -> str:
    _built_card(page, base_url, devflow_world)
    return CARD_TITLE


def _a_feature(page: Page, base_url: str, devflow_world) -> str:
    """A feature whose review approved its head, with CI passed there, so
    it is ready and its merge is offered."""
    project, _ = _published_feature(page, base_url, devflow_world)
    reviewed = _fake_job(page, base_url, project, _verdict("approve"), None)
    assert reviewed["kind"] == "feature_review", reviewed
    _stage_ci(page, devflow_world, reviewed["head_commit"], [check_run("ci")])
    asked = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert asked.status == 204, asked.text()
    return "The feature's branch"


def _a_question_card(page: Page, base_url: str, devflow_world) -> str:
    _read_card(
        page,
        base_url,
        devflow_world,
        {"number": CARD, "outcome": "questions", "questions": QUESTIONS, "missing": []},
    )
    return CARD_TITLE


def _a_stopped_card(page: Page, base_url: str, devflow_world) -> str:
    project = _card_project(page, base_url, devflow_world)
    for _ in range(2):
        _fake_run(page, base_url, project, _failure(True, TURNS), leave_no_commit=True)
    return CARD_TITLE


def _a_card_stopped_by_me(page: Page, base_url: str, devflow_world) -> str:
    project = _card_project(page, base_url, devflow_world)
    _fake_run(page, base_url, project, _stopped_result())
    return CARD_TITLE


def _a_feature_stopped_by_me(page: Page, base_url: str, devflow_world) -> str:
    project, _ = _published_feature(page, base_url, devflow_world)
    held = _fake_run(page, base_url, project, _stopped_result())
    assert held["kind"] == "feature_review", held
    return "The feature's branch"


def _a_stopped_project(page: Page, base_url: str, devflow_world) -> str:
    devflow_world(one_repository())
    project = _connect_and_read(page, base_url)
    staged = page.request.get("/devflow/api/fake/world").json()
    add_activity(staged, 1, after=LANDED, at=LATER)
    devflow_world(staged)
    _read(page, base_url, project)
    return "Something landed on main that Dev flow did not put there"


def _a_decision(page: Page, base_url: str, devflow_world) -> str:
    _built_card(page, base_url, devflow_world, green=True)
    return ASKED


def _a_refused_card(page: Page, base_url: str, devflow_world) -> str:
    _read_card(page, base_url, devflow_world, _thin(CARD, THIN))
    return CARD_TITLE


def _a_failing_project(page: Page, base_url: str, devflow_world) -> str:
    project = _card_project(page, base_url, devflow_world)
    for failure in range(6):
        if failure > 0:
            ended = page.request.post(
                "/devflow/api/fake/end-wait",
                data={"project_id": project},
                headers={"Origin": base_url},
            )
            assert ended.status == 204, ended.text()
        _fake_run(page, base_url, project, _failure(False, LOGGED_OUT))
    return f"Dev flow cannot run {NAME}'s cards: {LOGGED_OUT}"


def _a_setup_item(page: Page, base_url: str, devflow_world) -> str:
    """A setup run that stopped before it had a pull request."""
    _open_project(page, base_url, devflow_world, one_repository())
    project = page.url.rsplit("/", 1)[1]
    _claude_login_given(page, base_url)
    _read(page, base_url, project)
    stopped = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "setup": True,
            "leave_no_commit": True,
            "result": {
                **_failure(True, "The run reached its time limit, 90 minutes"),
                "failure": {
                    "reason": "The run reached its time limit, 90 minutes",
                    "in_card": True,
                    "timed_out": True,
                },
                "duration_ms": 5400000,
            },
        },
        headers={"Origin": base_url},
    )
    assert stopped.status == 200, stopped.text()
    return f"{NAME}'s setup stopped"


# Each kind: how it is staged, how many primary buttons its detail has, and
# the screenshot it is captured as at desktop and phone width, if any.
DETAIL_KINDS = {
    "waiting-card": (_a_waiting_card, 1, "devflow-item-card"),
    "feature": (_a_feature, 1, "devflow-item-feature"),
    "question-card": (_a_question_card, 1, "devflow-item-questions"),
    "stopped-card": (_a_stopped_card, 1, "devflow-item-stopped"),
    "card-stopped-by-me": (_a_card_stopped_by_me, 1, None),
    "feature-stopped-by-me": (_a_feature_stopped_by_me, 1, None),
    "stopped-project": (_a_stopped_project, 1, None),
    "decision": (_a_decision, 0, None),
    "refused-card": (_a_refused_card, 0, None),
    "failing-project": (_a_failing_project, 0, None),
    "setup-item": (_a_setup_item, 0, None),
}

DETAIL_STYLE = """element => {
    const style = getComputedStyle(element);
    const family = value => value.split(",")[0].trim().replace(/^["']|["']$/g, "");
    const probe = document.createElement("div");
    document.body.append(probe);
    const token = (name, property) => {
        probe.style.setProperty(property, `var(${name})`);
        return getComputedStyle(probe).getPropertyValue(property);
    };
    const resolved = {
        heading: family(token("--font-heading", "font-family")),
        mono: family(token("--font-mono", "font-family")),
        ui: family(token("--font-ui", "font-family")),
        item: token("--text-item-size", "font-size"),
    };
    probe.remove();
    return {
        family: family(style.fontFamily),
        size: style.fontSize,
        transform: style.textTransform,
        weight: style.fontWeight,
        resolved,
    };
}"""


@pytest.mark.parametrize("kind", list(DETAIL_KINDS))
def test_every_item_kind_follows_the_detail_rule(
    page: Page, invite_code: str, base_url: str, devflow_world, kind: str
):
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)
    stage, primaries, shot = DETAIL_KINDS[kind]
    title = stage(page, base_url, devflow_world)

    for viewport in ("desktop", "phone") if shot else ("desktop",):
        page.set_viewport_size(VIEWPORTS[viewport])
        page.goto("/devflow")
        item = _item(page, title)
        expect(item).to_be_visible()

        # The title is the page's, an item's as it was written: the interface
        # font at the item size, above the item's card, whose heading is the
        # where line in the mono font, naming the repository.
        hero = page.get_by_role("heading", level=1, name=title)
        expect(hero).to_be_visible()
        where = item.get_by_role("heading", level=2).first
        expect(where).to_contain_text(f"{OWNER}/{NAME}")
        look = where.evaluate(DETAIL_STYLE)
        assert look["family"] == look["resolved"]["mono"], (kind, look)
        look = hero.evaluate(DETAIL_STYLE)
        assert look["family"] == look["resolved"]["ui"], (kind, look)
        assert look["size"] == look["resolved"]["item"], (kind, look)
        assert look["transform"] == "none", kind
        assert hero.bounding_box()["y"] < where.bounding_box()["y"], kind

        # Exactly one primary button where the kind acts, none where it
        # does not: a button of the primary kind, which has the accent fill
        # while it can be pressed.
        accent = page.evaluate(
            """() => {
                const probe = document.createElement("div");
                probe.style.backgroundColor = "var(--accent)";
                document.body.append(probe);
                const value = getComputedStyle(probe).backgroundColor;
                probe.remove();
                return value;
            }"""
        )
        filled = [
            button
            for button in item.get_by_role("button").all()
            if button.is_visible()
            and re.search(r"(^|\s)_?primary", button.get_attribute("class") or "")
        ]
        for button in filled:
            if button.is_enabled():
                assert (
                    button.evaluate("b => getComputedStyle(b).backgroundColor")
                    == accent
                ), (kind, button.inner_text())
        assert len(filled) == primaries, (kind, viewport, filled)

        page.evaluate("document.fonts.ready.then(() => null)")
        for check in (assert_headings_are_capitals, assert_nothing_scrolls_sideways):
            check(page)
        if shot:
            capture(page, shot)
        if shot and viewport == "phone":
            # The full page at phone width puts the sticky actions over the
            # tiles, so the detail from its where line down, as it is seen.
            item.locator(":scope > header").evaluate(
                "header => header.scrollIntoView({block: 'start'})"
            )
            page.screenshot(path=str(SCREENSHOTS / f"{shot}-detail-phone.png"))


def _fake_build(
    page: Page, base_url: str, project: str, usage: dict, cost: float | None = None
) -> dict:
    """The fake worker takes the project's next job, a card's build, and ends
    it succeeded with Claude's `usage` figures, and with `cost`, Claude
    Code's estimate in US dollars, when given. What it answered."""
    ran = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "succeeded",
                "report": _report(),
                "failure": None,
                "check": {"exit_code": 0, "output": "Tests: 12 passed"},
                "auth_method": "oauth_token",
                "usage": {"usage": usage, "num_turns": 23}
                | ({} if cost is None else {"total_cost_usd": cost}),
                "duration_ms": 184213,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert ran.status == 200, ran.text()
    return ran.json()


def _used(page: Page, base_url: str, project: str, days: dict[int, int]) -> None:
    """Gives the project a day of use for each entry of `days`, so many days
    before today and its tokens, through the fake, which copies the project's
    last finished run onto that day."""
    staged = page.request.post(
        "/devflow/api/fake/usage-history",
        data={
            "project_id": project,
            "days": [
                {"days_ago": ago, "tokens": tokens} for ago, tokens in days.items()
            ],
        },
        headers={"Origin": base_url},
    )
    assert staged.status == 204, staged.text()


def _stockholm_date(days_ago: int) -> date:
    """The day so many days before today in Dev flow's zone."""
    return datetime.now(ZoneInfo("Europe/Stockholm")).date() - timedelta(days=days_ago)


def _chart_day(days_ago: int) -> str:
    """`_stockholm_date` as the chart says it: "27 Nov"."""
    day = _stockholm_date(days_ago)
    return f"{day.day} {day.strftime('%b')}"


def test_usage_and_history(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    # A labelled feature of two cards, and the project's .devflow/project.json.
    world = one_repository()
    add_issue(
        world, 60, "The feature's branch", labels=["devflow"], sub_issues=[61, 62]
    )
    add_issue(world, 61, "Make the feature's branch")
    add_issue(world, 62, "Close a landed card's issue")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    _merges_by_itself(page, base_url, project)
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61), _ready(62)])

    def build(usage: dict) -> dict:
        return _fake_build(page, base_url, project, usage)

    # The fake worker builds the first card, with Claude's usage cache figures
    # and all: 41 + 18,204 + 6,113 = 24,358 tokens, 512,870 cache reads. CI
    # passes and the reviewer approves, 12 + 840 = 852 tokens, so it lands in
    # the feature's branch and the second card is built, 100 + 900 tokens.
    first = build(
        {
            "input_tokens": 41,
            "cache_creation_input_tokens": 18204,
            "cache_read_input_tokens": 512870,
            "output_tokens": 6113,
        }
    )
    assert first["card"] == 61
    _stage_ci(page, devflow_world, first["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    second = build({"input_tokens": 100, "output_tokens": 900})
    assert second["card"] == 62

    # The page, at its own address, over the last 30 days.
    page.goto("/devflow/usage")
    expect(page.get_by_role("heading", level=1)).to_have_text("Usage")
    expect(page.get_by_label("Period")).to_have_value("30d")
    show_tokens = page.get_by_role("switch", name="Show tokens")
    expect(show_tokens).not_to_be_checked()

    # The project's table, closed, then open with its feature, which opens into
    # its cards and its own runs, the reading among them.
    table = page.get_by_role("region", name=re.compile(r"^Usage of "))
    expect(table).to_have_count(1)
    rows = table.get_by_role("row")
    expect(rows).to_have_count(2)
    table.locator("tbody tr").first.get_by_role("button").click()
    table.get_by_role("button", name="Open #60 The feature's branch").click()
    expect(rows.nth(2)).to_contain_text("#60 The feature's branch")
    expect(rows.nth(3)).to_contain_text("#61 Make the feature's branch")
    expect(rows.nth(4)).to_contain_text("#62 Close a landed card's issue")
    expect(rows.nth(5)).to_contain_text("The feature's own runs")

    # Runs, agent time, fix rounds and sent back; no tokens until they are
    # asked for.
    expect(table).not_to_contain_text("25,210")
    if viewport == "desktop":
        expect(table.get_by_role("columnheader")).to_have_text(
            ["Name", "Runs", "Agent time", "Fix rounds", "Sent back"]
        )
        expect(rows.nth(3).get_by_role("cell").nth(1)).to_have_text("2")
    else:
        expect(rows.nth(3)).to_contain_text("2 runs")
    expect(page.get_by_text("Runs per day").first).to_be_visible()
    _looks_right(page)
    page.get_by_role("heading", level=1).hover()
    capture(page, "usage")

    # Tokens by the one definition, cache reads beside them, once shown: the
    # feature its cards' and its own together, each card its own runs, the
    # build and its review for the first. The browser remembers the switch.
    show_tokens.click()
    expect(show_tokens).to_be_checked()
    page.reload()
    expect(show_tokens).to_be_checked()
    table.locator("tbody tr").first.get_by_role("button").click()
    table.get_by_role("button", name="Open #60 The feature's branch").click()
    expect(page.get_by_text("Tokens per day").first).to_be_visible()
    expect(rows.nth(2)).to_contain_text("26,210")
    expect(rows.nth(2)).to_contain_text("512,870")
    expect(rows.nth(3)).to_contain_text("25,210")
    expect(rows.nth(3)).to_contain_text("512,870")
    expect(rows.nth(4)).to_contain_text("1,000")
    if viewport == "desktop":
        # Runs, agent time, then tokens, on desktop each in its own column.
        cells = rows.nth(3).get_by_role("cell")
        expect(cells.nth(1)).to_have_text("2")
        expect(cells.nth(3)).to_have_text("25,210")
    else:
        # On a phone, each row's numbers fold under its name.
        expect(rows.nth(3)).to_contain_text("2 runs")
        expect(rows.nth(3)).to_contain_text("25,210 tokens")
    expect(
        table.get_by_role("link", name="Make the feature's branch", exact=True)
    ).to_have_attribute("href", f"/devflow/projects/{project}/cards/61")
    expect(
        table.get_by_role("link", name="The feature's branch", exact=True)
    ).to_have_attribute("href", f"/devflow/projects/{project}/features/60")

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []
    # The pointer off the rows, on the page's title, so no row shows hovered.
    page.get_by_role("heading", level=1).hover()
    capture(page, "devflow-usage-tokens")

    # The period is in the address, and the last 7 days still has them.
    page.get_by_label("Period").select_option("7d")
    expect(page).to_have_url(re.compile(r"/devflow/usage\?period=7d$"))
    expect(page.get_by_role("region", name=re.compile(r"^Usage of "))).to_have_count(1)


def test_tokens_per_day(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """Under each project's table on Usage, its runs per day over the last 30
    days, and its tokens while "Show tokens" is on: two projects with a month
    of use, each day's tokens shown on hover and from the keyboard. See
    "Usage" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 61, "Make the feature's branch", labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _another_repository(world, FODR, "fodr", 12, "Dark mode")
    _open_project(page, base_url, devflow_world, world)
    platform = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, platform)
    fodr = _connect(page, base_url, FODR)

    # Each project's card is read and built today: 41 + 18,204 + 6,113 =
    # 24,358 tokens for Personal-platform's, 1,200 + 800 for fodr's.
    _fake_read(page, base_url, platform, [_ready(61)])
    assert (
        _fake_build(
            page,
            base_url,
            platform,
            {
                "input_tokens": 41,
                "cache_creation_input_tokens": 18204,
                "cache_read_input_tokens": 512870,
                "output_tokens": 6113,
            },
        )["card"]
        == 61
    )
    _fake_read(page, base_url, fodr, [_ready(12)])
    assert (
        _fake_build(page, base_url, fodr, {"input_tokens": 1200, "output_tokens": 800})[
            "card"
        ]
        == 12
    )

    # A month of use before today: Personal-platform most days, with days of
    # none between, its most 3 days ago; fodr now and then, its most 9 days
    # ago. The 99,999 of 30 days ago is a day before the 30, so never shown.
    _used(
        page,
        base_url,
        platform,
        {
            ago: tokens
            for ago, tokens in zip(
                range(1, 31),
                [
                    31_200,
                    18_400,
                    52_000,
                    0,
                    0,
                    27_900,
                    12_300,
                    40_100,
                    22_800,
                    9_600,
                    0,
                    0,
                    35_400,
                    28_100,
                    16_700,
                    44_900,
                    19_200,
                    0,
                    0,
                    30_300,
                    11_800,
                    25_600,
                    38_700,
                    14_400,
                    0,
                    0,
                    21_100,
                    33_300,
                    8_900,
                    99_999,
                ],
                strict=True,
            )
            if tokens
        },
    )
    _used(page, base_url, fodr, {2: 6_400, 9: 12_800, 16: 3_200, 23: 9_600, 29: 4_100})

    page.goto("/devflow/usage")
    platform_table = page.get_by_role("region", name="Usage of Personal-platform")
    expect(platform_table).to_be_visible()
    # The bars count runs until the page shows tokens.
    expect(
        page.get_by_role("img", name=re.compile(r"^Personal-platform: runs per day"))
    ).to_be_visible()
    page.get_by_role("switch", name="Show tokens").click()

    # A chart under each project's table, named for screen readers with its
    # highest day, 30 bars each, the first and last dates under them.
    chart = page.get_by_role(
        "img",
        name=f"Personal-platform: tokens per day, the last 30 days, most on {_chart_day(3)}, 52,000",
    )
    expect(chart).to_be_visible()
    other = page.get_by_role(
        "img",
        name=f"fodr: tokens per day, the last 30 days, most on {_chart_day(9)}, 12,800",
    )
    expect(other).to_be_visible()
    expect(chart.locator("[data-day]")).to_have_count(30)
    expect(other.locator("[data-day]")).to_have_count(30)
    table_box = platform_table.bounding_box()
    chart_box = chart.bounding_box()
    assert chart_box["y"] >= table_box["y"] + table_box["height"], (
        table_box,
        chart_box,
    )
    figure = page.locator("figure").filter(has=chart)
    expect(figure).to_contain_text("52,000")
    expect(figure).to_contain_text(_chart_day(29))
    expect(figure).to_contain_text(_chart_day(0))

    # Pointed at, the bar of 3 days ago shows its day and tokens.
    day = figure.get_by_role("slider", name="A day of Personal-platform's tokens")
    box = day.bounding_box()
    page.mouse.move(box["x"] + box["width"] * 26.5 / 30, box["y"] + box["height"] / 2)
    expect(figure).to_contain_text(f"{_chart_day(3)}: 52,000 tokens")
    expect(chart.locator("[data-active='true']")).to_have_attribute(
        "data-day", _stockholm_date(3).isoformat()
    )

    # From the keyboard: today's at focus, then the arrows move along the days.
    page.get_by_role("heading", level=1).hover()
    day.focus()
    expect(figure).to_contain_text(f"{_chart_day(0)}: 24,358 tokens")
    for _ in range(3):
        page.keyboard.press("ArrowLeft")
    expect(figure).to_contain_text(f"{_chart_day(3)}: 52,000 tokens")
    expect(day).to_have_attribute("aria-valuetext", f"{_chart_day(3)}: 52,000 tokens")
    page.keyboard.press("Home")
    expect(figure).to_contain_text(f"{_chart_day(29)}: 8,900 tokens")

    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    assert _axe_violations(page) == []

    # Shown with the day of most use pointed at.
    page.keyboard.press("End")
    for _ in range(3):
        page.keyboard.press("ArrowLeft")
    capture(page, "devflow-usage-per-day")


PAUSED_LINE = "The run under way finishes; nothing new starts."
EVERYTHING_PAUSED = "Everything is paused. Nothing new starts in any project."


def _project_card(page: Page, full_name: str) -> Locator:
    """The project's card on the Projects tab."""
    return page.get_by_role("region", name="Projects").get_by_role(
        "article", name=full_name
    )


def test_i_pause_a_project_and_continue_it(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """On a project's page I pause it: Pause turns to Continue, the badge
    Paused and its line show, and its card on the Projects tab says Paused;
    Continue clears both. See "The pages" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 7, "Show the plan's date in the header", labels=["devflow"])
    _open_project(page, base_url, devflow_world, world)
    project_page = page.url
    _read(page, base_url, project_page.rsplit("/", 1)[1])
    page.reload()
    full_name = f"{OWNER}/Personal-platform"
    header = page.locator("main header").filter(
        has=page.get_by_role("heading", name="Personal-platform", exact=True)
    )

    header.get_by_role("button", name="Pause", exact=True).click()
    expect(header.get_by_role("button", name="Continue", exact=True)).to_be_visible()
    expect(header.get_by_text("Paused", exact=True)).to_be_visible()
    expect(header.get_by_text(PAUSED_LINE, exact=False)).to_be_visible()
    holds = page.get_by_role("region", name="What holds its work back")
    expect(holds.get_by_text("you paused it", exact=False)).to_be_visible()
    _looks_right(page)
    capture(page, "devflow-project-paused")

    # Its card says so, as a badge, not a banner: I paused it myself.
    page.goto("/devflow/projects")
    card = _project_card(page, full_name)
    expect(card.get_by_text("Paused", exact=True)).to_be_visible()
    expect(card.get_by_text("you paused it", exact=False)).to_have_count(0)

    # Continue clears both.
    page.goto(project_page)
    header.get_by_role("button", name="Continue", exact=True).click()
    expect(header.get_by_role("button", name="Pause", exact=True)).to_be_visible()
    expect(header.get_by_text("Paused", exact=True)).to_have_count(0)
    expect(header.get_by_text(PAUSED_LINE, exact=False)).to_have_count(0)
    page.goto("/devflow/projects")
    expect(_project_card(page, full_name)).to_be_visible()
    expect(
        _project_card(page, full_name).get_by_text("Paused", exact=True)
    ).to_have_count(0)


def test_i_pause_everything(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """The switch on Running now pauses every project of mine and shows the
    strip under the heading on every tab, Needs you among them;
    Continue everything clears it. See "The pages" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 7, "Show the plan's date in the header", labels=["devflow"])
    _another_repository(world, FODR, "fodr", 12, "Dark mode")
    _open_project(page, base_url, devflow_world, world)
    _connect(page, base_url, FODR)

    page.goto("/devflow/running")
    switch = page.get_by_role("switch", name="Pause everything")
    expect(switch).not_to_be_checked()
    switch.click()
    expect(switch).to_be_checked()
    # Directly under the page's header.
    strip = page.locator("main > header + [role=status]").get_by_text(EVERYTHING_PAUSED)
    expect(strip).to_be_visible()
    # Next up says why fodr's card does not run. Its row alone: whether
    # Personal-platform's card is listed too depends on how far its read has
    # got, and it would say the same.
    next_up = page.get_by_role("table", name="Next up")
    fodr_row = next_up.get_by_role("row").filter(has_text="Dark mode")
    expect(
        fodr_row.get_by_text("Everything is paused: continue it").filter(visible=True)
    ).to_be_visible()

    # Every project of mine is held, both of them.
    listed = page.request.get("/devflow/api/projects").json()["projects"]
    assert [each["summary"]["workers"]["held"] for each in listed] == [
        "all_paused",
        "all_paused",
    ]
    _looks_right(page)
    capture(page, "devflow-everything-paused")

    # The strip is on Needs you too, with Continue everything.
    page.goto("/devflow")
    expect(strip).to_be_visible()
    page.get_by_role("button", name="Continue everything").click()
    expect(strip).to_have_count(0)
    page.goto("/devflow/running")
    expect(page.get_by_role("switch", name="Pause everything")).not_to_be_checked()
    expect(strip).to_have_count(0)


def test_i_give_a_project_a_schedule(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """On the settings page I choose "By schedule" and add "Night", Monday to
    Friday 22:00 to 06:00, and "Weekend", which I switch off; the project's
    page shows Night on, with when it runs next, and switching it off there
    says nothing runs. See "The pages" and "Schedules" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    _open_project(page, base_url, devflow_world)
    content = _edit_settings(page)
    card = content.get_by_role("article", name="When it runs", exact=True)
    expect(card.get_by_role("radio", name="Always")).to_be_checked()
    expect(card.get_by_text("Times are in Europe/Stockholm")).to_be_visible()

    # By schedule, saved at once.
    card.get_by_role("radio", name="By schedule").check()
    expect(card.get_by_role("radio", name="By schedule")).to_be_checked()
    expect(card.get_by_text("Saved.", exact=True)).to_be_visible()

    def add(name: str, days: list[str], start: str, end: str) -> None:
        card.get_by_role("button", name="Add a schedule").click()
        editor = card.get_by_role("form", name="A new schedule")
        editor.get_by_label("Name").fill(name)
        for day in days:
            editor.get_by_role("checkbox", name=day, exact=True).check()
        editor.get_by_label("From").fill(start)
        editor.get_by_label("To").fill(end)
        editor.get_by_role("button", name="Add", exact=True).click()
        expect(card.get_by_role("switch", name=name, exact=True)).to_be_checked()

    add("Night", ["Mon", "Tue", "Wed", "Thu", "Fri"], "22:00", "06:00")
    expect(card.get_by_text("Mon–Fri · 22:00–06:00")).to_be_visible()
    add("Weekend", ["Sat", "Sun"], "10:00", "14:00")
    weekend = card.get_by_role("switch", name="Weekend", exact=True)
    weekend.uncheck()
    expect(weekend).not_to_be_checked()
    # Disabled while it saves, so enabled again once Dev flow has it.
    expect(weekend).to_be_enabled()
    expect(card.get_by_text("Sat, Sun · 10:00–14:00")).to_be_visible()

    # Saved as Dev flow holds it, without the page's Save.
    project_id = page.url.split("/")[-2]
    saved = page.request.get(f"/devflow/api/projects/{project_id}/schedules").json()
    assert saved["runs_by"] == "schedule"
    assert [(each["name"], each["active"]) for each in saved["schedules"]] == [
        ("Night", True),
        ("Weekend", False),
    ]
    card.scroll_into_view_if_needed()
    _looks_right(page)
    capture(page, "devflow-settings-schedules")


def test_i_run_a_feature_now_anyway(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """Outside the project's schedule, I press "Run now anyway" on a feature's
    page, and Running now's queue no longer says its cards are outside the
    schedule. See "Schedules" and "A feature's page" in devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 60, "Night work", labels=["devflow"], sub_issues=[61, 62])
    add_issue(world, 61, "Plan the night")
    add_issue(world, 62, "Run the night")
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61), _ready(62)])

    # By schedule with no window on: outside it whatever the time.
    scheduled = page.request.put(
        f"/devflow/api/projects/{project}/schedules",
        data={"runs_by": "schedule", "schedules": []},
        headers={"Origin": base_url},
    )
    assert scheduled.status == 200, scheduled.text()

    # Running now's queue says the feature's first card is outside it.
    page.goto(f"{base_url}/devflow/running")
    next_up = page.get_by_role("article", name=re.compile("^Next up"))
    expect(next_up).to_contain_text("No schedule is on")

    # The feature's page offers to run it anyway.
    page.goto(f"{base_url}/devflow/projects/{project}/features/60")
    expect(
        page.get_by_text(
            "Runs this outside the schedule until it has nothing left to run."
        )
    ).to_be_visible()
    run_now = page.get_by_role("button", name="Run now anyway")
    expect(run_now).to_be_visible()
    _looks_right(page)
    capture(page, "devflow-feature-run-now")

    run_now.click()
    expect(
        page.get_by_text(
            "Running outside the schedule, until it has nothing left to run"
        )
    ).to_be_visible()
    expect(page.get_by_role("button", name="Back to the schedule")).to_be_visible()
    expect(page.get_by_role("button", name="Run now anyway")).to_have_count(0)
    _looks_right(page)
    capture(page, "devflow-feature-run-now-on")

    # Running now's queue no longer says the feature's cards are outside it.
    page.goto(f"{base_url}/devflow/running")
    next_up = page.get_by_role("article", name=re.compile("^Next up"))
    expect(
        next_up.get_by_role("link", name=re.compile("Plan the night")).first
    ).to_be_visible()
    expect(next_up).not_to_contain_text("No schedule is on")


def test_a_project_reaches_its_budget(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A card's build used 1.2 million tokens today; on the settings page I
    switch the daily budget on at 1 million, and "Needs you" lists the
    project under Stopped, until midnight; "Raise the budget" opens the
    settings page at the field, and raising it to 2 million clears the item.
    See "Settings" under "Cards", "Needs you" and "Stops" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 61, "Make the feature's branch", labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61)])

    # The build used 1,000,000 + 150,000 + 50,000 tokens, its cache reads
    # apart.
    built = _fake_build(
        page,
        base_url,
        project,
        {
            "input_tokens": 1_000_000,
            "cache_creation_input_tokens": 150_000,
            "cache_read_input_tokens": 4_000_000,
            "output_tokens": 50_000,
        },
    )
    assert built["card"] == 61

    # On the settings page the budget is off; switched on, its field takes
    # millions, and it is saved with the rest.
    page.reload()
    content = _edit_settings(page)
    usage = content.get_by_role("article", name="Usage", exact=True)
    daily = usage.get_by_role("switch", name="Daily budget")
    expect(daily).not_to_be_checked()
    expect(usage.get_by_label("Million tokens a day")).to_have_count(0)
    daily.check()
    millions = usage.get_by_label("Million tokens a day")
    millions.fill("1")
    expect(
        usage.get_by_text(
            "Counts input, cache writes and output. When reached, nothing new starts until midnight."
        )
    ).to_be_visible()
    content.get_by_role("button", name="Save", exact=True).click()
    expect(content.get_by_text("Saved.", exact=True)).to_be_visible()
    saved = page.request.get(f"/devflow/api/projects/{project}/settings").json()
    assert saved["daily_token_budget"] == 1_000_000
    usage.scroll_into_view_if_needed()
    _looks_right(page)
    capture(page, "devflow-settings-budget")

    # "Needs you" lists it under Stopped, with what it used of what,
    # and until when nothing new starts, midnight in Stockholm.
    page.goto("/devflow")
    stopped = _queue(page)
    title = f"{OWNER}/{NAME} reached its daily budget"
    row = stopped.get_by_role("link", name=title)
    expect(row).to_be_visible()
    expect(row).to_contain_text("1.2 M of 1 M tokens")
    row.click()
    item = page.get_by_role("article", name=title)
    midnight = datetime.now(ZoneInfo("Europe/Stockholm")).date() + timedelta(days=1)
    expect(
        item.get_by_text(
            f"Nothing new starts until {midnight.strftime('%a')} 00:00, midnight in "
            "Europe/Stockholm. The run that went over finished."
        )
    ).to_be_visible()
    _looks_right(page)
    capture(page, "devflow-budget-reached")

    # Raise the budget opens the settings page at the field.
    item.get_by_role("link", name="Raise the budget").click()
    expect(page).to_have_url(
        re.compile(rf"/devflow/projects/{project}/settings#usage$")
    )
    millions = page.get_by_role("article", name="Usage", exact=True).get_by_label(
        "Million tokens a day"
    )
    expect(millions).to_have_value("1")
    expect(millions).to_be_in_viewport()

    # Raised to 2 million, the item is gone.
    millions.fill("2")
    page.get_by_role("button", name="Save", exact=True).click()
    expect(page.get_by_text("Saved.", exact=True)).to_be_visible()
    page.goto("/devflow")
    expect(page.get_by_role("heading", level=1)).to_have_text("Needs you")
    expect(page.get_by_role("link", name=title)).to_have_count(0)


def test_a_project_continues_on_the_key_at_the_limit(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    """A project on "then the API key" whose build finds Claude's usage limit
    goes on on the key: its page says "Running on the API key until <time>",
    with what the key cost today of its cap, and the run on the key shows its
    spend on Usage. See "The API key" and "Stops" in
    devflow/README.md."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 61, "Make the feature's branch", labels=["devflow"])
    add_issue(world, 62, "Name the feature's branch", labels=["devflow"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    for path, body in (
        ("/devflow/api/claude-login", {"token": CLAUDE_TOKEN}),
        ("/devflow/api/api-key", {"key": API_KEY}),
    ):
        given = page.request.put(path, data=body, headers={"Origin": base_url})
        assert given.status == 200, given.text()
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    _fake_read(page, base_url, project, [_ready(61), _ready(62)])

    # On the settings page, "Runs on" offers the three choices; continuing on
    # the key asks for its daily cap, proposing 20.
    content = _edit_settings(page)
    usage = content.get_by_role("article", name="Usage", exact=True)
    runs_on = usage.get_by_label("Runs on")
    expect(runs_on.locator("option")).to_have_text(
        [
            "Your subscription, waiting at its limit",
            "Your subscription, then the API key at its limit",
            "The API key only",
        ]
    )
    expect(usage.get_by_label("API key spend a day, USD")).to_have_count(0)
    runs_on.select_option(label="Your subscription, then the API key at its limit")
    cap = usage.get_by_label("API key spend a day, USD")
    expect(cap).to_have_value("20")
    expect(
        usage.get_by_text(
            "1 to 1000. Counted from Claude Code's estimate of each run. When "
            "reached, nothing new starts on the key until midnight."
        )
    ).to_be_visible()
    content.get_by_role("button", name="Save", exact=True).click()
    expect(content.get_by_text("Saved.", exact=True)).to_be_visible()
    saved = page.request.get(f"/devflow/api/projects/{project}/settings").json()
    assert (saved["runs_on"], saved["api_daily_usd"]) == (
        "subscription_then_api_key",
        20,
    )
    usage.scroll_into_view_if_needed()
    _looks_right(page)
    capture(page, "devflow-settings-usage")

    # The first build carries the subscription and finds the usage limit,
    # which resets in two hours.
    reset = datetime.now(UTC).replace(microsecond=0) + timedelta(hours=2)
    failed = page.request.post(
        "/devflow/api/fake/worker/run",
        data={
            "project_id": project,
            "result": {
                "outcome": "failed",
                "report": None,
                "failure": {
                    "reason": "Claude's usage limit was reached",
                    "in_card": False,
                    "resets_at": reset.isoformat(),
                },
                "check": None,
                "auth_method": None,
                "usage": {},
                "duration_ms": 1000,
                "stderr": "",
            },
        },
        headers={"Origin": base_url},
    )
    assert failed.status == 200, failed.text()

    # Its next build goes at once, on the key, and costs 3.25 USD.
    built = _fake_build(
        page,
        base_url,
        project,
        {"input_tokens": 1_000, "output_tokens": 500},
        cost=3.25,
    )
    assert built["card"] in (61, 62)

    # The project's page says it runs on the key until the reset, as wall
    # clock in Stockholm, with what the key cost today of its cap.
    page.goto(f"/devflow/projects/{project}/workers")
    until = reset.astimezone(ZoneInfo("Europe/Stockholm")).strftime("%a %H:%M")
    expect(page.get_by_text(f"Running on the API key until {until}")).to_be_visible()
    expect(page.get_by_text("3.25 of 20 USD today")).to_be_visible()
    # Its Settings tab says what it runs on, and the cap.
    page.goto(f"/devflow/projects/{project}/settings")
    expect(page.get_by_label("Runs on")).to_have_value("subscription_then_api_key")
    expect(page.get_by_label("API key spend a day, USD")).to_have_value("20")

    # Usage shows the day's spend on the key.
    page.goto("/devflow/usage")
    spend = page.get_by_role("list", name=f"{NAME}: API key spend per day")
    expect(spend).to_contain_text("API key: 3.25 USD")
    spend.scroll_into_view_if_needed()
    _looks_right(page)
    capture(page, "devflow-usage-api-spend")


CODE = re.compile(r"'(dfe_[A-Za-z0-9_-]{22})'")


def _enroll(playwright, base_url: str, code: str, name: str, os: str, arch: str):
    """The machine program enrolling with the code and saying hello. Answers
    the machine's id."""
    return _enrolled(playwright, base_url, code, name, os, arch)[0]


def _enrolled(playwright, base_url: str, code: str, name: str, os: str, arch: str):
    """The machine program enrolling with the code and saying hello, as it
    calls Dev flow: no cookie and no Origin, from outside the browser, its key
    in the header once it has one. Answers the machine's id and its key."""
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        enrolled = machine.post(
            "/devflow/api/machine/enroll",
            data={"code": code, "name": name, "os": os, "arch": arch},
        )
        assert enrolled.status == 200, enrolled.text()
        answer = enrolled.json()
        assert re.fullmatch(r"dfm_[A-Za-z0-9_-]{43}", answer["key"])
        hello = machine.post(
            "/devflow/api/machine/hello",
            data={
                "name": name,
                "os": os,
                "arch": arch,
                "program_version": "4f2a9c1b7e30",
                "docker": "running",
            },
            headers={"Authorization": f"Bearer {answer['key']}"},
        )
        assert hello.status == 200, hello.text()
        assert set(hello.json()) == {"release"}
        # The code is spent.
        again = machine.post(
            "/devflow/api/machine/enroll",
            data={"code": code, "name": name, "os": os, "arch": arch},
        )
        assert again.status == 401
        return answer["machine_id"], answer["key"]
    finally:
        machine.dispose()


def _add_a_machine(page: Page) -> Locator:
    """Presses "Add a machine" and answers its dialog, once both commands
    show."""
    page.get_by_role("button", name="Add a machine").click()
    dialog = page.get_by_role("dialog", name="Add a machine")
    expect(dialog.get_by_role("region", name="On any machine")).to_be_visible()
    expect(
        dialog.get_by_role("region", name="On the machine the platform runs on")
    ).to_be_visible()
    return dialog


def _new_machine(page: Page, playwright, base_url: str, name: str, os: str, arch: str):
    """A machine enrolled with a new code from "Add a machine" on the Machines
    tab, as the machine program enrols one. Answers its id."""
    return _new_machine_key(page, playwright, base_url, name, os, arch)[0]


def _new_machine_key(
    page: Page, playwright, base_url: str, name: str, os: str, arch: str
):
    """A machine enrolled as `_new_machine` enrols one. Answers its id and its
    key."""
    page.goto("/devflow/machines")
    code = CODE.findall(
        _add_a_machine(page)
        .get_by_role("region", name="On any machine")
        .locator("code")
        .inner_text()
    )[-1]
    page.get_by_role("dialog", name="Add a machine").get_by_role(
        "button", name="Close"
    ).click()
    return _enrolled(playwright, base_url, code, name, os, arch)


def test_i_place_workers_on_a_machine(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    _new_machine(page, playwright, base_url, "mac-mini", "macos", "arm64")
    box = _new_machine(page, playwright, base_url, "build-box", "linux", "x64")
    aged = page.request.post(
        "/devflow/api/fake/machine-age",
        data={"machine_id": box, "minutes": 10},
        headers={"Origin": base_url},
    )
    assert aged.status == 204, aged.text()

    _open_project(page, base_url, devflow_world, one_repository(name="Fodr"))
    where = _workers(page).get_by_role("region", name="Where its workers run")
    # Placed nowhere yet, it says so, and lists both machines, online or not.
    expect(where.get_by_text("Choose where its workers run.")).to_be_visible()
    rows = where.get_by_role("list", name="Machines").get_by_role("listitem")
    expect(rows).to_have_count(2)
    mini = rows.filter(has_text="mac-mini")
    expect(mini.get_by_text("Online", exact=True)).to_be_visible()
    expect(
        rows.filter(has_text="build-box").get_by_text("Offline", exact=True)
    ).to_be_visible()
    expect(where.get_by_label("Memory per worker, GB")).to_have_value("2")

    # Two workers on the Mac mini: the card shows them wanted there, after a
    # reload too.
    where.get_by_label("Workers on mac-mini").fill("2")
    where.get_by_role("button", name="Save").click()
    expect(mini.get_by_text("2 workers wanted")).to_be_visible()
    expect(where.get_by_text("Choose where its workers run.")).to_have_count(0)
    page.reload()
    expect(mini.get_by_text("2 workers wanted")).to_be_visible()
    expect(where.get_by_label("Workers on mac-mini")).to_have_value("2")

    # One more on the offline box, and 4 GB each, for the picture.
    where.get_by_label("Workers on build-box").fill("1")
    where.get_by_label("Memory per worker, GB").fill("4")
    # The memory is saved after the placements, so the reload waits for it.
    with page.expect_response(lambda response: "/worker-memory" in response.url):
        where.get_by_role("button", name="Save").click()
    expect(
        rows.filter(has_text="build-box").get_by_text("1 worker wanted")
    ).to_be_visible()
    page.reload()
    expect(where.get_by_label("Memory per worker, GB")).to_have_value("4")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-workers-placed")


def _worker_hello(
    playwright, base_url: str, key: str, worker: str, name: str, recipe: str, image: str
):
    """A worker started in a slot saying hello with its slot's key."""
    context = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        hello = context.post(
            "/devflow/api/worker/hello",
            data={
                "worker_id": worker,
                "name": name,
                "recipe_version": recipe,
                "base_image": image,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 204, hello.text()
    finally:
        context.dispose()


def test_the_project_page_shows_where_its_workers_run(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    _, mini_key = _new_machine_key(
        page, playwright, base_url, "mac-mini", "macos", "arm64"
    )
    _, box_key = _new_machine_key(
        page, playwright, base_url, "build-box", "linux", "x64"
    )
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE)
    _open_project(page, base_url, devflow_world, world)
    # Read now, so the recipe's version is known and the placements want worker
    # slots, not the setup slot a project without a recipe wants.
    project = page.url.rsplit("/", 1)[1]
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    page.reload()

    # One worker on each machine, placed from the Workers card.
    workers = _workers(page)
    where = workers.get_by_role("region", name="Where its workers run")
    where.get_by_label("Workers on mac-mini").fill("1")
    where.get_by_label("Workers on build-box").fill("1")
    where.get_by_role("button", name="Save").click()
    expect(
        where.get_by_role("list", name="Machines").get_by_text("1 worker wanted")
    ).to_have_count(2)

    # Each machine's program starts its worker with a key of the slot's own:
    # the Mac mini's on the recipe as read, the build box's on an older one.
    mini, mini_worker = _as_machine(playwright, base_url, mini_key)
    box, box_worker = _as_machine(playwright, base_url, box_key)
    recipe = next(each for each in mini["slots"] if each["kind"] == "worker")[
        "recipe_version"
    ]
    assert re.fullmatch(r"[0-9a-f]{40}|[0-9a-f]{64}", recipe)
    _worker_hello(
        playwright,
        base_url,
        mini_worker,
        "0190a8f0-0000-7000-8000-0000000000c1",
        "fodr-mini-1",
        recipe,
        mini["base_image"],
    )
    _worker_hello(
        playwright,
        base_url,
        box_worker,
        "0190a8f0-0000-7000-8000-0000000000c2",
        "fodr-box-1",
        "0" * 40,
        box["base_image"],
    )

    page.reload()
    listed = _workers(page).get_by_role("list", name="Workers", exact=True)
    on_mini = listed.get_by_role("listitem").filter(has_text="On mac-mini, worker 1")
    on_box = listed.get_by_role("listitem").filter(has_text="On build-box, worker 1")
    expect(on_mini.get_by_text("On mac-mini, worker 1")).to_be_visible()
    expect(on_mini.get_by_text(re.compile("its machine rebuilds it"))).to_have_count(0)
    expect(on_box.get_by_text("On build-box, worker 1")).to_be_visible()
    expect(
        on_box.get_by_text("Fodr's recipe has changed: its machine rebuilds it")
    ).to_be_visible()

    # No key and no command anywhere on the card.
    for name in ("Make a key", "Make a new key", "Start a worker"):
        expect(workers.get_by_role("button", name=name)).to_have_count(0)
    expect(workers.get_by_text(re.compile("dfw_|docker|~/.devflow"))).to_have_count(0)
    listed.scroll_into_view_if_needed()
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-workers-by-machine")


def test_the_workers_card_shows_how_each_slot_stands(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    mini, mini_key = _new_machine_key(
        page, playwright, base_url, "mac-mini", "macos", "arm64"
    )
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    placed = page.request.put(
        f"/devflow/api/projects/{project}/placements",
        data=[{"machine_id": mini, "workers": 3}],
        headers={"Origin": base_url},
    )
    assert placed.status == 200, placed.text()

    # The machine program reports its three slots as it reconciled them: one
    # worker running, one building, and one whose recipe Dev flow refused.
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        headers = {"Authorization": f"Bearer {mini_key}"}
        answer = machine.post(
            "/devflow/api/machine/sync",
            data={"listed": True, "containers": []},
            headers=headers,
        )
        assert answer.status == 200, answer.text()
        slots = sorted(answer.json()["slots"], key=lambda each: each["number"])
        first, second, third = (each["id"] for each in slots)
        refused = (
            "Line 3 of .devflow/Dockerfile is COPY . /app. A worker's image is "
            "built with no files of the project, so a recipe cannot COPY or ADD "
            "them: install the project's packages in its check instead."
        )
        reported = machine.post(
            "/devflow/api/machine/sync",
            data={
                "listed": True,
                "containers": [
                    {
                        "slot_id": first,
                        "state": "running",
                        "recipe_version": slots[0]["recipe_version"],
                        "base_image": answer.json()["base_image"],
                    }
                ],
                "slots": [
                    {"slot_id": first, "state": "running", "problem": None},
                    {"slot_id": second, "state": "building", "problem": None},
                    {"slot_id": third, "state": "failed", "problem": refused},
                ],
            },
            headers=headers,
        )
        assert reported.status == 200, reported.text()
    finally:
        machine.dispose()

    page.reload()
    listed = _workers(page).get_by_role("list", name="Slots")
    rows = listed.get_by_role("listitem")
    expect(rows).to_have_count(3)
    running = rows.filter(has_text="On mac-mini, worker 1")
    building = rows.filter(has_text="On mac-mini, worker 2")
    failed = rows.filter(has_text="On mac-mini, worker 3")
    expect(running.get_by_text("Running", exact=True)).to_be_visible()
    expect(building.get_by_text("Building", exact=True)).to_be_visible()
    expect(failed.get_by_text("Failed", exact=True)).to_be_visible()
    expect(failed.get_by_text(refused)).to_be_visible()
    expect(running.get_by_text(refused)).to_have_count(0)
    listed.scroll_into_view_if_needed()
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-workers-starting")


def test_the_workers_card_shows_a_worker_being_replaced(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    mini, mini_key = _new_machine_key(
        page, playwright, base_url, "mac-mini", "macos", "arm64"
    )
    world = one_repository(name="Fodr")
    add_file(world, ".devflow/Dockerfile", RECIPE)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    placed = page.request.put(
        f"/devflow/api/projects/{project}/placements",
        data=[{"machine_id": mini, "workers": 2}],
        headers={"Origin": base_url},
    )
    assert placed.status == 200, placed.text()

    # The recipe changed under two running workers. The machine program rebuilt
    # the one that was idle, which said hello on the new recipe, and left the
    # other on the old one to finish its card, as it reports in sync.
    old = "0123456789abcdef0123456789abcdef01234567"
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        headers = {"Authorization": f"Bearer {mini_key}"}
        answer = machine.post(
            "/devflow/api/machine/sync",
            data={"listed": True, "containers": []},
            headers=headers,
        )
        assert answer.status == 200, answer.text()
        base = answer.json()["base_image"]
        slots = sorted(answer.json()["slots"], key=lambda each: each["number"])
        first, second = (each["id"] for each in slots)
        version = slots[0]["recipe_version"]
        assert version != old
        keys = []
        for slot in (first, second):
            made = machine.post(
                f"/devflow/api/machine/slots/{slot}/key", data={}, headers=headers
            )
            assert made.status == 200, made.text()
            keys.append(made.json()["key"])
        _worker_hello(
            playwright,
            base_url,
            keys[0],
            "0190a8f0-0000-7000-8000-0000000000f1",
            "devflow-fodr-1",
            old,
            base,
        )
        _worker_hello(
            playwright,
            base_url,
            keys[1],
            "0190a8f0-0000-7000-8000-0000000000f2",
            "devflow-fodr-2",
            version,
            base,
        )
        reported = machine.post(
            "/devflow/api/machine/sync",
            data={
                "listed": True,
                "containers": [
                    {
                        "slot_id": first,
                        "state": "running",
                        "recipe_version": old,
                        "base_image": base,
                    },
                    {
                        "slot_id": second,
                        "state": "running",
                        "recipe_version": version,
                        "base_image": base,
                    },
                ],
                "slots": [
                    {"slot_id": first, "state": "replacing", "problem": None},
                    {"slot_id": second, "state": "running", "problem": None},
                ],
            },
            headers=headers,
        )
        assert reported.status == 200, reported.text()
    finally:
        machine.dispose()

    page.reload()
    rows = _workers(page).get_by_role("list", name="Slots").get_by_role("listitem")
    expect(rows).to_have_count(2)
    draining = rows.filter(has_text="On mac-mini, worker 1")
    rebuilt = rows.filter(has_text="On mac-mini, worker 2")
    expect(draining.get_by_text("Running", exact=True)).to_be_visible()
    expect(draining.get_by_text("Finishes its card, then is rebuilt")).to_be_visible()
    expect(rebuilt.get_by_text("Running", exact=True)).to_be_visible()
    expect(rebuilt.get_by_text("Finishes its card, then is rebuilt")).to_have_count(0)
    workers = (
        _workers(page)
        .get_by_role("list", name="Workers", exact=True)
        .get_by_role("listitem")
    )
    on_old = workers.filter(has_text="On mac-mini, worker 1")
    on_new = workers.filter(has_text="On mac-mini, worker 2")
    expect(
        on_old.get_by_text(re.compile(r"recipe has changed: its machine rebuilds it"))
    ).to_be_visible()
    expect(on_new.get_by_text(re.compile(r"recipe has changed"))).to_have_count(0)
    rows.first.scroll_into_view_if_needed()
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-workers-replacing")


def test_i_add_a_machine(
    page: Page, invite_code: str, base_url: str, viewport: str, playwright
):
    register_and_log_in(page, invite_code, base_url)
    page.goto("/devflow/machines")
    expect(page.get_by_text("No machine yet")).to_be_visible()

    # Both commands, holding the one code and their two addresses.
    dialog = _add_a_machine(page)
    command = dialog.get_by_role("region", name="On any machine").locator("code")
    local = dialog.get_by_role(
        "region", name="On the machine the platform runs on"
    ).locator("code")
    code = CODE.findall(command.inner_text())[-1]
    assert command.inner_text() == (
        f"curl -fsSL '{base_url}/devflow/machine/install.sh'"
        f" | sh -s -- '{base_url}' '{code}'"
    )
    assert re.fullmatch(
        rf"curl -fsSL '(http://[^']+)/devflow/machine/install\.sh' \| sh -s -- '\1' '{code}'",
        local.inner_text(),
    ), local.inner_text()
    expect(dialog.get_by_text(re.compile(r"^The code expires at"))).to_be_visible()
    expect(
        dialog.get_by_role("button", name="Copy the command", exact=True)
    ).to_be_visible()
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-add-machine")
    dialog.get_by_role("button", name="Close").click()
    expect(dialog).to_be_hidden()

    # A machine enrolled with the code shows as online; what it runs, its
    # version and Docker are under Technical details.
    _enroll(playwright, base_url, code, "mac-mini", "macos", "arm64")
    machines = page.get_by_role("list", name="Machines")
    mini = machines.get_by_role("listitem").filter(has_text="mac-mini")
    expect(mini.get_by_text("Online", exact=True)).to_be_visible(timeout=15_000)
    mini_details = mini.locator("details")
    expect(mini_details).not_to_have_attribute("open", "")
    expect(mini.get_by_text("4f2a9c1b7e30")).to_be_hidden()
    mini_details.locator("summary").click()
    expect(mini_details).to_contain_text("macOS · arm64")
    expect(mini_details).to_contain_text("4f2a9c1b7e30")
    expect(mini_details).to_contain_text("Running")
    mini_details.locator("summary").click()

    # A second, quiet for ten minutes, shows since when it was not seen.
    second = CODE.findall(
        _add_a_machine(page)
        .get_by_role("region", name="On any machine")
        .locator("code")
        .inner_text()
    )[-1]
    page.get_by_role("dialog", name="Add a machine").get_by_role(
        "button", name="Close"
    ).click()
    box = _enroll(playwright, base_url, second, "build-box", "linux", "x64")
    aged = page.request.post(
        "/devflow/api/fake/machine-age",
        data={"machine_id": box, "minutes": 10},
        headers={"Origin": base_url},
    )
    assert aged.status == 204, aged.text()
    page.reload()
    rows = page.get_by_role("list", name="Machines").get_by_role("listitem")
    expect(rows).to_have_count(2)
    quiet = rows.filter(has_text="build-box")
    expect(quiet.get_by_text(re.compile(r"^Not heard since"))).to_be_visible()
    expect(quiet.get_by_text("Online", exact=True)).to_have_count(0)
    expect(rows.filter(has_text="mac-mini").get_by_text("Online")).to_be_visible()
    expect(page.get_by_role("article", name="Machines")).to_contain_text(
        "1 of 2 online"
    )
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "machines")

    # Each machine keeps 2 GB free for other things until it is set, and
    # keeps what is saved.
    keep_free = rows.filter(has_text="mac-mini").get_by_label(
        "Keep free for other things, GB"
    )
    expect(keep_free).to_have_value("2")
    keep_free.fill("4")
    # Save greys out as soon as it is pressed, while its request is still on
    # its way, so the reload waits for the answer rather than for the button.
    with page.expect_response(
        lambda r: r.request.method == "PUT" and r.url.endswith("/keep-free")
    ) as saved:
        rows.filter(has_text="mac-mini").get_by_role("button", name="Save").click()
    assert saved.value.status == 200, saved.value.text()
    expect(
        rows.filter(has_text="mac-mini").get_by_role("button", name="Save")
    ).to_be_disabled()
    page.reload()
    expect(
        rows.filter(has_text="mac-mini").get_by_label("Keep free for other things, GB")
    ).to_have_value("4")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "machines-keep-free")

    # Removed, after asking, it is gone.
    quiet.get_by_role("button", name="Remove build-box").click()
    asking = page.get_by_role("dialog", name="Remove build-box?")
    expect(asking).to_contain_text("Its key stops working at once.")
    asking.get_by_role("button", name="Remove").click()
    expect(rows).to_have_count(1)


def _say_hello(
    playwright, base_url: str, key: str, name: str, docker: str, memory: int | None
):
    """The machine program's hello as it says Docker's state and memory."""
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        hello = machine.post(
            "/devflow/api/machine/hello",
            data={
                "name": name,
                "os": "macos",
                "arch": "arm64",
                "program_version": "4f2a9c1b7e30",
                "docker": docker,
                "docker_memory_bytes": memory,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 200, hello.text()
    finally:
        machine.dispose()


def test_a_machine_shows_docker_and_memory_placed(
    page: Page,
    invite_code: str,
    base_url: str,
    viewport: str,
    devflow_world,
    playwright,
):
    register_and_log_in(page, invite_code, base_url)
    _, mini_key = _new_machine_key(
        page, playwright, base_url, "mac-mini", "macos", "arm64"
    )
    _, box_key = _new_machine_key(
        page, playwright, base_url, "build-box", "macos", "arm64"
    )
    _say_hello(playwright, base_url, mini_key, "mac-mini", "running", 8 * 1024**3)
    no_daemon = (
        "Cannot connect to the Docker daemon at unix:///var/run/docker.sock."
        " Is the docker daemon running?"
    )
    _say_hello(playwright, base_url, box_key, "build-box", no_daemon, None)

    # A project with no recipe yet wants its setup worker on the Mac mini, of
    # 4 GB.
    _open_project(page, base_url, devflow_world, one_repository(name="Fodr"))
    where = _workers(page).get_by_role("region", name="Where its workers run")
    where.get_by_label("Workers on mac-mini").fill("1")
    where.get_by_label("Memory per worker, GB").fill("4")
    with page.expect_response(lambda response: "/worker-memory" in response.url):
        where.get_by_role("button", name="Save").click()

    page.goto("/devflow/machines")
    rows = page.get_by_role("list", name="Machines").get_by_role("listitem")
    expect(rows).to_have_count(2)
    mini = rows.filter(has_text="mac-mini")
    expect(mini.get_by_text("Workers use 4 of 8 GB", exact=True)).to_be_visible()
    expect(mini).not_to_contain_text("more than Docker has")
    box = rows.filter(has_text="build-box")
    expect(box.get_by_text("No Docker", exact=True)).to_be_visible()
    expect(box.get_by_text(no_daemon)).to_be_visible()
    expect(box).not_to_contain_text("Workers use")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-machine-docker")


def _say_version(
    playwright, base_url: str, key: str, name: str, version: str, problem: str | None
):
    """The machine program's hello as it says its version, and why it could not
    update when it could not. Answers Dev flow's release."""
    machine = playwright.request.new_context(
        base_url=base_url, ignore_https_errors=True
    )
    try:
        hello = machine.post(
            "/devflow/api/machine/hello",
            data={
                "name": name,
                "os": "macos",
                "arch": "arm64",
                "program_version": version,
                "docker": "running",
                "docker_memory_bytes": 8 * 1024**3,
                "update_problem": problem,
            },
            headers={"Authorization": f"Bearer {key}"},
        )
        assert hello.status == 200, hello.text()
        return hello.json()["release"]
    finally:
        machine.dispose()


def test_a_machine_on_an_older_version_shows_why_it_could_not_update(
    page: Page, invite_code: str, base_url: str, viewport: str, playwright
):
    register_and_log_in(page, invite_code, base_url)
    _, mini_key = _new_machine_key(
        page, playwright, base_url, "mac-mini", "macos", "arm64"
    )
    _, box_key = _new_machine_key(
        page, playwright, base_url, "build-box", "macos", "arm64"
    )
    # The Mac mini runs Dev flow's release; the build box an older one, whose
    # update failed.
    release = _say_version(playwright, base_url, mini_key, "mac-mini", "dev", None)
    _say_version(playwright, base_url, mini_key, "mac-mini", release, None)
    problem = (
        f"Signing the program for {release} failed: the codesign_allocate"
        " helper tool cannot be found or used."
    )
    _say_version(playwright, base_url, box_key, "build-box", "2026.11.28", problem)

    page.goto("/devflow/machines")
    rows = page.get_by_role("list", name="Machines").get_by_role("listitem")
    expect(rows).to_have_count(2)
    mini = rows.filter(has_text="mac-mini")
    expect(mini.locator("details")).to_contain_text(release)
    expect(mini).not_to_contain_text("older than Dev flow's")
    box = rows.filter(has_text="build-box")
    expect(
        box.get_by_text("Its program is older than Dev flow's", exact=True)
    ).to_be_visible()
    expect(box.locator("details")).to_contain_text("2026.11.28")
    expect(box.get_by_text("Not updated", exact=True)).to_be_visible()
    expect(box.get_by_text(problem)).to_be_visible()
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    capture(page, "devflow-machine-update")


# A card's title of 90 characters, the longest the owner writes.
LONG_TITLE = (
    "Show every card of a feature with its state, its pull request and its "
    "last run, in one row"
)
assert len(LONG_TITLE) == 90, len(LONG_TITLE)
FEATURE_TITLE = "Find your way around"


def _feature_with_cards(page: Page, base_url: str, devflow_world) -> str:
    """Connects a repository with a labelled feature, #60, whose first card,
    #61, has a title of 90 characters, and a card on its own, #12, and reads
    it, so each has its page. The project's id."""
    world = one_repository()
    add_issue(world, 60, FEATURE_TITLE, labels=["devflow"], sub_issues=[61, 62])
    add_issue(world, 61, LONG_TITLE)
    add_issue(world, 62, "Close a landed card's issue")
    add_issue(world, 12, "Add the settings panel", labels=["devflow"])
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()
    return project


def test_the_path_leads_back_from_a_card_to_the_projects(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _feature_with_cards(page, base_url, devflow_world)

    page.goto(f"/devflow/projects/{project}/cards/61")
    expect(page.get_by_role("heading", level=1)).to_have_text(LONG_TITLE)
    page.evaluate("window.e2eNotReloaded = true")
    # The card of a feature: Projects, the project, the feature as it was
    # written, and the card.
    expect(_path(page).get_by_role("listitem")).to_have_text(
        ["Projects", f"/{NAME}", f"/{FEATURE_TITLE}", "/Card #61"]
    )
    # Projects is marked in the menu.
    expect_current_part(page, "Dev flow")
    expect(page.locator("platform-nav")).to_have_attribute(
        "section", "/devflow/projects"
    )
    capture(page, "devflow-card")

    # Each step one press, and without a reload: the feature, the project,
    # then Projects.
    _path(page).get_by_role("link", name=FEATURE_TITLE, exact=True).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/features/60")
    expect(page.get_by_role("heading", level=1)).to_have_text(FEATURE_TITLE)
    expect(_path(page).get_by_role("listitem")).to_have_text(
        ["Projects", f"/{NAME}", f"/{FEATURE_TITLE}"]
    )

    _path(page).get_by_role("link", name=NAME, exact=True).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}")
    expect(page.get_by_role("heading", level=1)).to_have_text(NAME)
    expect(_path(page).get_by_role("listitem")).to_have_text(["Projects", f"/{NAME}"])

    _path(page).get_by_role("link", name="Projects", exact=True).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects")
    expect(page.get_by_role("heading", level=1)).to_have_text("Projects")
    expect(_path(page)).to_have_count(0)
    assert page.evaluate("window.e2eNotReloaded === true")

    # A card on its own has only the project above it.
    page.goto(f"/devflow/projects/{project}/cards/12")
    expect(page.get_by_role("heading", level=1)).to_have_text("Add the settings panel")
    expect(_path(page).get_by_role("listitem")).to_have_text(
        ["Projects", f"/{NAME}", "/Card #12"]
    )


def test_a_long_title_leaves_room_for_the_page(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)
    project = _feature_with_cards(page, base_url, devflow_world)

    page.goto(f"/devflow/projects/{project}/cards/61")
    title = page.get_by_role("heading", level=1)
    expect(title).to_have_text(LONG_TITLE)
    # Written as it was, in the interface font, not in capitals.
    assert title.evaluate("e => getComputedStyle(e).textTransform") == "none"
    # The start of its content, its first panel, shows in the window.
    first = page.locator("main article").first
    expect(first).to_be_visible()
    top = first.bounding_box()["y"]
    assert top < 800 - 100, top


def test_the_board_starts_near_the_top(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)
    _board_project(page, base_url, devflow_world)

    board = page.get_by_role("region", name="Board", exact=True)
    expect(board).to_be_visible()
    # The header's line, once the board is read, so what is measured is the
    # settled page.
    expect(page.locator("main > header")).to_contain_text("cards:")
    # Under the header, what holds its work back and the tabs.
    top = board.bounding_box()["y"]
    assert top < 400, top


def _board_needs_you(page: Page) -> Locator:
    """The number on the board's Needs you: its column's header on desktop,
    its tab on phone."""
    if page.viewport_size["width"] >= 640:
        return (
            page.get_by_role("list", name="Columns")
            .get_by_role("listitem")
            .filter(has_text="Needs you")
        )
    return page.get_by_role("tablist", name="Columns").get_by_role(
        "tab", name=re.compile(r"^Needs you \d+$")
    )


def test_answering_a_decision_takes_it_from_every_count(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """A feature's decision for me waits from the moment its card's report is
    in, while the feature is still being built: one item, and one in the
    menu's number, the list and the board's Needs you. Answered on its page,
    it leaves every one of them."""
    register_and_log_in(page, invite_code, base_url)
    project = _landed_feature(page, base_url, devflow_world, next_running=False)

    # The menu, the list and the board say 1: the decision, headed by its
    # question, Decide its word.
    page.goto("/devflow")
    expect_page_count(page, "/devflow", "Needs you", 1)
    expect(_devflow_link(page).locator(".count")).to_have_text("1")
    row = _queue(page).get_by_role("link", name=re.compile(f"^{re.escape(ASKED)} "))
    expect(row).to_contain_text("Decision · The feature's branch")
    expect(row).to_contain_text("Decide")
    expect(_queue(page).get_by_role("link")).to_have_count(1)
    page.goto(f"/devflow/projects/{project}")
    expect(_board_needs_you(page)).to_have_text(re.compile(r"^Needs you\s*1$"))

    # Answered on its page, opened from the list.
    page.goto("/devflow")
    _item(page, ASKED)
    page.get_by_role("button", name="Keep the agent's choice").click()
    expect(page.get_by_role("article", name="Your answer")).to_contain_text(
        "You kept the agent's choice."
    )

    # Gone from every count, without waiting for a read.
    page.goto("/devflow")
    expect(page.get_by_role("main").get_by_text("Nothing needs you")).to_be_visible()
    expect_page_count(page, "/devflow", "Needs you", 0)
    expect(_devflow_link(page).locator(".count")).to_have_count(0)
    page.goto(f"/devflow/projects/{project}")
    expect(_board_needs_you(page)).to_have_text(re.compile(r"^Needs you\s*0$"))


def test_the_list_holds_one_of_each_and_what_comes_later_apart(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """One list of what needs me, as rows: a card to merge, its feature's
    decision, a question, my step, a stopped card and a card too thin to build,
    each with its word; and my step that waits for a card, apart under "Coming
    up for you" and in no count."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(
        world, 60, "Find your way around", labels=["devflow"], sub_issues=[61, 64, 63]
    )
    add_issue(world, 61, "Read the sub-issues")
    add_issue(world, 64, "Rotate the keys", labels=["owner-task"])
    add_issue(world, 63, "Show each feature")
    add_issue(world, CARD, CARD_TITLE, labels=["devflow"], created_at=LATER)
    add_issue(world, 22, "Count the habits", labels=["devflow"])
    add_issue(world, 23, "Sort the habits", labels=["devflow"])
    add_issue(world, 70, "Book the room for the review", labels=["owner-task"])
    add_file(
        world,
        ".devflow/project.json",
        json.dumps({"version": 1, "check": CHECK, "start": "", "url": ""}).encode(),
    )
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    given = page.request.put(
        "/devflow/api/claude-login",
        data={"token": CLAUDE_TOKEN},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    _read(page, base_url, project)
    # Each card is read before anything is built, in the queue's order: a card
    # on its own alone, the feature's cards together under its parent.
    asked = {"number": 23, "outcome": "questions", "questions": QUESTIONS}
    for number, cards in (
        (22, [_thin(22, THIN)]),
        (23, [{**asked, "missing": []}]),
        (60, [_ready(61), _ready(63)]),
        (CARD, [_ready(CARD)]),
    ):
        read = _fake_read(page, base_url, project, cards)
        assert read["card"] == number, read

    # The two cards Dev flow builds now: one stops, the other passes its check,
    # its CI and its review, and waits for my merge, as a new project's pull
    # requests do, with the decision its report marked for me.
    ran = _fake_run(
        page,
        base_url,
        project,
        {
            "outcome": "succeeded",
            "report": _report(),
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests: 12 passed"},
            "auth_method": "oauth_token",
            "usage": {"usage": {"input_tokens": 41, "output_tokens": 6113}},
            "duration_ms": 184213,
            "stderr": "",
        },
    )
    assert ran["card"] == 61, ran
    _read(page, base_url, project)
    _stage_ci(page, devflow_world, ran["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    for _ in range(2):
        failed = _fake_run(
            page, base_url, project, _failure(True, TURNS), leave_no_commit=True
        )
        assert failed["card"] == CARD, failed
    _read(page, base_url, project)

    page.goto("/devflow")
    rows = _queue(page).get_by_role("link")
    expect(rows).to_have_count(6)
    for word in ("Merge", "Answer", "Decide", "Do", "Stopped", "Look"):
        expect(_queue(page).get_by_text(word, exact=True)).to_have_count(1)
    later = page.get_by_role("region", name="Coming up for you")
    expect(later.get_by_role("listitem")).to_have_count(1)
    expect(later).to_contain_text("Rotate the keys")
    expect(later).to_contain_text("Waits for Read the sub-issues")
    expect_page_count(page, "/devflow", "Needs you", 6)
    _looks_right(page)
    # The window as tall as the page, so the phone's fixed tab bar is at its
    # foot in the picture rather than over what comes later.
    size = page.viewport_size
    tall = page.evaluate("() => document.documentElement.scrollHeight")
    page.set_viewport_size(
        {"width": size["width"], "height": max(size["height"], tall)}
    )
    SCREENSHOTS.mkdir(exist_ok=True)
    page.screenshot(path=str(SCREENSHOTS / f"needs-you-list-{viewport}.png"))
    page.set_viewport_size(size)


# What one of my steps says on its issue, as I wrote it: a heading, a code
# block and five things to do, three numbered and two to tick.
STEP_TEXT = """## Before you start

Have the vault open, see [the runbook](https://github.com/Adamniels/Personal-platform/wiki/Keys).

1. Open the vault on the Mac mini
2. Rotate the signing keys
3. Paste the new key ID into **infra/.env**

```sh
vault rotate --all
vault status
```

- [ ] Restart Dev flow
- [ ] Tell the team the keys changed
"""


def test_a_step_is_done_from_its_page(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """From the list, my step opens on its page with what to do: ticked off
    as I go, kept over a reload, and marked done there, it leaves the list
    and stands in Done on the board. One that waits shows what it says and
    what it waits for, with no button."""
    register_and_log_in(page, invite_code, base_url)
    world = one_repository()
    add_issue(world, 64, "Rotate the keys", labels=["devflow", "owner-task"])[
        "body"
    ] = STEP_TEXT
    add_issue(
        world, 60, "Find your way around", labels=["devflow"], sub_issues=[61, 65]
    )
    add_issue(world, 61, "Read the sub-issues")
    add_issue(world, 65, "Book the room for the review", labels=["owner-task"])[
        "body"
    ] = "Book the big room for an hour.\n\n- [ ] Send the invite"
    with_setup(world)
    _open_project(page, base_url, devflow_world, world)
    project = page.url.rsplit("/", 1)[1]
    registered(page, base_url, project)
    _read(page, base_url, project)

    page.goto("/devflow")
    _row(page, "Rotate the keys").click()
    expect(page.get_by_role("heading", name="Rotate the keys", level=1)).to_be_visible()
    expect(_item_path(page)).to_have_text(["Needs you", "/Your step"])
    step = page.get_by_role("article", name="Rotate the keys")
    what = step.get_by_role("region", name="What to do")
    expect(what.get_by_role("heading", name="Before you start")).to_be_visible()
    expect(what.get_by_role("link", name="the runbook")).to_have_attribute(
        "target", "_blank"
    )
    expect(what.get_by_role("checkbox")).to_have_count(5)
    expect(what.locator("pre")).to_have_text("vault rotate --all\nvault status")
    expect(what.get_by_role("button", name="Copy")).to_be_visible()

    # Two ticked, and still ticked after a reload.
    what.get_by_role("checkbox", name="Open the vault on the Mac mini").check()
    what.get_by_role("checkbox", name="Restart Dev flow").check()
    page.reload()
    what = page.get_by_role("article", name="Rotate the keys").get_by_role(
        "region", name="What to do"
    )
    expect(
        what.get_by_role("checkbox", name="Open the vault on the Mac mini")
    ).to_be_checked()
    expect(what.get_by_role("checkbox", name="Restart Dev flow")).to_be_checked()
    expect(
        what.get_by_role("checkbox", name="Rotate the signing keys")
    ).not_to_be_checked()
    _looks_right(page)
    _capture_whole(page, "needs-you-step", viewport)

    # Marked done, it is closed on GitHub as me, and the page says so.
    step = page.get_by_role("article", name="Rotate the keys")
    step.get_by_role("button", name="Mark as done").click()
    expect(page.get_by_text("This no longer needs you.")).to_be_visible(timeout=15_000)
    closed = [
        (write["number"], write["by"])
        for write in _writes(page)
        if write["kind"] == "issue_closed"
    ]
    assert closed == [(64, "octo-owner")], closed

    # Gone from the list, and Done on the board.
    page.goto("/devflow")
    expect(
        _queue(page).or_(page.get_by_text("Nothing needs you")).first
    ).to_be_visible()
    expect(_row(page, "Rotate the keys")).to_have_count(0)
    page.goto(f"/devflow/projects/{project}")
    _board_column(page, "Done")
    expect(_board_cell(page, "On their own", "Done")).to_contain_text("#64")

    # A step that waits for a card, on its page under its project: what it
    # says and what it waits for, and nothing to press.
    page.goto(f"/devflow/projects/{project}/cards/65")
    later = page.get_by_role("article", name="Book the room for the review")
    expect(later).to_contain_text("Waits for Read the sub-issues")
    expect(later.get_by_role("region", name="What to do")).to_contain_text(
        "Book the big room for an hour."
    )
    expect(later.get_by_role("button", name="Mark as done")).to_have_count(0)
    _looks_right(page)
    _capture_whole(page, "needs-you-step-later", viewport)


def _issue_of(world: dict, number: int) -> dict:
    """The issue with the number in the world's one repository."""
    return next(i for i in repository(world)["issues"] if i["number"] == number)


def test_a_step_after_the_merge_waits_for_the_owner(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """Merged, the app closes the cards still open and leaves my step after
    them open, with nothing written on it: it is under "Needs you" with what
    to do, and on the board it needs me rather than standing among the merged
    feature's done cards."""
    register_and_log_in(page, invite_code, base_url)
    project, _, head = _reviewed_feature(
        page, base_url, devflow_world, _verdict("approve"), steps=("Tell the family",)
    )
    world = page.request.get("/devflow/api/fake/world").json()
    _issue_of(world, 62)["body"] = (
        "Tell them the platform is ready.\n\n- [ ] Send the message"
    )
    devflow_world(world)
    _read(page, base_url, project)

    merged = page.request.post(
        f"/devflow/api/projects/{project}/features/60/merge",
        data={"head_commit": head},
        headers={"Origin": base_url},
    )
    assert merged.ok, merged.text()

    # I open card 61 again on GitHub before the app tells the feature's cards,
    # so the merge has a card to close beside my step.
    world = page.request.get("/devflow/api/fake/world").json()
    _issue_of(world, 61)["open"] = True
    _issue_of(world, 61).pop("closed_at", None)
    devflow_world(world)

    # The app's next minute closes 61 with its comment, and writes nothing on
    # 62, which stays open.
    def told(number: int) -> list[dict]:
        return [
            write
            for write in _writes(page)
            if write["number"] == number
            and (
                write["kind"] == "issue_closed"
                or (write["body"] or "").startswith("Its feature, #60, was merged")
            )
        ]

    for _ in range(90):
        if any(write["kind"] == "comment" for write in told(61)):
            break
        page.wait_for_timeout(1_000)
    else:
        raise AssertionError("the app did not tell card 61 the feature merged")
    assert told(62) == [], told(62)
    assert _issue_of(page.request.get("/devflow/api/fake/world").json(), 62)["open"]

    # Under "Needs you", my step waits for me, and opens with what to do.
    _read(page, base_url, project)
    page.goto("/devflow")
    expect(_row(page, "Tell the family")).to_be_visible()
    expect_page_count(page, "/devflow", "Needs you", 1)
    _looks_right(page)
    _capture_whole(page, "step-after-merge", viewport)
    _row(page, "Tell the family").click()
    expect(page.get_by_role("heading", name="Tell the family", level=1)).to_be_visible()
    step_card = page.get_by_role("article", name="Tell the family")
    expect(step_card.get_by_role("region", name="What to do")).to_contain_text(
        "Tell them the platform is ready."
    )
    expect(step_card.get_by_role("button", name="Mark as done")).to_be_visible()
    _looks_right(page)
    _capture_whole(page, "step-after-merge-step", viewport)

    # On the board it needs me, and is not among the merged feature's done
    # cards.
    page.goto(f"/devflow/projects/{project}")
    _board_column(page, "Needs you")
    expect(_board_cell(page, "Feature #60", "Needs you")).to_contain_text("#62")
    expect(_board_cell(page, "Feature #60", "Done")).not_to_contain_text("#62")
    expect(page.get_by_text("Finished features")).to_have_count(0)
    _looks_right(page)
    _capture_whole(page, "step-after-merge-board", viewport)


# The question of the decision 62's report marks for the owner in
# `_two_decisions`, after 61's.
SECOND_ASKED = "Should a feature's cards keep the order they were planned in?"


def _decision_run(page: Page, project: str, card: int) -> str:
    """The run whose report holds the open decision of `card`, of the feature
    60, as its page reads it."""
    story = page.request.get(f"/devflow/api/projects/{project}/features/60").json()
    of = next(each for each in story["cards"] if each["number"] == card)
    return of["decisions"][0]["run_id"]


def _two_decisions(page: Page, base_url: str, devflow_world) -> str:
    """`_landed_feature`'s feature with 62 built too, its report marking a
    decision for the owner asked as SECOND_ASKED, its CI passed and its review
    approved, so it lands in the feature's branch as 61 did: two decisions
    open, 61's first. The project's id."""
    project = _landed_feature(page, base_url, devflow_world, next_running=False)
    report = _report()
    report["decisions"] = [
        report["decisions"][0],
        {
            "question": SECOND_ASKED,
            "chosen": "Keep the cards in the order they were planned",
            "alternative": "Sort them by number",
            "why": "The owner orders them himself",
            "for_owner": True,
        },
    ]
    built = _fake_run(
        page,
        base_url,
        project,
        {
            "outcome": "succeeded",
            "report": report,
            "failure": None,
            "check": {"exit_code": 0, "output": "Tests: 12 passed"},
            "auth_method": "oauth_token",
            "usage": {"usage": {"input_tokens": 41, "output_tokens": 6113}},
            "duration_ms": 184213,
            "stderr": "",
        },
    )
    assert built["card"] == 62, built
    _read(page, base_url, project)
    _stage_ci(page, devflow_world, built["head_commit"], [check_run("test")])
    _fake_review(page, base_url, project, _verdict("approve"))
    _read(page, base_url, project)
    return project


def test_two_decisions_are_answered_in_a_row(
    page: Page, invite_code: str, base_url: str, devflow_world, viewport: str
):
    """From the list, a decision opens on its page with what the agent chose,
    why, the other option and the reviewer, and my answer beside it. Kept, it
    says so and offers the next; that one, sent back with my words, posts
    them on its card's issue and leads back to a list without either."""
    register_and_log_in(page, invite_code, base_url)
    project = _two_decisions(page, base_url, devflow_world)
    page.goto("/devflow")
    expect(_queue(page).get_by_role("link")).to_have_count(2)

    _row(page, ASKED).click()
    expect(page.get_by_role("heading", name=ASKED, level=1)).to_be_visible()
    expect(_item_path(page)).to_have_text(["Needs you", "/Decision"])
    decision = page.get_by_role("article", name="The decision")
    for part, says in (
        ("What the agent chose", "Show it on every list"),
        ("Why", "The lists look the same"),
        ("The other option", "Only on habits"),
        ("The reviewer", "Agreed: the lists share one component."),
    ):
        expect(decision.get_by_role("region", name=part, exact=True)).to_contain_text(
            says
        )
    expect(
        decision.get_by_role("link", name="#61 Read the sub-issues")
    ).to_have_attribute("href", f"/devflow/projects/{project}/cards/61")
    expect(decision.get_by_role("link", name="The feature's branch")).to_have_attribute(
        "href", f"/devflow/projects/{project}/features/60"
    )
    answer = page.get_by_role("article", name="Your answer")
    expect(answer.get_by_text("Needs you", exact=True)).to_have_count(1)
    expect(answer.get_by_role("button", name="Send back")).to_be_disabled()
    _looks_right(page)
    _capture_whole(page, "needs-you-decision", viewport)

    # Kept: the page stays, says so, and offers the next.
    answer.get_by_role("button", name="Keep the agent's choice").click()
    expect(answer).to_contain_text("You kept the agent's choice.")
    expect(answer.get_by_role("button")).to_have_count(1)
    after = answer.get_by_role("button", name=f"Next: {SECOND_ASKED}")
    expect(after).to_be_visible()
    # Said by a toast, which is let go before the picture.
    toast = page.get_by_text("Kept the agent's choice", exact=True)
    expect(toast).to_be_visible()
    expect(toast).to_be_hidden(timeout=15_000)
    _looks_right(page)
    _capture_whole(page, "needs-you-decision-answered", viewport)

    # The next, sent back with my words.
    after.click()
    expect(page.get_by_role("heading", name=SECOND_ASKED, level=1)).to_be_visible()
    said = "Sort them by number after all."
    answer.get_by_role("textbox", name="Or say what should change").fill(said)
    answer.get_by_role("button", name="Send back").click()
    expect(answer).to_contain_text("You sent it back. An agent fixes it.")
    mine = [
        write
        for write in _writes(page)
        if write["kind"] == "comment" and write["by"] == "octo-owner"
    ]
    assert len(mine) == 1, mine
    assert mine[0]["number"] == 62
    assert mine[0]["body"].endswith(said), mine[0]["body"]

    # The last, so back to the list, without either.
    answer.get_by_role("button", name="Back to the list").click()
    expect(page).to_have_url(f"{base_url}/devflow")
    expect(
        page.get_by_role("heading", name="Needs you", exact=True, level=1)
    ).to_be_visible()
    expect(page.get_by_role("link", name=re.compile(re.escape(ASKED)))).to_have_count(0)
    expect(
        page.get_by_role("link", name=re.compile(re.escape(SECOND_ASKED)))
    ).to_have_count(0)


def test_a_decision_opens_from_its_feature_and_leads_back(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    """A decision on its feature's page is one row with no answer of its own,
    which opens its page under Needs you; its line leads back to the feature,
    and once answered its row says so and still opens its page, answered."""
    page.set_viewport_size(VIEWPORTS["desktop"])
    register_and_log_in(page, invite_code, base_url)
    project = _landed_feature(page, base_url, devflow_world, next_running=False)
    run = _decision_run(page, project, 61)

    page.goto(f"/devflow/projects/{project}/features/60")
    wants = page.get_by_role("article", name="What the agents want you to know")
    expect(wants.get_by_role("button")).to_have_count(0)
    row = wants.get_by_role("link", name=re.compile(re.escape(ASKED)))
    expect(row).to_contain_text("#61 · Read the sub-issues")
    expect(row).to_contain_text("Decide")
    row.click()
    expect(page).to_have_url(f"{base_url}/devflow?item=decision/{project}/61/{run}/1")
    expect(page.get_by_role("heading", name=ASKED, level=1)).to_be_visible()

    page.get_by_role("article", name="Your answer").get_by_role(
        "button", name="Keep the agent's choice"
    ).click()
    expect(page.get_by_role("article", name="Your answer")).to_contain_text(
        "You kept the agent's choice."
    )
    page.get_by_role("article", name="The decision").get_by_role(
        "link", name="The feature's branch"
    ).click()
    expect(page).to_have_url(f"{base_url}/devflow/projects/{project}/features/60")

    # Answered, its row says so and opens its page as it was answered.
    wants = page.get_by_role("article", name="What the agents want you to know")
    row = wants.get_by_role("link", name=re.compile(re.escape(ASKED)))
    expect(row.get_by_text("Kept", exact=True)).to_be_visible()
    row.click()
    answer = page.get_by_role("article", name="Your answer")
    expect(answer).to_contain_text("You kept the agent's choice.")
    expect(answer.get_by_role("button", name="Keep the agent's choice")).to_have_count(
        0
    )


# --- Trying a feature: the card "Try it" on its page --------------------------------------------

TRY_ADDRESS = "https://try.tail1234.ts.net/"
TRY_LOGIN = {"user": "maja@example.com", "password": "try-it-1"}


def _tryable_feature(
    page: Page, base_url: str, devflow_world, next_running: bool = True
) -> str:
    """`_landed_feature`, whose branch has 61 on it, its head's
    .devflow/project.json staged with a start, a url and a login, and the
    owner's Tailscale key given, so its copy can be asked for. The fake's
    machine has no Docker memory said, so the copy takes the place of the
    fake worker, which holds 62 unless `next_running` is false. The project's
    id."""
    project = _landed_feature(page, base_url, devflow_world, next_running)
    story = page.request.get(f"/devflow/api/projects/{project}/features/60").json()
    head = story["branch"]["commit"]
    world = page.request.get("/devflow/api/fake/world").json()
    add_file(
        world,
        ".devflow/project.json",
        json.dumps(
            {
                "version": 1,
                "check": CHECK,
                "start": "bash .devflow/start.sh",
                "url": "http://localhost:5173/",
                "login": TRY_LOGIN,
            }
        ).encode(),
        branch=head,
    )
    devflow_world(world)
    given = page.request.put(
        "/devflow/api/tailscale-key",
        data={"key": "tskey-client-k1234-e2e"},
        headers={"Origin": base_url},
    )
    assert given.status == 200, given.text()
    return project


def _try_card(page: Page) -> Locator:
    """The card "Try it" on a feature's page."""
    return page.get_by_role("article", name="Try it")


def _move_copy(page: Page, base_url: str, state: str, **fields) -> None:
    """Moves the owner's copy to `state` through the fake, as its machine
    and worker will."""
    copy = page.request.get("/devflow/api/copy").json()
    moved = page.request.post(
        f"/devflow/api/fake/copies/{copy['id']}",
        data={"state": state, **fields},
        headers={"Origin": base_url},
    )
    assert moved.status == 204, moved.text()


def _serve_the_copy(page: Page) -> None:
    """Answers the copy's address in this browser, which no copy runs
    behind in the e2e suite."""
    page.context.route(
        f"{TRY_ADDRESS}**",
        lambda route: route.fulfill(
            status=200,
            content_type="text/html",
            body="<!doctype html><title>The copy</title><h1>The copy</h1>",
        ),
    )


def test_a_feature_is_tried_and_closed(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    page.context.grant_permissions(
        ["clipboard-read", "clipboard-write"], origin=base_url
    )
    project = _tryable_feature(page, base_url, devflow_world)
    page.goto(f"/devflow/projects/{project}/features/60")

    # Not tried: what it is, that building waits meanwhile, and Try it, a
    # secondary button beside the way to done, first in that column.
    card = _try_card(page)
    expect(card).to_be_visible()
    expect(card.get_by_text("Not tried", exact=True)).to_be_visible()
    expect(
        card.get_by_text("Open this feature as it is now, with made up data.")
    ).to_be_visible()
    expect(
        card.get_by_text("Building in Personal-platform waits while you try it.")
    ).to_be_visible()
    assert card.evaluate("node => node.parentElement.firstElementChild === node")
    expect(
        page.get_by_role("list", name="The way to done").get_by_text("Try it")
    ).to_have_count(0)
    _look(page, "try-ready")

    # Asked for: it waits for the worker whose place it takes, which builds
    # #62, the step list says so and how long it has taken.
    card.get_by_role("button", name="Try it").click()
    expect(card.get_by_text("Waiting for a worker", exact=True)).to_be_visible()
    steps = card.get_by_role("list", name="Starting the copy")
    expect(steps.get_by_text("Finding a place")).to_be_visible()
    expect(card.get_by_text("Waits for Show each feature to finish")).to_be_visible()
    expect(card.get_by_text(re.compile(r"\d+ s so far"))).to_be_visible()
    expect(
        card.get_by_text("The first start takes a while; the next ones are faster.")
    ).to_be_visible()
    # Said by a toast, which is let go before the picture.
    toast = page.get_by_text("Trying The feature's branch", exact=True)
    expect(toast).to_be_hidden(timeout=15_000)
    _look(page, "try-waiting")

    # Through its states in the fake world, read every two seconds.
    _move_copy(page, base_url, "building")
    expect(card.get_by_text("Building", exact=True).first).to_be_visible(timeout=10_000)
    expect(card.get_by_text("builds the feature's branch.")).to_be_visible()
    _move_copy(page, base_url, "starting")
    expect(card.get_by_text("The project starts with made up data.")).to_be_visible(
        timeout=10_000
    )
    _move_copy(page, base_url, "up", address=TRY_ADDRESS)
    link = card.get_by_role("link", name="Open The feature's branch")
    expect(link).to_be_visible(timeout=10_000)
    expect(card.get_by_text("Up", exact=True)).to_be_visible()
    expect(link).to_have_attribute("href", TRY_ADDRESS)
    expect(link).to_have_attribute("target", "_blank")
    expect(card.get_by_text(TRY_ADDRESS, exact=True)).to_be_visible()
    expect(card.get_by_text(TRY_LOGIN["user"], exact=True)).to_be_visible()
    expect(card.get_by_text(TRY_LOGIN["password"], exact=True)).to_be_visible()
    expect(card.get_by_text(re.compile(r"by itself at \d\d:\d\d"))).to_be_visible()
    card.get_by_role("button", name="Copy the password").click()
    expect(card.get_by_role("button", name="Copied the password")).to_be_visible()
    assert page.evaluate("navigator.clipboard.readText()") == TRY_LOGIN["password"]
    _look(page, "try-up")

    # Opened by its link, in a new tab.
    _serve_the_copy(page)
    with page.context.expect_page() as opened:
        link.click()
    tab = opened.value
    tab.wait_for_load_state()
    assert tab.url == TRY_ADDRESS
    expect(tab.get_by_role("heading", name="The copy")).to_be_visible()
    tab.close()

    # Running now has it as a row of its own, counted in no busy worker.
    page.goto("/devflow/running")
    row = page.get_by_role("article", name="You are trying The feature's branch")
    expect(row).to_be_visible()
    expect(row.get_by_role("link", name="Open The feature's branch")).to_have_attribute(
        "href", TRY_ADDRESS
    )
    expect(row.get_by_role("button", name="Close it")).to_be_visible()

    # Closed from its page.
    page.goto(f"/devflow/projects/{project}/features/60")
    card = _try_card(page)
    card.get_by_role("button", name="Close it").click()
    expect(card.get_by_text("Closed", exact=True)).to_be_visible()
    expect(card.get_by_text("Closed. Nothing in it was kept.")).to_be_visible()
    expect(card.get_by_role("button", name="Try it")).to_be_visible()
    assert page.request.get("/devflow/api/copy").json()["state"] == "ended"
    page.goto("/devflow/running")
    expect(
        page.get_by_role("article", name="You are trying The feature's branch")
    ).to_have_count(0)


def test_a_start_that_failed_shows_why(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _tryable_feature(page, base_url, devflow_world, next_running=False)
    page.goto(f"/devflow/projects/{project}/features/60")
    card = _try_card(page)
    card.get_by_role("button", name="Try it").click()
    # Its worker holds no run: it waits for that worker all the same.
    expect(
        card.get_by_text("Waits for a worker of Personal-platform to finish its card")
    ).to_be_visible()

    why = (
        "The project's start exited with 1 before it answered at "
        "http://localhost:5173/: npm error Missing script: dev"
    )
    expect(page.get_by_text("Trying The feature's branch", exact=True)).to_be_hidden(
        timeout=15_000
    )
    _move_copy(page, base_url, "building")
    _move_copy(page, base_url, "failed", problem=why)
    expect(card.get_by_text("Failed", exact=True)).to_be_visible(timeout=10_000)
    expect(card.get_by_text(why)).to_be_visible()
    expect(card.get_by_role("button", name="Try again")).to_be_visible()
    _look(page, "try-failed")

    # Its place given back, the fake worker asks for work again, as a real one
    # does, and takes #62; tried again, a new copy waits for it.
    taken = page.request.post(
        "/devflow/api/fake/worker/run",
        data={"project_id": project, "keep_running": True},
        headers={"Origin": base_url},
    )
    assert taken.status == 200, taken.text()
    failed = page.request.get("/devflow/api/copy").json()["id"]
    card.get_by_role("button", name="Try again").click()
    expect(card.get_by_text("Waiting for a worker", exact=True)).to_be_visible()
    expect(card.get_by_text("Waits for Show each feature to finish")).to_be_visible()
    again = page.request.get("/devflow/api/copy").json()
    assert again["id"] != failed
    assert again["state"] == "waiting"


def _copy_up(page: Page, base_url: str, project: str, **fields) -> Locator:
    """Asks for a copy of feature 60 from its page and takes it up through the
    fake, once the toast of asking is gone. The card "Try it"."""
    page.goto(f"/devflow/projects/{project}/features/60")
    card = _try_card(page)
    card.get_by_role("button", name="Try it").click()
    expect(card.get_by_text("Waiting for a worker", exact=True)).to_be_visible()
    expect(page.get_by_text("Trying The feature's branch", exact=True)).to_be_hidden(
        timeout=15_000
    )
    _move_copy(page, base_url, "building")
    _move_copy(page, base_url, "starting")
    _move_copy(page, base_url, "up", address=TRY_ADDRESS, **fields)
    expect(card.get_by_role("link", name="Open The feature's branch")).to_be_visible(
        timeout=10_000
    )
    return card


def test_a_newer_version_is_offered(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _tryable_feature(page, base_url, devflow_world)
    card = _copy_up(page, base_url, project)
    first = page.request.get("/devflow/api/copy").json()

    # Two commits pushed on the feature's branch while he tries it, the newest
    # with a .devflow/project.json a copy starts from, and the project read.
    for message in ("Tidy the plan", "Show the plan on the phone"):
        pushed = page.request.post(
            "/devflow/api/fake/push",
            data={
                "repository": REPOSITORY,
                "branch": FEATURE_BRANCH,
                "message": message,
            },
            headers={"Origin": base_url},
        )
        assert pushed.status == 200, pushed.text()
    head = pushed.json()["commit"]
    world = page.request.get("/devflow/api/fake/world").json()
    add_file(
        world,
        ".devflow/project.json",
        json.dumps(
            {
                "version": 1,
                "check": CHECK,
                "start": "bash .devflow/start.sh",
                "url": "http://localhost:5173/",
                "login": TRY_LOGIN,
            }
        ).encode(),
        branch=head,
    )
    devflow_world(world)
    refreshed = page.request.post(
        f"/devflow/api/projects/{project}/refresh", headers={"Origin": base_url}
    )
    assert refreshed.status == 204, refreshed.text()

    # The card says so, and nothing happens to the copy that is up.
    page.reload()
    card = _try_card(page)
    offer = card.get_by_role("region", name="A newer version")
    expect(
        offer.get_by_text("There is a newer version, 2 changes ahead.")
    ).to_be_visible(timeout=10_000)
    expect(card.get_by_role("link", name="Open The feature's branch")).to_be_visible()
    expect(card.get_by_text("Up", exact=True)).to_be_visible()
    now = page.request.get("/devflow/api/copy").json()
    assert (now["id"], now["commit"], now["state"]) == (
        first["id"],
        first["commit"],
        "up",
    )
    _look(page, "try-newer", middle=offer)

    # Started again with it: a new copy of the newest commit, on the same
    # machine, its time starting anew.
    offer.get_by_role("button", name="Start again with it").click()
    expect(card.get_by_text("Waiting for a worker", exact=True)).to_be_visible()
    again = page.request.get("/devflow/api/copy").json()
    assert again["id"] != first["id"]
    assert again["commit"] == head
    assert again["machine"] == first["machine"]
    assert again["close_at"] is None


def test_more_time_is_given(
    page: Page, invite_code: str, base_url: str, viewport: str, devflow_world
):
    register_and_log_in(page, invite_code, base_url)
    project = _tryable_feature(page, base_url, devflow_world)
    # Up an hour and fifty minutes ago, so it closes by itself in ten.
    card = _copy_up(page, base_url, project, up_minutes_ago=110)

    # From fifteen minutes before its end the card says so, in the needs you
    # colours, and nothing under Needs you counts it.
    expect(card.get_by_text("Closing soon", exact=True)).to_be_visible()
    soon = card.get_by_text(re.compile(r"^It closes by itself in (10|9) min, at"))
    expect(soon).to_be_visible()
    expect(soon).to_contain_text(re.compile(r"at \d\d:\d\d\.$"))
    _look(
        page,
        "try-closing-soon",
        middle=card.get_by_role("button", name="Keep it two more hours"),
    )
    copy = page.request.get("/devflow/api/copy").json()
    up_at = datetime.fromisoformat(copy["up_at"])
    assert datetime.fromisoformat(copy["latest_close_at"]) == up_at + timedelta(hours=8)

    # Kept two more hours: its end moves, and it no longer says it closes soon.
    card.get_by_role("button", name="Keep it two more hours").click()
    expect(
        page.get_by_text("Two more hours for The feature's branch", exact=True)
    ).to_be_visible()
    expect(soon).to_be_hidden()
    expect(card.get_by_text("Up", exact=True)).to_be_visible()
    copy = page.request.get("/devflow/api/copy").json()
    assert datetime.fromisoformat(copy["close_at"]) == up_at + timedelta(hours=4)

    # Twice more, and it closes eight hours after it was up, never later: there
    # is no more time to give.
    for hours in (6, 8):
        card.get_by_role("button", name="Keep it two more hours").click()
        for _ in range(50):
            close_at = page.request.get("/devflow/api/copy").json()["close_at"]
            if datetime.fromisoformat(close_at) == up_at + timedelta(hours=hours):
                break
            page.wait_for_timeout(200)
        assert datetime.fromisoformat(close_at) == up_at + timedelta(hours=hours)
    expect(card.get_by_role("button", name="Keep it two more hours")).to_have_count(0)
    expect(card.get_by_role("button", name="Close it")).to_be_visible()
    refused = page.request.post(
        "/devflow/api/copy/more-time", headers={"Origin": base_url}
    )
    assert refused.status == 409, refused.text()


def test_everything_works_at_phone_width(
    page: Page, invite_code: str, base_url: str, devflow_world
):
    page.set_viewport_size(VIEWPORTS["phone"])
    register_and_log_in(page, invite_code, base_url)
    project = _tryable_feature(page, base_url, devflow_world)
    page.goto(f"/devflow/projects/{project}/features/60")
    card = _try_card(page)
    expect(card).to_be_visible()
    assert_nothing_scrolls_sideways(page)

    card.get_by_role("button", name="Try it").click()
    expect(card.get_by_text("Waiting for a worker", exact=True)).to_be_visible()
    assert_nothing_scrolls_sideways(page)

    _move_copy(page, base_url, "building")
    _move_copy(page, base_url, "starting")
    _move_copy(page, base_url, "up", address=TRY_ADDRESS)
    link = card.get_by_role("link", name="Open The feature's branch")
    expect(link).to_be_visible(timeout=10_000)
    assert_nothing_scrolls_sideways(page)
    for name in ("Copy the address", "Copy the user", "Copy the password"):
        expect(card.get_by_role("button", name=name)).to_be_visible()
    _serve_the_copy(page)
    with page.context.expect_page() as opened:
        link.click()
    assert opened.value.url == TRY_ADDRESS
    opened.value.close()

    page.goto("/devflow/running")
    row = page.get_by_role("article", name="You are trying The feature's branch")
    expect(row).to_be_visible()
    assert_nothing_scrolls_sideways(page)
    row.get_by_role("button", name="Close it").click()
    expect(row).to_have_count(0)
