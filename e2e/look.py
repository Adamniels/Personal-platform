"""The look checks: rules of design/DESIGN.md that hold on every page,
as functions a test calls on an open page once it has drawn. Each fails
naming the elements that break the rule, so a failure says where to look.
See "The look checks" in README.md.

They read every visible element of the page, those inside an open shadow
root included, so the nav bar's items are checked as a person sees them.
Colours are compared with the token as the page resolves it, so no value is
written here."""

from playwright.sync_api import Page

# Every visible element of the document and of each open shadow root in it,
# with a short name for a failure message: its tag, id, classes and the
# start of its text.
ELEMENTS = """
const all = [];
const walk = root => {
    for (const element of root.querySelectorAll("*")) {
        all.push(element);
        if (element.shadowRoot) walk(element.shadowRoot);
    }
};
walk(document);
const visible = all.filter(element => {
    if (element.getClientRects().length === 0) return false;
    return getComputedStyle(element).visibility !== "hidden";
});
const describe = element => {
    let name = element.tagName.toLowerCase();
    if (element.id) name += `#${element.id}`;
    for (const cls of element.classList) name += `.${cls}`;
    const text = (element.textContent || "").trim().replace(/\\s+/g, " ");
    return text ? `${name} "${text.slice(0, 40)}"` : name;
};
const resolve = (token, property) => {
    const probe = document.createElement("div");
    probe.style.setProperty(property, `var(${token})`);
    document.body.append(probe);
    const value = getComputedStyle(probe).getPropertyValue(property);
    probe.remove();
    return value;
};
"""

HEADINGS = (
    """() => {"""
    + ELEMENTS
    + """
    const family = value => value.split(",")[0].trim().replace(/^["']|["']$/g, "");
    const heading = family(resolve("--font-heading", "font-family"));
    return visible
        .filter(element => family(getComputedStyle(element).fontFamily) === heading)
        .filter(element => {
            const style = getComputedStyle(element);
            return style.textTransform !== "uppercase" || style.fontWeight !== "600";
        })
        .map(element => {
            const style = getComputedStyle(element);
            return `${describe(element)}: ${style.textTransform}, weight ${style.fontWeight}`;
        });
}"""
)

SIDEWAYS = (
    """() => {"""
    + ELEMENTS
    + """
    const offenders = [];
    const root = document.documentElement;
    if (root.scrollWidth > root.clientWidth) {
        offenders.push(`the document: ${root.scrollWidth}px in ${root.clientWidth}px`);
    }
    for (const element of visible) {
        const overflow = getComputedStyle(element).overflowX;
        if (overflow !== "auto" && overflow !== "scroll") continue;
        if (element.scrollWidth > element.clientWidth) {
            offenders.push(
                `${describe(element)}: ${element.scrollWidth}px in ${element.clientWidth}px`
            );
        }
    }
    return offenders;
}"""
)

# A selected table row and a selected option keep their own rule,
# --info-soft, so they are left out. A breadcrumb's last item says where the
# page is with aria-current="page" but is no nav item, tab or segment, so it
# is held only to the first half: never marked with amber.
ACTIVE = (
    """() => {"""
    + ELEMENTS
    + """
    const accent = resolve("--accent-border", "color");
    const fill = resolve("--text", "background-color");
    const sides = ["Top", "Right", "Bottom", "Left"];
    const offenders = [];
    for (const element of visible) {
        const current = element.getAttribute("aria-current") === "page";
        const selected = element.getAttribute("aria-selected") === "true";
        if (!current && !selected) continue;
        const role = element.getAttribute("role") || "";
        const tag = element.tagName.toLowerCase();
        if (tag === "tr" || tag === "option" || role === "row" || role === "option") continue;
        const style = getComputedStyle(element);
        const outlined = style.outlineStyle !== "none"
            && parseFloat(style.outlineWidth) > 0
            && style.outlineColor === accent;
        const bordered = sides.some(side =>
            style[`border${side}Style`] !== "none"
            && parseFloat(style[`border${side}Width`]) > 0
            && style[`border${side}Color`] === accent);
        if (outlined || bordered) {
            offenders.push(`${describe(element)}: marked in --accent-border`);
        }
        // The path of a page under the menu's, its current page last, is not
        // a control, so it is not inverted.
        const crumb = element.closest('nav[aria-label="Breadcrumb" i], nav[aria-label="Where you are" i]') !== null;
        // A page under its part in the menu is on --surface-3, the part above
        // it being the one inverted, by section 3 of design/DESIGN.md.
        const menuPage = element.closest("ul.pages") !== null
            && element.getRootNode().host?.localName === "platform-nav";
        const tabOrNavItem = (current && !crumb && !menuPage) || role === "tab";
        if (tabOrNavItem && style.backgroundColor !== fill) {
            offenders.push(
                `${describe(element)}: fill ${style.backgroundColor}, not --text ${fill}`
            );
        }
    }
    return offenders;
}"""
)


# Every element marked active, whatever it is, a table row and an option
# among them: none has a border, an outline or a box shadow in either amber.
AMBER = (
    """() => {"""
    + ELEMENTS
    + """
    const ambers = ["--accent", "--accent-border"].map(token => resolve(token, "color"));
    const sides = ["Top", "Right", "Bottom", "Left"];
    const offenders = [];
    for (const element of visible) {
        const current = element.hasAttribute("aria-current")
            && element.getAttribute("aria-current") !== "false";
        const selected = element.getAttribute("aria-selected") === "true";
        if (!current && !selected) continue;
        const style = getComputedStyle(element);
        const marks = [];
        if (style.outlineStyle !== "none" && parseFloat(style.outlineWidth) > 0
            && ambers.includes(style.outlineColor)) marks.push("outline");
        if (sides.some(side =>
            style[`border${side}Style`] !== "none"
            && parseFloat(style[`border${side}Width`]) > 0
            && ambers.includes(style[`border${side}Color`]))) marks.push("border");
        if (style.boxShadow !== "none"
            && ambers.some(amber => style.boxShadow.includes(amber))) marks.push("box shadow");
        if (marks.length > 0) {
            offenders.push(`${describe(element)}: ${marks.join(", ")} in amber`);
        }
    }
    return offenders;
}"""
)


def _check(page: Page, script: str, rule: str) -> None:
    offenders = page.evaluate(script)
    assert not offenders, f"{rule}, broken by:\n" + "\n".join(offenders)


def assert_headings_are_capitals(page: Page) -> None:
    """Hard rule 12: every visible element in the heading font is in
    capitals at weight 600."""
    _check(page, HEADINGS, "the heading font is weight 600 in capitals")


def assert_nothing_scrolls_sideways(page: Page) -> None:
    """Hard rule 13: the document does not scroll sideways, and no visible
    element that scrolls sideways has more to scroll than it shows."""
    _check(page, SIDEWAYS, "nothing scrolls sideways")


def assert_active_is_inverted(page: Page) -> None:
    """Hard rule 11: what is active is never marked with amber, and an active
    tab or nav item has the --text fill."""
    _check(page, ACTIVE, "active means inverted")


def assert_nothing_active_is_amber(page: Page) -> None:
    """Hard rules 4 and 11: no visible element with aria-current or
    aria-selected="true" has a border, an outline or a box shadow in --accent
    or --accent-border, a selected table row or option included."""
    _check(page, AMBER, "what is active is never marked with amber")
