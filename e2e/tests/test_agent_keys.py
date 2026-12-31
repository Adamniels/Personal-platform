"""The owner's agent keys, on /settings/agents, reached from "Agent keys" on
Settings, which the nav's user menu leads to: a key is made with a name, a
level and the password, shown once, listed with when it was last used, and
taken away. See "Agent keys" in Core/docs/core-architecture.md."""

import os
import re
import shutil
import subprocess
import warnings
from pathlib import Path

from playwright.sync_api import Page, expect

from conftest import capture, log_in, open_settings, register

EVERYTHING_HINT = "Only for a chat you sit in yourself."


def make_key(page: Page, name: str, level: str, password: str) -> None:
    page.fill("[name=name]", name)
    page.locator(f"input[name=level][value={level}]").check()
    page.fill("[name=current_password]", password)
    page.get_by_role("button", name="Make key").click()


def rows(page: Page):
    return page.locator(".key-row")


def assert_fits(page: Page) -> None:
    scroll_width = page.evaluate("document.documentElement.scrollWidth")
    assert scroll_width <= page.viewport_size["width"]


def test_owner_makes_a_key_and_takes_it_away(
    page: Page, base_url: str, invite_code: str, viewport: str
):
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")

    open_settings(page, base_url)
    page.get_by_role("main").get_by_role("link", name="Agent keys").click()
    expect(page).to_have_url(f"{base_url}/settings/agents")
    expect(page.get_by_role("heading", name="Agent keys")).to_be_visible()
    expect(page.get_by_text("No agent keys yet.")).to_be_visible()

    # A wrong password makes nothing, and the error is on its field.
    make_key(page, "Claude", "read", "not-the-password")
    expect(page.get_by_role("alert")).to_have_text(
        "Error: Current password is incorrect."
    )
    expect(page.locator("[name=name]")).to_have_value("")
    expect(rows(page)).to_have_count(0)

    make_key(page, "Claude on the laptop", "read", password)
    key = page.locator("code.key")
    expect(key).to_have_text(re.compile(r"^pak_[A-Za-z0-9_-]{43}$"))
    expect(page.get_by_text("It is not shown again.", exact=False)).to_be_visible()
    made = rows(page).filter(has_text="Claude on the laptop")
    expect(made).to_contain_text("read")
    expect(made).to_contain_text("never used")
    assert_fits(page)
    capture(page, "settings-agents-new-key")
    shown = key.inner_text()

    # Never shown again.
    page.goto("/settings/agents")
    expect(page.locator("code.key")).to_have_count(0)
    assert shown not in page.content()
    made = rows(page).filter(has_text="Claude on the laptop")
    expect(made).to_contain_text("never used")

    # One of each level, for the picture of the list.
    make_key(page, "Claude in the review chat", "change", password)
    make_key(page, "Claude, sitting with me", "everything", password)
    page.goto("/settings/agents")
    expect(rows(page)).to_have_count(3)
    everything = rows(page).filter(has_text="Claude, sitting with me")
    expect(everything.locator(".hint")).to_have_text(EVERYTHING_HINT)
    assert_fits(page)
    capture(page, "settings-agents")

    page.get_by_role("button", name="Take away Claude on the laptop").click()
    expect(page).to_have_url(f"{base_url}/settings/agents?taken=1")
    expect(page.get_by_role("status")).to_contain_text("Key taken away.")
    expect(rows(page)).to_have_count(2)
    expect(rows(page).filter(has_text="Claude on the laptop")).to_have_count(0)


def connect_command(base_url: str, key: str) -> str:
    return (
        "claude mcp remove platform --scope user 2>/dev/null; "
        "claude mcp add --transport http --scope user platform "
        f'{base_url}/mcp --header "Authorization: Bearer {key}"'
    )


def make_key_and_copy(page: Page, invite_code: str, base_url: str) -> tuple[str, str]:
    """Makes a key on /settings/agents and presses Copy under it: the key,
    and what the clipboard then holds."""
    page.context.grant_permissions(
        ["clipboard-read", "clipboard-write"], origin=base_url
    )
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    page.goto("/settings/agents")
    make_key(page, "Claude on the laptop", "change", password)
    key = page.locator("code.key").inner_text()
    made = page.get_by_role("region", name="Your new key")
    made.get_by_role("button", name="Copy").click()
    expect(made.get_by_role("button", name="Copied")).to_be_visible()
    return key, page.evaluate("navigator.clipboard.readText()")


