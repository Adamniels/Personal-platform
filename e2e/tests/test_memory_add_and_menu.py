"""The memory centre's one way to add, which asks first what it is, each
entry's "⋯" menu on About you, Rules and History, and the quiet badge on
what came through an agent key. See "The memory centre" in Brain/README.md."""

import json
import re
from datetime import date

from playwright.sync_api import Locator, Page, expect

from conftest import capture, expect_menu_drawn, go_to_page, log_in, register

KINDS = [
    (
        "About you",
        "Who you are, your goals, values, interests, preferences or how you work.",
    ),
    ("Rule", "How agents should work with you. It holds until you retire it."),
    (
        "Going on now",
        "Something true now. You are asked again if nothing supports it for 60 days.",
    ),
    ("Happened", "Something that happened, with when. It stays true."),
    ("Decision", "What you decided and why."),
]
MENU = "Actions for this entry"
THROUGH = "Came through an agent key"


def open_memory(page: Page, invite_code: str, base_url: str) -> str:
    """Registers, logs in and opens About you; the account's password."""
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    page.goto("/brain")
    expect(page.get_by_role("heading", level=1)).to_have_text("About you")
    return password


def main(page: Page) -> Locator:
    return page.get_by_role("main")


def category(page: Page, name: str) -> Locator:
    return main(page).get_by_role("region", name=name, exact=True)


def entry(scope: Locator, text: str) -> Locator:
    return scope.get_by_role("listitem").filter(has_text=text)


def add_form(page: Page) -> Locator:
    return main(page).get_by_role("form", name="Add to memory")


def open_add(page: Page) -> Locator:
    main(page).get_by_role("button", name="Add", exact=True).click()
    form = add_form(page)
    expect(form).to_be_visible()
    return form


def save(form: Locator) -> None:
    form.get_by_role("button", name="Save", exact=True).click()
    expect(form).to_be_hidden()


def rested(page: Page) -> None:
    """The toasts gone and the fonts in, so a picture shows the page at rest."""
    expect(page.get_by_role("status").filter(has_text="saved")).to_have_count(
        0, timeout=10_000
    )
    page.evaluate("document.fonts.ready.then(() => null)")


def test_add_asks_what_it_is(page: Page, invite_code: str, base_url: str):
    open_memory(page, invite_code, base_url)
    # The page's one primary button is Add, in its header.
    header = main(page).locator("header")
    expect(header.get_by_role("button", name="Add", exact=True)).to_be_visible()
    expect(main(page).get_by_role("button", name="Add", exact=True)).to_have_count(1)
    form = open_add(page)

    choice = form.get_by_role("group", name="What is it?")
    radios = choice.get_by_role("radio")
    expect(radios).to_have_count(len(KINDS))
    for index, (name, line) in enumerate(KINDS):
        radio = radios.nth(index)
        expect(radio).to_have_accessible_name(name)
        expect(radio).to_have_accessible_description(line)
        expect(choice.get_by_text(line, exact=True)).to_be_visible()
    expect(form.get_by_role("radio", name="About you")).to_be_checked()

    # About you, with its category, shows under that category.
    form.get_by_label("Category").select_option(label="Values")
    form.get_by_label("New entry").fill("Honesty over comfort")
    save(form)
    expect(entry(category(page, "Values"), "Honesty over comfort")).to_be_visible()

    # Going on now shows under Right now.
    form = open_add(page)
    form.get_by_role("radio", name="Going on now").check()
    form.get_by_label("What is going on").fill("Writing the memory centre")
    save(form)
    expect(
        entry(category(page, "Going on now"), "Writing the memory centre")
    ).to_be_visible()

    # A rule is saved on Rules, which the toast leads to.
    form = open_add(page)
    form.get_by_role("radio", name="Rule").check()
    expect(form.get_by_label("Category")).to_have_count(0)
    form.get_by_label("New rule").fill("Answer in English")
    save(form)
    toast = page.get_by_role("status").filter(has_text="Entry saved on Rules")
    expect(toast).to_be_visible()
    expect(main(page).get_by_text("Answer in English")).to_have_count(0)

    # Something that happened, with its day, and a decision, with its reason,
    # are saved on History.
    form = open_add(page)
    form.get_by_role("radio", name="Happened").check()
    form.get_by_label("What happened").fill("Started the MSc")
    form.get_by_label("Day", exact=True).fill("2025-09-01")
    save(form)
    form = open_add(page)
    form.get_by_role("radio", name="Decision").check()
    form.get_by_label("What was decided").fill("The brain is its own service")
    form.get_by_label("Why", exact=True).fill("Splitting memory failed")
    save(form)
    decided = page.get_by_role("status").filter(has_text="Decision saved on History")
    expect(decided).to_be_visible()

    decided.get_by_role("button", name="Go to History", exact=True).click()
    expect(page).to_have_url(f"{base_url}/brain/history")
    history = main(page).get_by_role("list", name="History")
    expect(entry(history, "Started the MSc")).to_be_visible()
    expect(
        history.get_by_role("link", name="The brain is its own service")
    ).to_be_visible()

    go_to_page(page, "Rules")
    expect(entry(main(page), "Answer in English")).to_be_visible()


