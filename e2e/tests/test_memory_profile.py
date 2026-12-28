"""The memory centre's About you and Rules pages: adding, correcting and
retiring entries by hand, and their earlier versions. See "The memory centre"
in Brain/README.md and "Editing changes provenance, and every edit records a
judgment" in Brain/docs/trust-model.md."""

import re
from pathlib import Path

import pytest
from playwright.sync_api import Browser, Locator, Page, expect

from conftest import capture, expect_menu_drawn, go_to_page, register_and_log_in

THEMES = ["light", "dark"]
AXE = Path(__file__).parents[2] / "design/ui/node_modules/axe-core/axe.min.js"
STORAGE_KEY = "platform-theme"
RULES_LINE = (
    "How the platform and its agents should work with you. "
    "A rule applies everywhere, at once."
)
# "13 Nov 2026, 09:41", the form a version's date is shown in.
DATE = re.compile(r"^\d{1,2} [A-Z][a-z]{2,3} \d{4}, \d{2}:\d{2}$")


def open_memory(
    page: Page, invite_code: str, base_url: str, path: str = "/brain"
) -> None:
    register_and_log_in(page, invite_code, base_url)
    page.goto(path)
    expect(page.get_by_role("heading", level=1)).to_be_visible()


def panel(page: Page, name: str) -> Locator:
    return page.get_by_role("main")


def card(page: Page, name: str) -> Locator:
    """A category's row on About you."""
    return panel(page, "About you").get_by_role("region", name=name, exact=True)


def entry(scope: Locator, text: str) -> Locator:
    return scope.get_by_role("listitem").filter(has_text=text)


def toast(page: Page, text: str) -> Locator:
    return page.get_by_role("status").filter(has_text=text)


def choose(row: Locator, item: str) -> None:
    """Chooses an item of an entry's "⋯" menu."""
    row.get_by_role("button", name="Actions for this entry", exact=True).click()
    row.get_by_role("menuitem", name=item, exact=True).click()


def menu_items(row: Locator) -> list[str]:
    """What an entry's "⋯" menu offers, closing it again."""
    button = row.get_by_role("button", name="Actions for this entry", exact=True)
    button.click()
    items = row.get_by_role("menuitem")
    expect(items.first).to_be_visible()
    offered = items.all_inner_texts()
    # Focus is on its first item, so Escape closes it.
    row.page.keyboard.press("Escape")
    expect(items).to_have_count(0)
    return offered


def add_profile_entry(page: Page, category: str, text: str) -> None:
    """Adds an entry through the page's primary button, Add, which asks what
    it is, About you first, and then its category."""
    profile = panel(page, "About you")
    profile.get_by_role("button", name="Add", exact=True).click()
    form = profile.get_by_role("form", name="Add to memory")
    expect(form.get_by_role("radio", name="About you")).to_be_checked()
    form.get_by_label("Category").select_option(label=category)
    form.get_by_label("New entry").fill(text)
    form.get_by_role("button", name="Save", exact=True).click()
    expect(entry(card(page, category), text)).to_be_visible()


def add_rule(page: Page, text: str) -> None:
    rules = panel(page, "Rules")
    rules.get_by_role("button", name="Add rule", exact=True).click()
    rules.get_by_role("form", name="Add to memory").get_by_label("New rule").fill(text)
    rules.get_by_role("button", name="Save", exact=True).click()
    expect(entry(rules, text)).to_be_visible()


def correct(scope: Locator, old: str, new: str, label: str) -> None:
    choose(entry(scope, old), "Edit")
    field = scope.get_by_label(label, exact=True)
    expect(field).to_have_value(old)
    field.fill(new)
    scope.get_by_role("button", name="Save", exact=True).click()
    expect(entry(scope, new)).to_be_visible()


def retire_and_undo(page: Page, scope: Locator, text: str) -> None:
    choose(entry(scope, text), "Retire")
    dialog = page.get_by_role("dialog", name="Retire this entry?")
    expect(dialog).to_be_visible()
    expect(
        dialog.get_by_text(
            "It stops being used. It stays in Everything, where you can bring it back."
        )
    ).to_be_visible()
    dialog.get_by_role("button", name="Retire entry", exact=True).click()

    expect(dialog).to_be_hidden()
    expect(entry(scope, text)).to_have_count(0)
    retired = toast(page, "Entry retired")
    expect(retired).to_be_visible()

    retired.get_by_role("button", name="Undo", exact=True).click()
    expect(entry(scope, text)).to_be_visible()


def test_i_can_add_a_profile_entry_and_it_stays(
    page: Page, invite_code: str, base_url: str
):
    open_memory(page, invite_code, base_url)

    add_profile_entry(page, "Values", "Honesty over comfort")

    expect(toast(page, "Entry saved")).to_be_visible()
    # Only under Values.
    expect(
        entry(panel(page, "About you").get_by_role("region"), "Honesty over comfort")
    ).to_have_count(1)
    page.reload()
    expect(entry(card(page, "Values"), "Honesty over comfort")).to_be_visible()


