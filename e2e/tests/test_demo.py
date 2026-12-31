"""The platform filled by demo/seed, as a copy of a feature is: every part of
it works when pressed, and every page follows the look. The seed runs for this
test's own account, as .devflow/start.sh runs it for the copy's. See
demo/README.md."""

import os
import re
import subprocess
import uuid
from pathlib import Path

import pytest
from playwright.sync_api import Page, expect

from conftest import SCREENSHOTS, log_in, open_home, register
from look import (
    assert_active_is_inverted,
    assert_headings_are_capitals,
    assert_nothing_active_is_amber,
    assert_nothing_scrolls_sideways,
)

REPOSITORY = Path(__file__).parents[2]
AXE = REPOSITORY / "design/ui/node_modules/axe-core/axe.min.js"


# The seed fills a copy Dev flow starts, beside its services, and its
# keep-alive reaches Dev flow on its own port there; never the hosted platform.
pytestmark = pytest.mark.dev_stack_only(
    reason="demo/seed fills a copy Dev flow starts, never the hosted platform"
)


def _filled(page: Page, invite_code: str, base_url: str) -> None:
    """A new account, filled by the seed as a copy's is, and logged in."""
    email, password = register(page, invite_code)
    environ = {k: v for k, v in os.environ.items() if not k.startswith("DEMO_")}
    environ.update(
        DEVFLOW="1",
        DEMO_URL=base_url,
        DEMO_ORIGIN=base_url,
        DEMO_USER=email,
        DEMO_PASSWORD=password,
        DEMO_KEEP_ALIVE_LOG=os.path.join(
            os.environ.get("TMPDIR", "/tmp"), f"demo-keep-alive-{uuid.uuid4()}.log"
        ),
    )
    seeded = subprocess.run(
        [str(REPOSITORY / "demo/seed")],
        check=False,
        cwd=REPOSITORY,
        env=environ,
        capture_output=True,
        text=True,
        timeout=300,
    )
    assert seeded.returncode == 0, seeded.stdout + seeded.stderr
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")


def _project(page: Page, name: str) -> str:
    listed = page.request.get("/devflow/api/projects").json()
    listed = listed["projects"] if isinstance(listed, dict) else listed
    return next(project["id"] for project in listed if project["name"] == name)


def _queue_row(page: Page, title: str):
    return page.get_by_role("navigation", name="The queue").get_by_role(
        "link", name=re.compile(rf"^{re.escape(title)} ")
    )


def test_every_part_of_the_seed_works(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    _filled(page, invite_code, base_url)
    ledgerline = _project(page, "ledgerline")
    trailnotes = _project(page, "trailnotes")

    # A decision of the ready feature, answered from its page.
    page.goto(f"/devflow/projects/{ledgerline}/features/20")
    wants = page.get_by_role("article", name="What the agents want you to know")
    wants.get_by_role("link", name=re.compile("Should a transfer between")).click()
    page.get_by_role("button", name="Keep the agent's choice").click()
    expect(page.get_by_role("article", name="Your answer")).to_contain_text(
        "You kept the agent's choice."
    )

    # The ready feature merged into main, from Needs you.
    page.goto("/devflow")
    _queue_row(page, "A report for each month").click()
    page.get_by_role("button", name="Merge into main").click()
    dialog = page.get_by_role("dialog", name="Merge feature #20 into main?")
    expect(dialog).to_contain_text("Merging confirms 1 decision you have not answered.")
    dialog.get_by_role("button", name="Merge").click()
    expect(page.get_by_text("Merged feature #20")).to_be_visible()

    # The stopped card run again, with a hint.
    page.goto(f"/devflow/projects/{trailnotes}/cards/7")
    now = page.get_by_role("article", name="What now?")
    now.get_by_label("A hint for the agent, if you have one").fill(
        "Keep every time in UTC inside the writer."
    )
    now.get_by_role("button", name="Run again").click()
    expect(page.get_by_text("Commented on #7; it runs again")).to_be_visible()

    # The owner's step that can be done, done.
    page.goto("/devflow")
    _queue_row(page, "Renew the domain ledgerline.app").click()
    step = page.get_by_role("article", name="Renew the domain ledgerline.app")
    step.get_by_role("button", name="Mark as done").click()
    expect(page.get_by_text("This no longer needs you.")).to_be_visible(timeout=15_000)

    # A card that is due, graded.
    page.goto("/review")
    page.get_by_role("link", name="Start everything").click()
    page.get_by_role("button", name="Show answer").click()
    page.get_by_role("button", name=re.compile(r"^Good · ")).click()
    expect(page.get_by_text(re.compile(r"^2 of \d+$"))).to_be_visible()


def _look(page: Page, name: str | None, viewport: str) -> None:
    """The look checks every page is held to, the accessibility check, and,
    with a name, its picture: the window as tall as the page, so the phone's
    fixed tab bar is at its foot rather than over what it holds."""
    page.evaluate("document.fonts.ready.then(() => null)")
    for check in (
        assert_headings_are_capitals,
        assert_nothing_scrolls_sideways,
        assert_active_is_inverted,
        assert_nothing_active_is_amber,
    ):
        check(page)
    if not page.evaluate("typeof axe !== 'undefined'"):
        page.add_script_tag(path=str(AXE))
    violations = page.evaluate(
        """() => axe.run().then(result => result.violations.map(v => ({
            id: v.id, targets: v.nodes.map(node => node.target.join(" ")),
        })))"""
    )
    assert violations == [], violations
    if name is None:
        return
    size = page.viewport_size
    tall = page.evaluate("() => document.documentElement.scrollHeight")
    page.set_viewport_size(
        {"width": size["width"], "height": max(size["height"], tall)}
    )
    SCREENSHOTS.mkdir(exist_ok=True)
    page.screenshot(path=str(SCREENSHOTS / f"{name}-{viewport}.png"))
    page.set_viewport_size(size)


def test_the_filled_platform_follows_the_look(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    _filled(page, invite_code, base_url)
    ledgerline = _project(page, "ledgerline")

    open_home(page)
    expect(page.get_by_role("article", name="Needs you")).to_contain_text(
        "Should a transfer between your own accounts"
    )
    expect(page.get_by_text("Working", exact=True).first).to_be_visible()
    _look(page, "demo-home", viewport)

    page.goto("/devflow")
    expect(_queue_row(page, "A report for each month")).to_be_visible()
    _look(page, "demo-needs-you", viewport)

    page.goto(f"/devflow/projects/{ledgerline}")
    expect(page.get_by_role("region", name="Board", exact=True)).to_contain_text(
        "Split a budget between two people"
    )
    _look(page, "demo-project", viewport)

    page.goto(f"/devflow/projects/{ledgerline}/features/10")
    expect(page.get_by_role("heading", level=1)).to_contain_text(
        "Budgets shared with a household"
    )
    _look(page, None, viewport)

    page.goto(f"/devflow/projects/{ledgerline}/cards/12")
    expect(page.get_by_role("heading", level=1)).to_contain_text(
        "Split a budget between two people"
    )
    _look(page, None, viewport)

    page.goto("/review")
    expect(page.get_by_role("list", name="By deck")).to_contain_text("Swedish history")
    _look(page, "demo-review", viewport)

    page.goto("/brain")
    expect(
        page.get_by_text(re.compile("Elin Marsh, a backend engineer"))
    ).to_be_visible()
    _look(page, None, viewport)