def test_the_copied_command_connects_claude_code(
    page: Page, base_url: str, invite_code: str, viewport: str
):
    key, copied = make_key_and_copy(page, invite_code, base_url)
    made = page.get_by_role("region", name="Your new key")
    command = made.locator("pre.command")
    assert copied == command.inner_text()
    assert copied == connect_command(base_url, key)
    # The key alone stays above it, for any other client, and the line under
    # it says what to do with it.
    expect(made.locator("code.key")).to_have_text(key)
    expect(made).to_contain_text(
        "Paste it in a terminal on the computer where Claude Code runs, "
        "then start Claude Code again."
    )
    expect(made).to_contain_text("It is not shown again.")
    # The command wraps rather than pushing the page sideways on phone.
    assert_fits(page)
    capture(page, "agent-key-made")

    # Never on a later page.
    page.goto("/settings/agents")
    expect(page.locator("pre.command")).to_have_count(0)
    assert key not in page.content()


def test_copy_says_select_and_copy_it_where_the_clipboard_refuses(
    page: Page, base_url: str, invite_code: str
):
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    page.goto("/settings/agents")
    make_key(page, "Claude", "read", password)
    page.evaluate(
        "Object.defineProperty(navigator, 'clipboard', {value: {"
        "writeText: () => Promise.reject(new Error('refused'))}})"
    )
    made = page.get_by_role("region", name="Your new key")
    made.get_by_role("button", name="Copy").click()
    expect(made.get_by_role("button", name="Select and copy it")).to_be_visible()
    expect(made.locator("pre.command")).to_contain_text("claude mcp add")


# A stand-in for Claude Code's `claude`, first on PATH: its servers kept one
# per line in $FAKE_CLAUDE_SERVERS, as `<name> <url> <header>`, and, as
# Claude Code 2.1.358 does, `add` of a name already there and `remove` of one
# not there exit 1.
FAKE_CLAUDE = r"""#!/usr/bin/env bash
set -u
servers="$FAKE_CLAUDE_SERVERS"
touch "$servers"
[ "$1" = mcp ] || { echo "fake claude: only mcp" >&2; exit 2; }
shift
action="$1"; shift
name="" url="" header="" scope=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --scope) scope="$2"; shift 2 ;;
    --transport) [ "$2" = http ] || exit 2; shift 2 ;;
    --header) header="$2"; shift 2 ;;
    *) if [ -z "$name" ]; then name="$1"; else url="$1"; fi; shift ;;
  esac
done
[ "$scope" = user ] || { echo "fake claude: only user scope" >&2; exit 2; }
case "$action" in
  remove)
    grep -q "^$name " "$servers" || { echo "No user-scoped MCP server found with name: $name" >&2; exit 1; }
    grep -v "^$name " "$servers" > "$servers.new"; mv "$servers.new" "$servers"
    echo "Removed MCP server $name from user config" ;;
  add)
    if grep -q "^$name " "$servers"; then
      echo "MCP server $name already exists in user config" >&2; exit 1
    fi
    echo "$name $url $header" >> "$servers"
    echo "Added HTTP MCP server $name with URL: $url to user config" ;;
  *) exit 2 ;;
esac
"""


def run_copied(command: str, home: Path, servers: list[str]) -> list[str]:
    """Runs `command` as the owner's terminal would, zsh, or bash where zsh is
    missing, with the fake `claude` holding `servers` first: the servers it
    holds after."""
    bin_dir = home / "bin"
    bin_dir.mkdir(exist_ok=True)
    claude = bin_dir / "claude"
    claude.write_text(FAKE_CLAUDE)
    claude.chmod(0o755)
    held = home / "servers"
    held.write_text("".join(f"{line}\n" for line in servers))
    shell = shutil.which("zsh")
    if shell is None:
        warnings.warn("zsh is missing, so the copied command ran with bash -c")
        shell = shutil.which("bash")
    env = {
        "PATH": f"{bin_dir}{os.pathsep}{os.environ['PATH']}",
        "HOME": str(home),
        "FAKE_CLAUDE_SERVERS": str(held),
    }
    subprocess.run([shell, "-c", command], env=env, check=True, timeout=30)
    return held.read_text().splitlines()


def test_the_command_replaces_an_old_platform_server(
    page: Page, base_url: str, invite_code: str, tmp_path: Path
):
    key, copied = make_key_and_copy(page, invite_code, base_url)
    other = "github https://example.com/mcp Authorization: Bearer theirs"
    new = f"platform {base_url}/mcp Authorization: Bearer {key}"

    # With one already there, with an older key: replaced, and no other
    # server touched.
    old = f"platform {base_url}/mcp Authorization: Bearer pak_older"
    before = tmp_path / "before"
    before.mkdir()
    assert run_copied(copied, before, [other, old]) == [other, new]

    # With none: added.
    fresh = tmp_path / "fresh"
    fresh.mkdir()
    assert run_copied(copied, fresh, []) == [new]