def test_i_can_correct_an_entry_and_see_its_earlier_version(
    page: Page, invite_code: str, base_url: str
):
    open_memory(page, invite_code, base_url)
    add_profile_entry(page, "Values", "Honesty over comfort")
    values = card(page, "Values")
    # An entry never edited has no earlier versions to show.
    assert menu_items(entry(values, "Honesty over comfort")) == ["Edit", "Retire"]

    correct(values, "Honesty over comfort", "Honesty, said kindly", "Entry")

    expect(entry(values, "Honesty over comfort")).to_have_count(0)
    current = entry(values, "Honesty, said kindly")
    assert menu_items(current) == ["Edit", "Earlier versions", "Retire"]
    choose(current, "Earlier versions")
    versions = current.get_by_role("list", name="Earlier versions")
    expect(versions.get_by_role("listitem")).to_have_count(1)
    old = versions.get_by_role("listitem").first
    expect(old).to_contain_text("Honesty over comfort")
    date = old.locator("time")
    expect(date).to_have_text(DATE)
    expect(date).to_have_css("font-family", re.compile("JetBrains Mono"))

    page.reload()
    expect(entry(card(page, "Values"), "Honesty, said kindly")).to_be_visible()


def test_i_can_retire_an_entry_and_bring_it_back(
    page: Page, invite_code: str, base_url: str
):
    open_memory(page, invite_code, base_url)
    add_profile_entry(page, "Goals", "Finish the degree")

    retire_and_undo(page, card(page, "Goals"), "Finish the degree")

    page.reload()
    expect(entry(card(page, "Goals"), "Finish the degree")).to_be_visible()


def test_i_can_add_correct_and_retire_a_rule(
    page: Page, invite_code: str, base_url: str
):
    open_memory(page, invite_code, base_url, "/brain/rules")
    rules = panel(page, "Rules")
    expect(rules.get_by_text(RULES_LINE, exact=True)).to_be_visible()

    add_rule(page, "Answer in English")
    expect(toast(page, "Entry saved")).to_be_visible()
    add_rule(page, "Keep answers short")
    # In the order they were made, oldest first.
    expect(rules.get_by_role("listitem")).to_have_text(
        [re.compile("Answer in English"), re.compile("Keep answers short")]
    )

    correct(rules, "Answer in English", "Answer in English, always", "Rule")
    # A correction keeps its place.
    expect(rules.get_by_role("listitem")).to_have_text(
        [re.compile("Answer in English, always"), re.compile("Keep answers short")]
    )

    retire_and_undo(page, rules, "Keep answers short")

    page.reload()
    expect(panel(page, "Rules").get_by_role("listitem")).to_have_text(
        [re.compile("Answer in English, always"), re.compile("Keep answers short")]
    )


def test_another_account_sees_none_of_it(
    page: Page,
    browser: Browser,
    base_url: str,
    invite_code: str,
    another_invite_code: str,
):
    open_memory(page, invite_code, base_url)
    add_profile_entry(page, "Identity", "A student in Uppsala")
    go_to_page(page, "Rules")
    add_rule(page, "Answer in English")

    other = browser.new_context(ignore_https_errors=True, base_url=base_url)
    try:
        stranger = other.new_page()
        open_memory(stranger, another_invite_code, base_url)
        for name in ["Identity", "Goals", "Values"]:
            expect(card(stranger, name)).to_be_visible()
        expect(
            panel(stranger, "About you").get_by_role("region").get_by_role("listitem")
        ).to_have_count(0)
        expect(
            card(stranger, "Identity").get_by_text("Nothing here yet.")
        ).to_be_visible()

        go_to_page(stranger, "Rules")
        expect(
            panel(stranger, "Rules").get_by_text("No rules yet", exact=True)
        ).to_be_visible()
        expect(panel(stranger, "Rules").get_by_role("listitem")).to_have_count(0)
    finally:
        other.close()


def violations(page: Page) -> list[dict]:
    page.evaluate("document.fonts.ready.then(() => null)")
    if not page.evaluate("typeof axe !== 'undefined'"):
        page.add_script_tag(path=str(AXE))
    return page.evaluate(
        """() => axe.run().then(result => result.violations.map(v => ({
            id: v.id,
            targets: v.nodes.map(node => node.target.join(" ")),
        })))"""
    )


@pytest.mark.parametrize("theme", THEMES)
def test_about_you_and_rules_pass_the_accessibility_check(
    page: Page, invite_code: str, base_url: str, viewport: str, theme: str
):
    open_memory(page, invite_code, base_url)
    page.evaluate(f"localStorage.setItem('{STORAGE_KEY}', '{theme}')")
    page.reload()
    expect(page.locator("html")).to_have_attribute("data-theme", theme)
    add_profile_entry(page, "Values", "Honesty over comfort")
    add_profile_entry(
        page,
        "How you work",
        "Long focused blocks in the morning, meetings after lunch",
    )
    correct(
        card(page, "Values"), "Honesty over comfort", "Honesty, said kindly", "Entry"
    )
    choose(entry(card(page, "Values"), "Honesty, said kindly"), "Earlier versions")
    # The bar has drawn once more with the account, so it is checked whole.
    expect_menu_drawn(page)
    # The saved toasts have left, so the page is captured as it rests.
    expect(page.get_by_role("status").filter(has_text="Entry saved")).to_have_count(
        0, timeout=10_000
    )

    assert violations(page) == []
    capture(page, f"memory-about-you-{theme}")

    goals = card(page, "Goals")
    goals.get_by_role("button", name="+ Add", exact=True).click()
    choose(entry(card(page, "How you work"), "Long focused"), "Edit")
    assert violations(page) == []
    capture(page, f"memory-about-you-editing-{theme}")

    go_to_page(page, "Rules")
    add_rule(page, "Answer in English")
    add_rule(page, "When I ask for a review, list the problems before the praise")
    expect(page.get_by_role("status").filter(has_text="Entry saved")).to_have_count(
        0, timeout=10_000
    )
    assert violations(page) == []
    capture(page, f"memory-rules-{theme}")