def test_a_categorys_add_has_the_kind_chosen(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_memory(page, invite_code, base_url)
    goals = category(page, "Goals")
    goals.get_by_role("button", name="+ Add", exact=True).click()

    form = goals.get_by_role("form", name="Add to memory")
    expect(form.get_by_role("radio", name="About you")).to_be_checked()
    expect(form.get_by_label("Category")).to_have_value("goals")
    # The kind is chosen, so the text has the focus.
    expect(form.get_by_label("New entry")).to_be_focused()
    form.get_by_label("New entry").fill("Finish the degree")
    save(form)

    expect(entry(goals, "Finish the degree")).to_be_visible()
    expect(entry(category(page, "Values"), "Finish the degree")).to_have_count(0)
    page.reload()
    expect(entry(category(page, "Goals"), "Finish the degree")).to_be_visible()

    # The picture: About you's Add open, asking what it is.
    expect_menu_drawn(page)
    rested(page)
    form = open_add(page)
    form.get_by_role("radio", name="Decision").check()
    form.get_by_role("radio", name="About you").check()
    capture(page, "memory-add")


def menu_items(row: Locator) -> list[str]:
    """What an entry's menu offers, the menu left closed again."""
    button = row.get_by_role("button", name=MENU, exact=True)
    button.click()
    items = row.get_by_role("menuitem")
    expect(items.first).to_be_focused()
    offered = items.all_inner_texts()
    row.page.keyboard.press("Escape")
    expect(items).to_have_count(0)
    expect(button).to_be_focused()
    return offered


def test_an_entrys_actions_are_in_its_menu(
    page: Page, invite_code: str, base_url: str, viewport: str
):
    open_memory(page, invite_code, base_url)
    form = open_add(page)
    form.get_by_label("Category").select_option(label="Values")
    form.get_by_label("New entry").fill("Honesty over comfort")
    save(form)
    values = category(page, "Values")
    row = entry(values, "Honesty over comfort")
    # Only the menu: no Edit or Retire of its own.
    expect(row.get_by_role("button")).to_have_count(1)
    assert menu_items(row) == ["Edit", "Retire"]

    # Edit, with the keyboard: Enter opens the menu on its first item.
    button = row.get_by_role("button", name=MENU, exact=True)
    button.focus()
    page.keyboard.press("Enter")
    expect(row.get_by_role("menuitem", name="Edit")).to_be_focused()
    page.keyboard.press("Enter")
    field = values.get_by_label("Entry", exact=True)
    expect(field).to_be_focused()
    expect(field).to_have_value("Honesty over comfort")
    field.fill("Honesty, said kindly")
    values.get_by_role("button", name="Save", exact=True).click()
    row = entry(values, "Honesty, said kindly")
    expect(row.get_by_role("button", name=MENU)).to_be_focused()

    # Earlier versions, now there is one, with the keyboard: Down, then Enter.
    assert menu_items(row) == ["Edit", "Earlier versions", "Retire"]
    page.keyboard.press("ArrowDown")
    expect(row.get_by_role("menuitem", name="Edit")).to_be_focused()
    page.keyboard.press("ArrowDown")
    page.keyboard.press("Enter")
    versions = row.get_by_role("list", name="Earlier versions")
    expect(versions.get_by_role("listitem")).to_have_text(
        [re.compile("Honesty over comfort")]
    )

    # The picture: the menu open on an entry.
    expect_menu_drawn(page)
    rested(page)
    row.get_by_role("button", name=MENU).click()
    expect(row.get_by_role("menu", name=MENU)).to_be_visible()
    capture(page, "entry-menu")
    page.keyboard.press("Escape")

    # Retire asks as before, and Undo brings it back.
    row.get_by_role("button", name=MENU).click()
    row.get_by_role("menuitem", name="Retire", exact=True).click()
    dialog = page.get_by_role("dialog", name="Retire this entry?")
    dialog.get_by_role("button", name="Retire entry", exact=True).click()
    expect(entry(values, "Honesty, said kindly")).to_have_count(0)
    page.get_by_role("status").filter(has_text="Entry retired").get_by_role(
        "button", name="Undo"
    ).click()
    expect(entry(values, "Honesty, said kindly")).to_be_visible()

    # On Rules: Edit, Earlier versions and Retire, with the keyboard too.
    go_to_page(page, "Rules")
    main(page).get_by_role("button", name="Add rule", exact=True).click()
    add_form(page).get_by_label("New rule").fill("Answer in English")
    save(add_form(page))
    rule = entry(main(page), "Answer in English")
    expect(rule.get_by_role("button")).to_have_count(1)
    assert menu_items(rule) == ["Edit", "Retire"]
    page.keyboard.press("Enter")
    expect(rule.get_by_role("menuitem", name="Edit")).to_be_focused()
    page.keyboard.press("Enter")
    field = main(page).get_by_label("Rule", exact=True)
    expect(field).to_be_focused()
    expect(field).to_have_value("Answer in English")
    field.fill("Answer in English, always")
    main(page).get_by_role("button", name="Save", exact=True).click()
    rule = entry(main(page), "Answer in English, always")
    expect(rule.get_by_role("button", name=MENU)).to_be_focused()
    assert menu_items(rule) == ["Edit", "Earlier versions", "Retire"]
    page.keyboard.press("ArrowDown")
    expect(rule.get_by_role("menuitem", name="Edit")).to_be_focused()
    page.keyboard.press("ArrowDown")
    page.keyboard.press("Enter")
    versions = rule.get_by_role("list", name="Earlier versions")
    expect(versions.get_by_role("listitem")).to_have_text(
        [re.compile("Answer in English")]
    )
    rule.get_by_role("button", name=MENU).click()
    rule.get_by_role("menuitem", name="Retire", exact=True).click()
    dialog = page.get_by_role("dialog", name="Retire this entry?")
    dialog.get_by_role("button", name="Retire entry", exact=True).click()
    expect(entry(main(page), "Answer in English, always")).to_have_count(0)

    # On History: a record is not rewritten, so Retire, with the keyboard.
    go_to_page(page, "History")
    main(page).get_by_role("button", name="Add", exact=True).click()
    form = add_form(page)
    expect(form.get_by_role("radio")).to_have_count(2)
    expect(form.get_by_role("radio", name="Happened")).to_be_checked()
    form.get_by_label("What happened").fill("Started the MSc")
    form.get_by_label("Day", exact=True).fill(date.today().isoformat())
    save(form)
    record = entry(main(page).get_by_role("list", name="History"), "Started the MSc")
    assert menu_items(record) == ["Retire"]
    page.keyboard.press("Enter")
    expect(record.get_by_role("menuitem", name="Retire")).to_be_focused()
    page.keyboard.press("Enter")
    dialog = page.get_by_role("dialog", name="Retire this entry?")
    expect(dialog).to_be_visible()
    dialog.get_by_role("button", name="Retire entry", exact=True).click()
    expect(record).to_have_count(0)
    expect(main(page).get_by_text("Nothing in your history yet")).to_be_visible()


HEADERS = {
    "Content-Type": "application/json",
    "Accept": "application/json, text/event-stream",
}


def make_key(page: Page, password: str) -> str:
    page.goto("/settings/agents")
    page.fill("[name=name]", "Claude at everything")
    page.locator("input[name=level][value=everything]").check()
    page.fill("[name=current_password]", password)
    page.get_by_role("button", name="Make key").click()
    key = page.locator("code.key")
    expect(key).to_be_visible()
    return key.inner_text()


def answer(text: str, content_type: str) -> dict:
    """The JSON-RPC answer, from a JSON body or the one event of a stream."""
    if content_type.startswith("text/event-stream"):
        text = next(
            line[len("data:") :].strip()
            for line in text.splitlines()
            if line.startswith("data:")
        )
    return json.loads(text)


def through_an_agent(page: Page, key: str, arguments: dict) -> None:
    """Adds an entry with brain_change_item, as an agent with the key does."""
    initialized = page.request.post(
        "/mcp",
        headers={**HEADERS, "Authorization": f"Bearer {key}"},
        data=json.dumps(
            {
                "jsonrpc": "2.0",
                "id": 1,
                "method": "initialize",
                "params": {
                    "protocolVersion": "2025-06-18",
                    "capabilities": {},
                    "clientInfo": {"name": "e2e", "version": "1"},
                },
            }
        ),
    )
    assert initialized.status == 200, initialized.text()
    called = page.request.post(
        "/mcp",
        headers={**HEADERS, "Authorization": f"Bearer {key}"},
        data=json.dumps(
            {
                "jsonrpc": "2.0",
                "id": 2,
                "method": "tools/call",
                "params": {
                    "name": "brain_change_item",
                    "arguments": {"action": "add", **arguments},
                },
            }
        ),
    )
    assert called.status == 200, called.text()
    result = answer(called.text(), called.headers.get("content-type", ""))
    assert result["result"].get("isError") is not True, result


def expect_badge(row: Locator) -> None:
    badge = row.get_by_title(THROUGH, exact=True)
    expect(badge).to_be_visible()
    expect(badge.get_by_text("Agent", exact=True)).to_be_visible()
    # Said in full to a screen reader, and the short word not twice.
    expect(row.get_by_text(THROUGH, exact=True)).to_be_attached()
    # Nothing about it is amber.
    color = badge.evaluate("node => getComputedStyle(node).backgroundColor")
    amber = page_amber(row.page)
    assert color != amber, color


def page_amber(page: Page) -> str:
    """The accent fill as the page computes it, which a badge never has."""
    return page.evaluate(
        """() => {
            const probe = document.createElement("span");
            probe.style.background = "var(--accent-soft)";
            document.body.append(probe);
            const fill = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return fill;
        }"""
    )


def test_what_came_through_an_agent_is_marked(
    page: Page, invite_code: str, base_url: str
):
    password = open_memory(page, invite_code, base_url)
    key = make_key(page, password)
    through_an_agent(
        page,
        key,
        {"kind": "profile", "category": "values", "text": "Say it plainly"},
    )
    through_an_agent(page, key, {"kind": "rule", "text": "Answer in English"})
    through_an_agent(
        page,
        key,
        {
            "kind": "history",
            "text": "Started the MSc",
            "when": "2025-09-01",
            "precision": "day",
        },
    )

    page.goto("/brain")
    form = open_add(page)
    form.get_by_label("Category").select_option(label="Values")
    form.get_by_label("New entry").fill("Honesty over comfort")
    save(form)

    values = category(page, "Values")
    expect_badge(entry(values, "Say it plainly"))
    mine = entry(values, "Honesty over comfort")
    expect(mine.get_by_title(THROUGH)).to_have_count(0)
    expect(mine.get_by_text("Agent", exact=True)).to_have_count(0)

    go_to_page(page, "Rules")
    expect_badge(entry(main(page), "Answer in English"))

    go_to_page(page, "History")
    expect_badge(
        entry(main(page).get_by_role("list", name="History"), "Started the MSc")
    )
