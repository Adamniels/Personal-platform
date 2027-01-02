// <platform-nav>, the platform's shared nav bar, served by the proxy at
// /design/nav.js. A page includes it with the design files and the element,
// a direct child of body, where page.css puts the page shell around it:
//
//   <link rel="stylesheet" href="/design/tokens.css">
//   <link rel="stylesheet" href="/design/fonts.css">
//   <link rel="stylesheet" href="/design/page.css">
//   <script src="/design/theme.js"></script>
//   <script src="/design/nav.js" defer></script>
//   ...
//   <platform-nav current="brain" section="/brain/rules"></platform-nav>
//
// `current` is `home`, `brain`, `settings` or a feature's prefix without the
// slash: the part the page is in, whose row is inverted. `section`, optional,
// is the path of the page the menu marks with aria-current="page", which
// each application sets, so a page under a section marks the section;
// without it, the page whose path is the address. Changing either draws the
// menu again, which keeps the focus and the menu's scroll where they were.
// The menu names no page: each page draws its own path and title, at the top
// of the window.
//
// The bar fetches the core's /api/nav and renders, from 640px up, the menu,
// fixed to the window's left edge from its top to its bottom: the mark and
// "Platform", then Home, one part per feature in the order the endpoint
// gives, and Memory (the brain's memory centre, which is not a feature and
// so is fixed here with its pages), each with its icon and its name, and at
// the bottom Notifications, Settings and the theme button. A part with pages is a button
// that shows and hides them under it: pressing a closed part opens it and
// goes to its first page unless the page is already in it, and pressing an
// open one closes it and stays. What is open is kept in localStorage, and
// coming into a part from another opens it. A plain press on a page's link
// dispatches `platform-nav-go` on window, cancelable, with the path as
// detail.path: an application that shows the path itself prevents the
// default and goes there without a reload. On phone the menu goes: Home, the
// features, Memory and Settings become a tab bar fixed to the bottom, in
// the menu's order, and past five the last ones fold under More; the theme
// button is on Settings. At the top of the page, where the part the
// page is in has pages, a native select labelled "Page" lists them, the
// current one chosen, and choosing one goes there as a press in the menu
// does, `platform-nav-go` first. A page of a part with pages carries the
// attribute `sections`, a flag, so page.css holds the select's room before
// the script runs and nothing moves when it draws. It renders and links
// and does nothing else: when /api/nav fails it shows Home, Memory,
// Notifications and Settings, which it holds itself, and it never redirects
// or refreshes the session.
//
// It also defines <platform-theme>, the theme button on its own, which a
// page such as /settings puts where it likes: the same code as the menu's
// toggle, saying "Light mode" or "Dark mode", the mode it changes to.
//
// Once it has drawn, it asks each feature that names an attention address,
// `attention_url` in /api/nav, whether something there needs the person, and
// how many things, by page: {"attention": true, "counts": {"/devflow": 3}}.
// While the answer is true, the feature's row and tab carry the amber number
// of the feature's own path, its first page, or the dot where there is none;
// each of its pages in the menu, and in the phone's select, carries its own
// number in plain text. A count whose path is not the feature's own, or
// whose number is not whole and from 1, is left out. The menu decides how
// the numbers look and what a reader hears: on the first page "3 need you",
// on any other "2 busy". It never waits for these to draw, and any failure is
// no dot, no number and nothing shown. An answer is remembered for a minute in the tab's
// sessionStorage, and a page that changed what needs the person dispatches
// `platform-nav-attention` on window to make the bar forget and ask again.
// See "The attention endpoint" in High-level/docs/feature-contract.md.
//
// The bell: the row Notifications, right above Settings, links to the
// notification service's list, /notifications, marked there, where the page
// carries current="notifications", and says how many are new, in plain text
// and never amber, "Notifications, 3 new" to a reader. On phone, where the
// five tabs are taken, the Settings tab carries the number on its icon's
// corner. The number is the service's /notifications/api/unread, which is no
// feature's and so is held here, as Settings is: asked, remembered and asked
// again exactly as an attention address is, whatever /api/nav answered, and
// any failure is no number. Whenever the number shown changes the bar
// dispatches `platform-nav-unread` on window, with it as detail.unread or
// null, and <platform-unread>, defined here too, shows the same number where
// a page puts it, as the core's Settings does in its row to the list, so the
// page never asks the service itself.
// See "Navigation" in High-level/docs/platform-architecture.md, and section 3
// of design/DESIGN.md for how it looks.
//
// Plain JavaScript with no build step and no dependency. Its styles live in
// its shadow root and use the tokens, which the page's root defines and the
// shadow root inherits. Every value from the endpoint is set with
// textContent, since names are data.

(() => {
  // The same key theme.js reads before the page paints.
  const THEME_KEY = "platform-theme";
  // At most this many tabs on phone; past it, the first four and More.
  const MAX_TABS = 5;
  // An attention answer is remembered under this prefix and the address, in
  // sessionStorage, so it ends with the tab and another account on the same
  // browser never sees it, and is used without asking for this long.
  const ATTENTION_KEY = "platform-nav-attention:";
  const ATTENTION_KEPT_MS = 60 * 1000;
  // An attention address that has not answered by then has no dot.
  const ATTENTION_TIMEOUT_MS = 5 * 1000;
  // The event a page dispatches on window to make the bar ask again.
  const ATTENTION_EVENT = "platform-nav-attention";
  // The notification service's count of what is new, asked as an attention
  // address is, remembered under ATTENTION_KEY and it, and asked again on
  // ATTENTION_EVENT, which its page dispatches once it has marked something
  // read. Its answer is {"unread": n}. The list it counts is NOTIFICATIONS_PATH.
  const UNREAD_PATH = "/notifications/api/unread";
  const NOTIFICATIONS_PATH = "/notifications";
  // The event the bar dispatches on window whenever the number it shows
  // changes, with it as detail.unread, a number from 1 or null, so
  // <platform-unread> on Settings shows the same without asking itself.
  const UNREAD_EVENT = "platform-nav-unread";
  // The event a theme button dispatches on window when pressed, so every
  // other theme button on the page shows the mode it would now switch to.
  const THEME_EVENT = "platform-theme-change";
  // The event the menu dispatches on window, cancelable, when a page's link
  // is pressed plainly, with the path as detail.path: an application that
  // shows the path itself calls preventDefault and goes there without a
  // reload; otherwise the link works as any link.
  const GO_EVENT = "platform-nav-go";
  // What the menu has open, in localStorage, so it holds across pages and
  // reloads: {"open": [the path of each open part], "in": the part the
  // person was last in}. The menu's scroll is kept for the tab, in
  // sessionStorage, so a part pressed in another application opens with
  // its row where it was pressed.
  const OPEN_KEY = "platform-nav-open";
  const SCROLL_KEY = "platform-nav-scroll";
  // How long a part's pages take to open when the person presses it.
  const OPEN_MS = 180;
  // Memory's pages, fixed here as its link is, since the brain is no
  // feature: Brain/web/src/sections.ts, and the two change together.
  const MEMORY_SECTIONS = [
    { name: "About you", path: "/brain" },
    { name: "Rules", path: "/brain/rules" },
    { name: "Knowledge", path: "/brain/knowledge" },
    { name: "History", path: "/brain/history" },
    { name: "Activity", path: "/brain/activity" },
  ];

  // Icons from Lucide 1.72.0 (ISC licence), https://lucide.dev, the path
  // data copied from lucide-react's icons/<name>.mjs, since a plain script
  // cannot import the package. Drawn with Lucide's own defaults below. A
  // feature's icon is named in infra/features.toml and added here in the
  // same slice; the bar draws only the icons this object holds.
  const ICONS = {
    // house
    house: [
      ["path", { d: "M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8" }],
      [
        "path",
        {
          d: "M3 10a2 2 0 0 1 .709-1.528l7-6a2 2 0 0 1 2.582 0l7 6A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z",
        },
      ],
    ],
    // database
    database: [
      ["ellipse", { cx: "12", cy: "5", rx: "9", ry: "3" }],
      ["path", { d: "M3 5V19A9 3 0 0 0 21 19V5" }],
      ["path", { d: "M3 12A9 3 0 0 0 21 12" }],
    ],
    // box
    box: [
      [
        "path",
        {
          d: "M21 8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z",
        },
      ],
      ["path", { d: "m3.3 7 8.7 5 8.7-5" }],
      ["path", { d: "M12 22V12" }],
    ],
    // menu
    menu: [
      ["path", { d: "M4 5h16" }],
      ["path", { d: "M4 12h16" }],
      ["path", { d: "M4 19h16" }],
    ],
    // sun
    sun: [
      ["circle", { cx: "12", cy: "12", r: "4" }],
      ["path", { d: "M12 2v2" }],
      ["path", { d: "M12 20v2" }],
      ["path", { d: "m4.93 4.93 1.41 1.41" }],
      ["path", { d: "m17.66 17.66 1.41 1.41" }],
      ["path", { d: "M2 12h2" }],
      ["path", { d: "M20 12h2" }],
      ["path", { d: "m6.34 17.66-1.41 1.41" }],
      ["path", { d: "m19.07 4.93-1.41 1.41" }],
    ],
    // moon
    moon: [
      [
        "path",
        {
          d: "M20.985 12.486a9 9 0 1 1-9.473-9.472c.405-.022.617.46.402.803a6 6 0 0 0 8.268 8.268c.344-.215.825-.004.803.401",
        },
      ],
    ],
    // settings
    settings: [
      [
        "path",
        {
          d: "M9.671 4.136a2.34 2.34 0 0 1 4.659 0 2.34 2.34 0 0 0 3.319 1.915 2.34 2.34 0 0 1 2.33 4.033 2.34 2.34 0 0 0 0 3.831 2.34 2.34 0 0 1-2.33 4.033 2.34 2.34 0 0 0-3.319 1.915 2.34 2.34 0 0 1-4.659 0 2.34 2.34 0 0 0-3.32-1.915 2.34 2.34 0 0 1-2.33-4.033 2.34 2.34 0 0 0 0-3.831A2.34 2.34 0 0 1 6.35 6.051a2.34 2.34 0 0 0 3.319-1.915",
        },
      ],
      ["circle", { cx: "12", cy: "12", r: "3" }],
    ],
    // bell, Notifications'
    bell: [
      ["path", { d: "M10.268 21a2 2 0 0 0 3.464 0" }],
      [
        "path",
        {
          d: "M3.262 15.326A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.673C19.41 13.956 18 12.499 18 8A6 6 0 0 0 6 8c0 4.499-1.411 5.956-2.738 7.326",
        },
      ],
    ],
    // chevron-down, a part's, which points up while the part is open
    "chevron-down": [["path", { d: "m6 9 6 6 6-6" }]],
    // bird, Canary's
    bird: [
      ["path", { d: "M16 7h.01" }],
      ["path", { d: "M3.4 18H12a8 8 0 0 0 8-8V7a4 4 0 0 0-7.28-2.3L2 20" }],
      ["path", { d: "m20 7 2 .5-2 .5" }],
      ["path", { d: "M10 18v3" }],
      ["path", { d: "M14 17.75V21" }],
      ["path", { d: "M7 18a6 6 0 0 0 3.84-10.61" }],
    ],
    // layers, Review's
    layers: [
      [
        "path",
        {
          d: "M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z",
        },
      ],
      [
        "path",
        {
          d: "M2 12a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 12",
        },
      ],
      [
        "path",
        {
          d: "M2 17a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 17",
        },
      ],
    ],
    // git-pull-request, Dev flow's
    "git-pull-request": [
      ["circle", { cx: "18", cy: "18", r: "3" }],
      ["circle", { cx: "6", cy: "6", r: "3" }],
      ["path", { d: "M13 6h3a2 2 0 0 1 2 2v7" }],
      ["line", { x1: "6", x2: "6", y1: "9", y2: "21" }],
    ],
  };

  const STYLE = `
    :host {
      display: block;
      font-family: var(--font-ui);
      font-size: var(--text-body-size);
      line-height: var(--text-body-line);
      color: var(--text);
    }
    [hidden] {
      display: none !important;
    }
    ul {
      list-style: none;
      margin: 0;
      padding: 0;
    }
    a {
      text-decoration: none;
    }
    button {
      font: inherit;
      cursor: pointer;
    }
    :is(a, button, select):focus-visible {
      outline: var(--focus-ring);
      outline-offset: var(--focus-offset);
    }
    svg {
      flex: none;
      width: 20px;
      height: 20px;
    }

    /* The mark, beside "Platform" at the top of the menu. */
    .mark {
      box-sizing: border-box;
      flex: none;
      width: 44px;
      height: 44px;
      display: flex;
      align-items: center;
      justify-content: center;
      border-radius: var(--radius-sm);
      background: var(--accent);
      color: var(--on-accent);
    }

    /* The menu, desktop: fixed to the window's left edge from its top to
       its bottom, in the room page.css keeps for it, with no gap to the
       edges and a border on its right only. The mark and "Platform" at the
       top, the parts in the middle, which scroll when they do not fit, and
       Settings and the theme at the bottom, which stay. */
    .side {
      box-sizing: border-box;
      position: fixed;
      z-index: 10;
      top: 0;
      bottom: 0;
      left: 0;
      width: var(--menu-w);
      display: flex;
      flex-direction: column;
      background: var(--surface);
      border-right: 1px solid var(--border);
    }
    .brand {
      box-sizing: border-box;
      flex: none;
      display: flex;
      align-items: center;
      gap: var(--space-3);
      padding: var(--space-4) var(--space-3) var(--space-3);
      color: var(--text);
      font-family: var(--font-heading);
      font-size: var(--text-h2-size);
      line-height: var(--text-h2-line);
      font-weight: 600;
      text-transform: uppercase;
    }
    .parts,
    .foot {
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: var(--space-1);
      padding: var(--space-2) var(--space-3);
    }
    /* Inside the menu the ring is drawn within, since the middle clips what
       stands out of it. */
    .side :is(a, button):focus-visible {
      outline-offset: calc(-1 * var(--focus-offset) - 2px);
    }
    .parts {
      flex: 1 1 auto;
      min-height: 0;
      overflow: hidden auto;
    }
    .foot {
      flex: none;
      padding-bottom: var(--space-3);
      border-top: 1px solid var(--border);
    }
    /* A part's row, a link for Home and Settings and a button for a part
       with pages, and the theme button: 44px, a 20px icon and the name. */
    .row {
      box-sizing: border-box;
      position: relative;
      width: 100%;
      height: 44px;
      display: flex;
      align-items: center;
      gap: var(--space-3);
      padding: 0 var(--space-3);
      border: 0;
      border-radius: var(--radius-sm);
      background: transparent;
      color: var(--text-2);
      font-weight: 500;
      text-align: left;
    }
    .row:hover {
      background: var(--surface-2);
      color: var(--text);
    }
    .row > span:not(.dot, .count, .unread) {
      flex: 1;
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    /* Active means inverted, hard rule 11: the part the page is in. */
    .row.here,
    .row.here:hover {
      background: var(--text);
      color: var(--bg);
    }
    .row .chevron {
      width: 16px;
      height: 16px;
    }
    .row[aria-expanded="true"] .chevron {
      transform: rotate(180deg);
    }
    /* The dot on a part's row, before its chevron. */
    .row .dot {
      position: static;
      flex: none;
      box-shadow: none;
    }
    /* How many things need the person, on a part's row, before its chevron:
       amber, 22px high, in the mono font, "99+" past 99. Its words are the
       row's name, so it is hidden from a reader. */
    .count {
      box-sizing: border-box;
      flex: none;
      min-width: 22px;
      height: 22px;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding: 0 6px;
      border-radius: var(--radius-full);
      background: var(--accent);
      color: var(--on-accent);
      font-family: var(--font-mono);
      font-size: var(--text-mono-size);
      line-height: 1;
      font-weight: 600;
      font-variant-numeric: tabular-nums;
    }
    /* How many notifications are new, on the row Notifications: plain, as a
       page's number is, never amber, since amber means something needs the
       person. Its words are the row's name, so it is hidden from a reader. */
    .row .unread,
    .popover .unread {
      flex: none;
      margin-left: auto;
      color: var(--text-3);
      font-family: var(--font-mono);
      font-size: var(--text-mono-size);
      font-weight: 400;
      font-variant-numeric: tabular-nums;
    }
    .row.here .unread {
      color: inherit;
    }
    /* A part's pages, under it, each a 36px row with its text in line with
       the part's name; the page that is open on --surface-3. */
    .pages {
      display: flex;
      flex-direction: column;
      gap: 2px;
      padding: 2px 0 var(--space-1);
      overflow: hidden;
    }
    .pages a {
      box-sizing: border-box;
      height: 36px;
      display: flex;
      align-items: center;
      gap: var(--space-2);
      padding: 0 var(--space-3) 0 calc(2 * var(--space-3) + 20px);
      border-radius: var(--radius-sm);
      color: var(--text-2);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .pages a .name {
      flex: 1;
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    /* A page's number, plain: the part's row holds the amber one. */
    .pages a .num {
      flex: none;
      color: var(--text-3);
      font-family: var(--font-mono);
      font-size: var(--text-mono-size);
      font-weight: 400;
      font-variant-numeric: tabular-nums;
    }
    .pages a:hover {
      background: var(--surface-2);
      color: var(--text);
    }
    .pages a[aria-current="page"] {
      background: var(--surface-3);
      color: var(--text);
      font-weight: 600;
    }

    /* The phone's tab bar, which the menu replaces from 640px up: see the
       phone's styles below. */
    .links > li {
      display: flex;
    }
    .links > li > a .label,
    .links > .more-item {
      display: none;
    }
    /* Something behind the tab needs the person: on its corner, ringed in
       the bar's fill. */
    .dot {
      position: absolute;
      top: 2px;
      right: 2px;
      width: 8px;
      height: 8px;
      border-radius: var(--radius-full);
      background: var(--accent);
      box-shadow: 0 0 0 2px var(--surface);
    }
    @media (min-width: 640px) {
      .links {
        display: none;
      }
    }

    /* The phone's select of the part's pages, at the top of the page, by
       the field rule of section 4 of DESIGN.md: the label "Page" above it in
       caption style, the native select full width at --control-h. Its room
       is held by page.css before the script runs, on a page that carries
       the attribute sections, and it is exactly that high: --page-pad above
       it, the label's line, --space-1 and --control-h. */
    .pick {
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: var(--space-1);
      padding: var(--page-pad) var(--page-pad) 0;
    }
    .pick label {
      display: block;
      color: var(--text-2);
      font-size: var(--text-caption-size);
      line-height: var(--text-caption-line);
      font-weight: 500;
    }
    .pick select {
      box-sizing: border-box;
      display: block;
      width: 100%;
      height: var(--control-h);
      margin: 0;
      padding: 0 16px;
      border: 1px solid var(--border-strong);
      border-radius: var(--radius-full);
      background: var(--surface);
      color: var(--text);
      font-family: var(--font-ui);
      font-size: var(--input-font-size);
      line-height: var(--text-body-line);
      cursor: pointer;
    }
    @media (min-width: 640px) {
      .pick {
        display: none;
      }
    }

    /* The words for a number, read out with the name and never shown. */
    .said {
      font-size: 0;
      line-height: 0;
      vertical-align: top;
    }

    /* A list that opens from a button: More on phone. */
    .popover {
      box-sizing: border-box;
      position: absolute;
      z-index: 10;
      min-width: 100%;
      padding: var(--space-1);
      background: var(--surface);
      border: 1px solid var(--border);
      border-radius: var(--radius-md);
      box-shadow: var(--shadow-1);
    }
    .popover :is(a, button) {
      box-sizing: border-box;
      width: 100%;
      height: var(--row-h);
      display: flex;
      align-items: center;
      gap: var(--space-2);
      padding: 0 var(--space-3);
      border: 0;
      border-radius: var(--radius-sm);
      background: transparent;
      color: var(--text);
      text-align: left;
      white-space: nowrap;
    }
    .popover :is(a, button):hover {
      background: var(--surface-2);
    }
    /* Phone: no menu. The links are a tab bar fixed to the bottom. */
    @media (max-width: 639.98px) {
      .side {
        display: none;
      }
      .links {
        box-sizing: border-box;
        position: fixed;
        z-index: 10;
        left: 0;
        right: 0;
        bottom: 0;
        height: calc(var(--tab-bar-h) + env(safe-area-inset-bottom, 0px));
        padding: 0 var(--space-2) env(safe-area-inset-bottom, 0px);
        display: grid;
        grid-auto-flow: column;
        grid-auto-columns: minmax(0, 1fr);
        align-items: center;
        gap: var(--space-1);
        background: var(--surface);
        border-top: 1px solid var(--border);
      }
      .links > li {
        min-width: 0;
        display: flex;
      }
      .links > li > a,
      .links > li > .more {
        box-sizing: border-box;
        position: relative;
        flex: 1;
        min-width: 0;
        width: auto;
        height: auto;
        min-height: 56px;
        display: flex;
        flex-direction: column;
        align-items: center;
        justify-content: center;
        gap: var(--space-1);
        padding: 0 var(--space-1);
        border: 0;
        border-radius: var(--radius-md);
        background: transparent;
        color: var(--text-2);
      }
      .links > li > a[aria-current="page"] {
        background: var(--text);
        color: var(--bg);
      }
      .links > li > a .label,
      .more .label {
        display: block;
        max-width: 100%;
        overflow: hidden;
        text-overflow: ellipsis;
        white-space: nowrap;
        font-size: var(--text-caption-size);
        line-height: var(--text-caption-line);
        font-weight: 500;
      }
      /* The dot sits on the icon's corner, since the label has no room. */
      .links > li > a .dot {
        top: var(--space-2);
        right: auto;
        left: calc(50% + var(--space-2));
      }
      /* And so does the number, ringed in the bar's fill as the dot is. */
      .links > li > a .count {
        position: absolute;
        top: 2px;
        left: calc(50% + 6px);
        box-shadow: 0 0 0 2px var(--surface);
      }
      /* The Settings tab's number of new notifications, on its icon's corner
         as a part's is, in --surface-3 rather than amber. */
      .links > li > a .unread {
        box-sizing: border-box;
        position: absolute;
        top: 2px;
        left: calc(50% + 6px);
        min-width: 22px;
        height: 22px;
        display: inline-flex;
        align-items: center;
        justify-content: center;
        margin: 0;
        padding: 0 6px;
        border-radius: var(--radius-full);
        background: var(--surface-3);
        color: var(--text);
        box-shadow: 0 0 0 2px var(--surface);
        font-family: var(--font-mono);
        font-size: var(--text-mono-size);
        line-height: 1;
        font-weight: 600;
        font-variant-numeric: tabular-nums;
      }
      .links.folded > .overflow {
        display: none;
      }
      .links.folded > .more-item {
        display: flex;
      }
      .sheet {
        position: fixed;
        right: var(--space-2);
        bottom: calc(
          var(--tab-bar-h) + env(safe-area-inset-bottom, 0px) + var(--space-2)
        );
        min-width: 50%;
      }
    }
  `;

  // A path the nav will link to: one on this origin, never another scheme
  // or a protocol relative URL, whatever /api/nav says.
  const isLocalPath = (path) =>
    typeof path === "string" && path.startsWith("/") && !path.startsWith("//");

  // An attention address the bar will ask: a path under the feature's own,
  // as the registry requires of it, so a feature can only speak for itself
  // and the request never leaves the origin.
  const isAttentionPath = (path, feature) =>
    isLocalPath(path) && path.startsWith(`${feature}/`);

  // A path of the feature's own pages: its own or one under it.
  const isOwnPath = (path, feature) =>
    isLocalPath(path) && (path === feature || path.startsWith(`${feature}/`));

  // What a feature's counts say, by the path of its page: only the entries
  // whose path is the feature's own and whose number is whole and from 1.
  // Anything else, the whole of it or one entry, is left out, which shows no
  // number there and never an error.
  const countsOf = (counts, feature) => {
    const kept = {};
    if (counts === null || typeof counts !== "object" || Array.isArray(counts)) {
      return kept;
    }
    for (const [path, count] of Object.entries(counts)) {
      if (isOwnPath(path, feature) && Number.isSafeInteger(count) && count >= 1) {
        kept[path] = count;
      }
    }
    return kept;
  };

  // The answer an attention address gave, when it is {"attention": true|false}
  // with, optionally, "counts": {path: number}: {attention, counts}, the
  // counts those countsOf keeps for `feature`, the feature's path. Anything
  // else is undefined, which is no dot and no number.
  const attentionOf = (body, feature) => {
    if (body === null || typeof body !== "object" || Array.isArray(body)) {
      return undefined;
    }
    const keys = Object.keys(body);
    const known = (key) => key === "attention" || key === "counts";
    if (!keys.includes("attention") || !keys.every(known)) {
      return undefined;
    }
    if (typeof body.attention !== "boolean") {
      return undefined;
    }
    return { attention: body.attention, counts: countsOf(body.counts, feature) };
  };

  // The answer remembered for the address, while it is under a minute old.
  // Storage that is blocked or holds something else remembers nothing.
  const remembered = (path, feature) => {
    try {
      const stored = JSON.parse(sessionStorage.getItem(ATTENTION_KEY + path));
      const age = Date.now() - stored?.at;
      if (age >= 0 && age < ATTENTION_KEPT_MS) {
        return attentionOf(
          stored.counts === undefined
            ? { attention: stored.attention }
            : { attention: stored.attention, counts: stored.counts },
          feature,
        );
      }
    } catch {
      // Nothing usable is stored.
    }
    return undefined;
  };

  const remember = (path, answer) => {
    try {
      sessionStorage.setItem(
        ATTENTION_KEY + path,
        JSON.stringify({
          attention: answer.attention,
          counts: answer.counts,
          at: Date.now(),
        }),
      );
    } catch {
      // Storage is blocked: the next page asks again.
    }
  };

  // What the menu had open, and the part the person was in: a list of paths
  // and a path or null. Storage that is blocked or holds something else
  // remembers nothing.
  const openRemembered = () => {
    try {
      const stored = JSON.parse(localStorage.getItem(OPEN_KEY));
      if (Array.isArray(stored?.open)) {
        return {
          open: stored.open.filter((path) => typeof path === "string"),
          in: typeof stored.in === "string" ? stored.in : null,
        };
      }
    } catch {
      // Nothing usable is stored.
    }
    return { open: [], in: null };
  };

  const rememberOpen = (open, inPart) => {
    try {
      localStorage.setItem(OPEN_KEY, JSON.stringify({ open: [...open], in: inPart }));
    } catch {
      // Storage is blocked: nothing is remembered.
    }
  };

  const scrollRemembered = () => {
    try {
      const top = Number(sessionStorage.getItem(SCROLL_KEY));
      return Number.isFinite(top) && top > 0 ? top : 0;
    } catch {
      return 0;
    }
  };

  const rememberScroll = (top) => {
    try {
      sessionStorage.setItem(SCROLL_KEY, String(top));
    } catch {
      // Storage is blocked: the next page's menu starts at its top.
    }
  };

  // A path without the slashes that may end it, "/" aside.
  const trimmed = (path) => path.replace(/(?<=.)\/+$/, "");

  const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

  // Tells the page a page's link was pressed, and answers whether the page
  // took it, going to the path itself.
  const taken = (path) => {
    const event = new CustomEvent(GO_EVENT, { cancelable: true, detail: { path } });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  };

  // A click the page may handle itself: the main button, with no key that
  // asks the browser for a new tab or window.
  const plainClick = (event) =>
    event.button === 0 &&
    !event.metaKey &&
    !event.ctrlKey &&
    !event.shiftKey &&
    !event.altKey;

  const forget = (path) => {
    try {
      sessionStorage.removeItem(ATTENTION_KEY + path);
    } catch {
      // Storage is blocked, so nothing was remembered.
    }
  };

  // How many notifications the service's answer says are new, a whole number
  // from 0, when it is {"unread": n}; anything else is undefined, no number.
  const unreadOf = (body) =>
    body !== null &&
    typeof body === "object" &&
    Number.isSafeInteger(body.unread) &&
    body.unread >= 0
      ? body.unread
      : undefined;

  // The number remembered for the notification service, while it is under a
  // minute old, as an attention answer is.
  const unreadRemembered = () => {
    try {
      const stored = JSON.parse(sessionStorage.getItem(ATTENTION_KEY + UNREAD_PATH));
      const age = Date.now() - stored?.at;
      if (age >= 0 && age < ATTENTION_KEPT_MS) {
        return unreadOf(stored);
      }
    } catch {
      // Nothing usable is stored.
    }
    return undefined;
  };

  const rememberUnread = (unread) => {
    try {
      sessionStorage.setItem(
        ATTENTION_KEY + UNREAD_PATH,
        JSON.stringify({ unread, at: Date.now() }),
      );
    } catch {
      // Storage is blocked: the next page asks again.
    }
  };

  // What the bar last showed as new, for <platform-unread>: a number from 1,
  // or undefined for none, no answer or a failed one.
  let shownUnread;

  // Asks the address, as the person, and answers the body it sent, or
  // undefined for any failure: a status other than 200, a redirect, a body
  // that is not JSON, a network error or no answer within
  // ATTENTION_TIMEOUT_MS.
  const ask = async (path) => {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), ATTENTION_TIMEOUT_MS);
    try {
      const response = await fetch(path, {
        credentials: "same-origin",
        headers: { Accept: "application/json" },
        redirect: "error",
        signal: controller.signal,
      });
      if (response.status !== 200) {
        return undefined;
      }
      return await response.json();
    } catch {
      return undefined;
    } finally {
      clearTimeout(timer);
    }
  };

  // What an attention address answers, {attention, counts}, or undefined
  // for any failure or a body that is not the shape. `feature` is the
  // feature's path, which its counts must be under.
  const askAttention = async (path, feature) => {
    const body = await ask(path);
    return body === undefined ? undefined : attentionOf(body, feature);
  };

  // The words a reader hears after a name for its number, ", 3 need you",
  // never shown: inside the name, at no size, so the name reads as one,
  // with no space before the comma, as hidden text out of the flow would.
  const said = (words) => text("span", "said", `, ${words}`);

  // A number as the menu shows it: past 99, "99+".
  const shownCount = (count) => (count > 99 ? "99+" : String(count));

  // What a reader hears after a name for a number: on the part's own page,
  // its first, how many need the person; on any other page, how many are
  // busy there, as Running now's workers are.
  const countWords = (count, own) => {
    if (!own) {
      return `${count} busy`;
    }
    return count === 1 ? "1 needs you" : `${count} need you`;
  };

  // Gives a feature's tab or row what its answer says, or takes it away: the
  // amber number of its own path, its first page, while something there
  // needs the person, else the dot while the feature says something does
  // without a number, else nothing. Its name is the label, written when it
  // was drawn, and its path data-part.
  const markAttention = (link, answer) => {
    const label = link.querySelector(".label");
    for (const old of link.querySelectorAll(".dot, .count, .said")) {
      old.remove();
    }
    const name = label.textContent;
    const count = answer?.attention ? answer.counts[link.dataset.part] : undefined;
    // Before a part's chevron, which stays at the row's end.
    const chevron = link.querySelector(".chevron");
    // Colour is never the only signal: the dot and the number have words
    // for a reader. The number's are read out after the name, in its label,
    // rather than an aria-label, which must hold the text that shows, and
    // the number itself is hidden from the reader.
    if (count !== undefined) {
      link.removeAttribute("aria-label");
      label.append(said(countWords(count, true)));
      const shown = text("span", "count", shownCount(count));
      shown.setAttribute("aria-hidden", "true");
      link.insertBefore(shown, chevron);
    } else if (answer?.attention) {
      link.setAttribute("aria-label", `${name}, needs you`);
      link.insertBefore(element("span", { class: "dot", "aria-hidden": "true" }), chevron);
    } else {
      link.setAttribute("aria-label", name);
    }
  };

  // Gives one of a part's pages, its link in the menu or its option in the
  // phone's select, the number its answer has for it, or takes it away: in
  // plain text after the name, and for the option in brackets, "Waiting for
  // you (3)". Its name is data-name, its path data-page, and data-own is set
  // on the part's first page, whose number is what needs the person.
  const markPage = (node, answer) => {
    const { name, page } = node.dataset;
    const count = answer?.counts[page];
    if (node.tagName === "OPTION") {
      node.textContent = count === undefined ? name : `${name} (${shownCount(count)})`;
      return;
    }
    for (const old of node.querySelectorAll(".num, .said")) {
      old.remove();
    }
    if (count === undefined) {
      return;
    }
    node
      .querySelector(".name")
      .append(said(countWords(count, node.dataset.own !== undefined)));
    const num = text("span", "num", shownCount(count));
    num.setAttribute("aria-hidden", "true");
    node.append(num);
  };

  // Gives the row Notifications, or the Settings tab, how many notifications
  // are new, or takes it away: the number after its name, plain, "99+" past
  // 99, and the words ", 3 new" for a reader in its label. Its name is the
  // label, written when it was drawn.
  const markUnread = (link, unread) => {
    const label = link.querySelector(".label");
    for (const old of link.querySelectorAll(".unread, .said")) {
      old.remove();
    }
    if (unread === undefined) {
      link.setAttribute("aria-label", label.textContent);
      return;
    }
    link.removeAttribute("aria-label");
    label.append(said(`${unread} new`));
    const shown = text("span", "unread", shownCount(unread));
    shown.setAttribute("aria-hidden", "true");
    link.append(shown);
  };

  // Draws an answer on a node that carries data-attention: a page's when it
  // has data-page, else a part's.
  const drawAnswer = (node, answer) => {
    if (node.dataset.page !== undefined) {
      markPage(node, answer);
    } else {
      markAttention(node, answer);
    }
  };

  const element = (tag, attributes = {}, ...children) => {
    const node = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) {
      node.setAttribute(name, value);
    }
    node.append(...children);
    return node;
  };

  // Text from the endpoint goes in through here, so it is never markup.
  const text = (tag, className, value) => {
    const node = element(tag, { class: className });
    node.textContent = value;
    return node;
  };

  // The icon a feature from /api/nav gets: the one it names when ICONS holds
  // it, else box. The name is only ever a key into ICONS, looked up as the
  // object's own, so one such as "constructor" is not found on its prototype.
  const iconOf = (feature) =>
    typeof feature.icon === "string" && Object.hasOwn(ICONS, feature.icon)
      ? feature.icon
      : "box";

  // The pages /api/nav names for a feature, each with a name and a local
  // path that is the feature's or under it, so a feature lists only its
  // own; anything else is left out.
  const sectionsOf = (feature) =>
    (Array.isArray(feature.sections) ? feature.sections : []).filter(
      (section) =>
        typeof section?.name === "string" &&
        section.name.trim() !== "" &&
        isLocalPath(section.path) &&
        (section.path === feature.path || section.path.startsWith(`${feature.path}/`)),
    );

  const SVG = "http://www.w3.org/2000/svg";
  const icon = (name) => {
    const svg = document.createElementNS(SVG, "svg");
    const defaults = {
      viewBox: "0 0 24 24",
      fill: "none",
      stroke: "currentColor",
      "stroke-width": "2",
      "stroke-linecap": "round",
      "stroke-linejoin": "round",
      "aria-hidden": "true",
      focusable: "false",
    };
    for (const [attribute, value] of Object.entries(defaults)) {
      svg.setAttribute(attribute, value);
    }
    for (const [tag, attributes] of ICONS[name]) {
      const shape = document.createElementNS(SVG, tag);
      for (const [attribute, value] of Object.entries(attributes)) {
        shape.setAttribute(attribute, value);
      }
      svg.append(shape);
    }
    return svg;
  };

  const systemDark = window.matchMedia("(prefers-color-scheme: dark)");

  // The theme the page shows: the one set on the root, or else the system's.
  const shownTheme = () => {
    const set = document.documentElement.getAttribute("data-theme");
    if (set === "light" || set === "dark") {
      return set;
    }
    return systemDark.matches ? "dark" : "light";
  };

  // A button that switches between light and dark: `draw` fills it for the
  // theme a press would switch to. Every theme button on the page is one of
  // these, the menu's and <platform-theme>, so there is
  // one implementation; a press tells the others by THEME_EVENT, so each
  // shows what a press of it would do now.
  const themeButton = (className, draw, signal) => {
    const button = element("button", { type: "button", class: className });
    const show = () => draw(button, shownTheme() === "dark" ? "light" : "dark");
    button.addEventListener("click", () => {
      const next = shownTheme() === "dark" ? "light" : "dark";
      document.documentElement.setAttribute("data-theme", next);
      try {
        localStorage.setItem(THEME_KEY, next);
      } catch {
        // Storage is blocked: the choice holds until the page is left.
      }
      window.dispatchEvent(new Event(THEME_EVENT));
    });
    window.addEventListener(THEME_EVENT, show, { signal });
    // With no choice made, the system setting may change underneath.
    systemDark.addEventListener("change", show, { signal });
    show();
    return button;
  };

  // An icon and the mode a press sets, "Light mode" or "Dark mode": the
  // menu's button, and <platform-theme>.
  const MODE_NAMES = { light: "Light mode", dark: "Dark mode" };
  const drawWords = (button, next) => {
    button.replaceChildren(
      icon(next === "dark" ? "moon" : "sun"),
      text("span", "", MODE_NAMES[next]),
    );
  };

  // <platform-theme>, the theme button on its own, for a page such as the
  // core's /settings: one button in the element's own children, with no
  // style of its own, so the page draws it as one of its rows.
  class PlatformTheme extends HTMLElement {
    #listeners = null;

    connectedCallback() {
      this.#listeners?.abort();
      this.#listeners = new AbortController();
      this.replaceChildren(themeButton("", drawWords, this.#listeners.signal));
    }

    disconnectedCallback() {
      this.#listeners?.abort();
      this.#listeners = null;
    }
  }

  // <platform-unread>, how many notifications are new, for a page such as the
  // core's /settings to put in its row to the list: the number the bar has,
  // in plain mono text, and ", 3 new" for a reader, or nothing. It never asks
  // the service itself: it shows the bar's answer, and the bar's next one.
  const UNREAD_STYLE = `
    :host {
      color: var(--text-3);
      font-family: var(--font-mono);
      font-size: var(--text-mono-size);
      font-weight: 400;
      font-variant-numeric: tabular-nums;
    }
    .said {
      font-size: 0;
      line-height: 0;
    }
  `;
  // Made once, at the first drawing, and shared by every <platform-unread>.
  let unreadSheet = null;

  class PlatformUnread extends HTMLElement {
    #listeners = null;

    connectedCallback() {
      if (!this.shadowRoot) {
        this.attachShadow({ mode: "open" });
      }
      this.#listeners?.abort();
      this.#listeners = new AbortController();
      window.addEventListener(UNREAD_EVENT, () => this.#draw(), {
        signal: this.#listeners.signal,
      });
      this.#draw();
    }

    disconnectedCallback() {
      this.#listeners?.abort();
      this.#listeners = null;
    }

    #draw() {
      if (unreadSheet === null) {
        unreadSheet = new CSSStyleSheet();
        unreadSheet.replaceSync(UNREAD_STYLE);
      }
      this.shadowRoot.adoptedStyleSheets = [unreadSheet];
      if (shownUnread === undefined) {
        this.shadowRoot.replaceChildren();
        return;
      }
      const shown = text("span", "shown", shownCount(shownUnread));
      shown.setAttribute("aria-hidden", "true");
      this.shadowRoot.replaceChildren(said(`${shownUnread} new`), shown);
    }
  }

  class PlatformNav extends HTMLElement {
    static observedAttributes = ["current", "section"];

    #contents = null;
    #loading = false;
    // Ends the listeners a render added outside the shadow root.
    #listeners = null;
    // Ends the listener for ATTENTION_EVENT, while the element is connected.
    #connected = null;
    // What each attention address last answered, true or false, by path;
    // an address with no answer, or a failed one, is not in it.
    #attention = new Map();
    // How many times each address has been asked, so only the latest
    // question's answer is drawn.
    #asked = new Map();
    // How many notifications are new, from 1, or undefined for none or no
    // answer, and how many times the service has been asked.
    #unread = undefined;
    #unreadAsked = 0;
    // The paths of the parts whose pages are open, read from storage at the
    // first drawing, and the part the person was last in.
    #open = null;
    #lastIn = null;
    // How far the menu is scrolled, kept across drawings and pages.
    #scroll = scrollRemembered();

    connectedCallback() {
      if (!this.shadowRoot) {
        this.attachShadow({ mode: "open" });
      }
      this.#connected?.abort();
      this.#connected = new AbortController();
      window.addEventListener(
        ATTENTION_EVENT,
        () => this.#updateAttention(true),
        { signal: this.#connected.signal },
      );
      this.#render();
      if (!this.#contents && !this.#loading) {
        this.#load();
      }
    }

    disconnectedCallback() {
      this.#listeners?.abort();
      this.#listeners = null;
      this.#connected?.abort();
      this.#connected = null;
    }

    attributeChangedCallback() {
      if (this.shadowRoot) {
        this.#render();
      }
    }

    async #load() {
      this.#loading = true;
      try {
        // A redirect is a failure: /api/nav answers 401, never a redirect.
        const response = await fetch("/api/nav", {
          credentials: "same-origin",
          headers: { Accept: "application/json" },
          redirect: "error",
        });
        if (response.ok) {
          this.#contents = await response.json();
        }
      } catch {
        // A network error or a body that is not JSON: Home alone.
      } finally {
        this.#loading = false;
      }
      this.#render();
      // Only now, with the links drawn, so no answer can hold them up.
      this.#updateAttention(false);
    }

    // The attention addresses of the features the bar lists, each with the
    // feature's path, which its counts must be under.
    #attentionPaths() {
      return this.#entries()
        .filter((entry) => entry.attentionUrl !== undefined)
        .map((entry) => [entry.attentionUrl, entry.path]);
    }

    // Draws what each attention address answers: the remembered answer while
    // it is under a minute old, else a new one, asked without waiting for
    // the others. `again` forgets what was remembered first, for a page that
    // dispatched ATTENTION_EVENT.
    #updateAttention(again) {
      this.#updateUnread(again);
      for (const [path, feature] of this.#attentionPaths()) {
        if (again) {
          forget(path);
        }
        const known = remembered(path, feature);
        if (known !== undefined) {
          this.#setAttention(path, known);
          continue;
        }
        const question = (this.#asked.get(path) ?? 0) + 1;
        this.#asked.set(path, question);
        askAttention(path, feature).then((answer) => {
          // A later question was asked meanwhile: its answer is the one.
          if (this.#asked.get(path) !== question) {
            return;
          }
          if (answer !== undefined) {
            remember(path, answer);
          }
          this.#setAttention(path, answer);
        });
      }
    }

    // The same for the notification service's number, which is not a
    // feature's and so is not in /api/nav: asked whatever it says.
    #updateUnread(again) {
      if (again) {
        forget(UNREAD_PATH);
      }
      const known = unreadRemembered();
      if (known !== undefined) {
        this.#setUnread(known);
        return;
      }
      const question = ++this.#unreadAsked;
      ask(UNREAD_PATH).then((body) => {
        // A later question was asked meanwhile: its answer is the one.
        if (this.#unreadAsked !== question) {
          return;
        }
        const unread = body === undefined ? undefined : unreadOf(body);
        if (unread !== undefined) {
          rememberUnread(unread);
        }
        this.#setUnread(unread);
      });
    }

    // Draws the number in place, on the row and the tab that carry
    // data-unread, and tells <platform-unread>. None new is no number.
    #setUnread(answer) {
      const unread = answer === undefined || answer < 1 ? undefined : answer;
      if (unread === this.#unread) {
        return;
      }
      this.#unread = unread;
      shownUnread = unread;
      for (const node of this.shadowRoot.querySelectorAll("[data-unread]")) {
        markUnread(node, unread);
      }
      window.dispatchEvent(
        new CustomEvent(UNREAD_EVENT, { detail: { unread: unread ?? null } }),
      );
    }

    #setAttention(path, answer) {
      if (JSON.stringify(this.#attention.get(path)) === JSON.stringify(answer)) {
        return;
      }
      if (answer === undefined) {
        this.#attention.delete(path);
      } else {
        this.#attention.set(path, answer);
      }
      // Only the rows, tabs, pages and options it is about change, in place:
      // drawing the bar again would close an open menu and drop the focus
      // under the person.
      for (const node of this.shadowRoot.querySelectorAll("[data-attention]")) {
        if (node.dataset.attention === path) {
          drawAnswer(node, answer);
        }
      }
    }

    // Home and Memory, which are fixed, then each feature with a name and a
    // local path, in order, each with its pages: Memory's fixed here, a
    // feature's those /api/nav names under its own path.
    #entries() {
      const current = this.getAttribute("current");
      const entries = [
        { name: "Home", path: "/", icon: "house", here: current === "home", sections: [] },
        {
          name: "Memory",
          path: "/brain",
          icon: "database",
          here: current === "brain",
          sections: MEMORY_SECTIONS,
        },
      ];
      const features = Array.isArray(this.#contents?.features) ? this.#contents.features : [];
      for (const feature of features) {
        if (typeof feature?.name !== "string" || !isLocalPath(feature.path)) {
          continue;
        }
        const attentionUrl = isAttentionPath(feature.attention_url, feature.path)
          ? feature.attention_url
          : undefined;
        entries.push({
          name: feature.name,
          path: feature.path,
          icon: iconOf(feature),
          here: current === feature.path.slice(1),
          attentionUrl,
          // What its address last answered, {attention, counts}, or undefined.
          answer:
            attentionUrl === undefined ? undefined : this.#attention.get(attentionUrl),
          sections: sectionsOf(feature),
        });
      }
      return entries;
    }

    #link(entry) {
      const a = element(
        "a",
        { href: entry.path },
        icon(entry.icon),
        text("span", "label", entry.name),
      );
      // A tab's name is its label, also when it shows only its icon.
      a.setAttribute("aria-label", entry.name);
      if (entry.here) {
        a.setAttribute("aria-current", "page");
      }
      this.#attentionOn(a, entry);
      this.#unreadOn(a, entry);
      return a;
    }

    // The row or tab that carries the number of new notifications: drawn
    // now, and found by data-unread when the answer comes.
    #unreadOn(node, entry) {
      if (entry.unread) {
        node.dataset.unread = "";
        markUnread(node, this.#unread);
      }
    }

    // A button that shows and hides a list: it closes on Escape, giving
    // focus back to the button, on a click outside, and when focus leaves.
    #disclosure(wrapper, button, list, signal) {
      const setOpen = (open) => {
        button.setAttribute("aria-expanded", String(open));
        list.hidden = !open;
      };
      setOpen(false);
      button.addEventListener("click", () => setOpen(list.hidden));
      wrapper.addEventListener("keydown", (event) => {
        if (event.key === "Escape" && !list.hidden) {
          event.preventDefault();
          setOpen(false);
          button.focus();
        }
      });
      wrapper.addEventListener("focusout", (event) => {
        // No new target means a click on something that takes no focus,
        // which the click handler below decides.
        if (event.relatedTarget && !wrapper.contains(event.relatedTarget)) {
          setOpen(false);
        }
      });
      document.addEventListener(
        "click",
        (event) => {
          if (!event.composedPath().includes(wrapper)) {
            setOpen(false);
          }
        },
        { signal },
      );
    }

    // The phone's tabs, in the menu's order: Home, the features, Memory and
    // Settings.
    #tabs(entries) {
      const [home, memory, ...features] = entries;
      return [
        home,
        ...features,
        memory,
        // Settings carries the number of new notifications, since the phone
        // has no room for a sixth tab, and its page leads to the list, which
        // is marked as under it.
        {
          name: "Settings",
          path: "/settings",
          icon: "settings",
          here: ["settings", "notifications"].includes(this.getAttribute("current")),
          unread: true,
        },
      ];
    }

    // On phone, past MAX_TABS tabs the ones after the fourth are hidden from
    // the tab bar and listed under More instead. On desktop the tab bar is
    // not shown, which the styles decide.
    #links(entries, signal) {
      const links = element("ul", { class: "links" });
      const folded = entries.length > MAX_TABS;
      const shown = folded ? MAX_TABS - 1 : entries.length;
      entries.forEach((entry, index) => {
        const item = element("li", {}, this.#link(entry));
        if (index >= shown) {
          item.className = "overflow";
        }
        links.append(item);
      });
      if (folded) {
        links.classList.add("folded");
        const more = element(
          "button",
          { type: "button", class: "more", "aria-controls": "more-sheet" },
          icon("menu"),
          text("span", "label", "More"),
        );
        const sheet = element("ul", { id: "more-sheet", class: "popover sheet" });
        for (const entry of entries.slice(shown)) {
          sheet.append(element("li", {}, this.#link(entry)));
        }
        const item = element("li", { class: "more-item" }, more, sheet);
        this.#disclosure(item, more, sheet, signal);
        links.append(item);
      }
      return links;
    }

    // The path of the part the page is in, by `current`, or null: "/" for
    // Home, "/settings" for Settings and the part's path for Memory and a
    // feature.
    #here() {
      const current = this.getAttribute("current");
      if (!current) {
        return null;
      }
      if (current === "home") {
        return "/";
      }
      return current === "brain" ? "/brain" : `/${current}`;
    }

    // The page the menu marks: the path `section` names, which each
    // application sets, so a card's page marks Projects; without it, the
    // page whose path is the address.
    #marked() {
      return this.getAttribute("section") ?? trimmed(window.location.pathname);
    }

    // Which parts are open, read once from storage, and the part the person
    // came into opened: one they closed stays closed while they are in it.
    #openState() {
      if (this.#open === null) {
        const stored = openRemembered();
        this.#open = new Set(stored.open);
        this.#lastIn = stored.in;
      }
      const here = this.#here();
      if (here !== this.#lastIn) {
        if (here !== null && here !== "/" && here !== "/settings") {
          this.#open.add(here);
        }
        this.#lastIn = here;
        rememberOpen(this.#open, here);
      }
    }

    // A row that is a link, Home and Settings, and a part without pages.
    #row(entry) {
      const a = element(
        "a",
        { class: "row", href: entry.path, "data-key": `part:${entry.path}` },
        icon(entry.icon),
        text("span", "label", entry.name),
      );
      if (entry.here) {
        a.classList.add("here");
        a.setAttribute("aria-current", "page");
      }
      this.#attentionOn(a, entry);
      this.#unreadOn(a, entry);
      return a;
    }

    // A part's row or tab: the dot or its number, now and as answers come.
    #attentionOn(node, entry) {
      if (entry.attentionUrl !== undefined) {
        // So an answer that arrives later finds the rows it is about.
        node.dataset.attention = entry.attentionUrl;
        node.dataset.part = entry.path;
        markAttention(node, entry.answer);
      }
    }

    // One of a part's pages, its link or its option: its number, now and as
    // answers come.
    #countOn(node, entry, section) {
      node.dataset.name = section.name;
      if (entry.attentionUrl !== undefined) {
        node.dataset.attention = entry.attentionUrl;
        node.dataset.page = section.path;
        if (section.path === entry.path) {
          node.dataset.own = "";
        }
        markPage(node, entry.answer);
      }
    }

    // A part with pages: a button that shows and hides them, and the list of
    // its pages, each a link, so it can be opened in a new tab.
    #part(entry, marked) {
      const open = this.#open.has(entry.path);
      const id = `pages${entry.path.replace(/[^a-z0-9-]/g, "-")}`;
      const chevron = icon("chevron-down");
      chevron.classList.add("chevron");
      const button = element(
        "button",
        {
          type: "button",
          class: "row",
          "aria-expanded": String(open),
          "aria-controls": id,
          "data-key": `part:${entry.path}`,
        },
        icon(entry.icon),
        text("span", "label", entry.name),
        chevron,
      );
      if (entry.here) {
        button.classList.add("here");
      }
      this.#attentionOn(button, entry);
      const pages = element("ul", { class: "pages", id });
      pages.hidden = !open;
      for (const section of entry.sections) {
        const a = element("a", {}, text("span", "name", section.name));
        a.href = section.path;
        a.dataset.key = `page:${section.path}`;
        this.#countOn(a, entry, section);
        if (section.path === marked) {
          a.setAttribute("aria-current", "page");
        }
        a.addEventListener("click", (event) => {
          if (plainClick(event) && taken(section.path)) {
            event.preventDefault();
          }
        });
        pages.append(element("li", {}, a));
      }
      button.addEventListener("click", () => this.#press(entry, button, pages));
      return [button, pages];
    }

    // A press on a part: an open one closes and the page stays; a closed one
    // opens, in 180ms, and goes to its first page unless the person is
    // already in it. Only what is below the part moves.
    #press(entry, button, pages) {
      const open = pages.hidden;
      if (open) {
        this.#open.add(entry.path);
      } else {
        this.#open.delete(entry.path);
      }
      rememberOpen(this.#open, this.#lastIn);
      button.setAttribute("aria-expanded", String(open));
      pages.hidden = !open;
      if (!open) {
        return;
      }
      if (!reducedMotion.matches && typeof pages.animate === "function") {
        pages.animate(
          [
            { height: "0px", opacity: 0 },
            { height: `${pages.scrollHeight}px`, opacity: 1 },
          ],
          { duration: OPEN_MS, easing: "ease-out" },
        );
      }
      const first = entry.sections[0];
      if (!entry.here && first && !taken(first.path)) {
        window.location.assign(first.path);
      }
    }

    // The phone's select of the pages of the part the page is in, or null
    // where that part has none. The page the menu marks is chosen; a page
    // under one of them, with no `section` set, chooses the one it is under,
    // and else the first. Choosing goes as a press on the page's link in the
    // menu does: `platform-nav-go` first, and the page loads only if no
    // application took it.
    #pick(entries) {
      const part = entries.find((entry) => entry.here && entry.sections.length > 0);
      if (!part) {
        return null;
      }
      const marked = this.#marked();
      const under = (path) => marked === path || marked.startsWith(`${path}/`);
      const chosen =
        part.sections.find((section) => section.path === marked) ??
        part.sections
          .filter((section) => under(section.path))
          .sort((a, b) => b.path.length - a.path.length)[0] ??
        part.sections[0];
      const select = element("select", { id: "page-select", "data-key": "page-select" });
      for (const section of part.sections) {
        const option = text("option", "", section.name);
        option.value = section.path;
        option.selected = section === chosen;
        this.#countOn(option, part, section);
        select.append(option);
      }
      select.addEventListener("change", () => {
        const path = select.value;
        if (!taken(path)) {
          window.location.assign(path);
        }
      });
      const label = text("label", "", "Page");
      label.htmlFor = "page-select";
      return element("div", { class: "pick" }, label, select);
    }

    // The menu, desktop: the mark and "Platform", the parts, Home, the
    // features and Memory, and at the bottom Settings and the theme.
    #side(entries, signal) {
      this.#openState();
      const marked = this.#marked();
      const [home, memory, ...features] = entries;
      const parts = element("ul", { class: "parts" });
      for (const entry of [home, ...features, memory]) {
        parts.append(
          element(
            "li",
            {},
            ...(entry.sections.length > 0 ? this.#part(entry, marked) : [this.#row(entry)]),
          ),
        );
      }
      parts.addEventListener(
        "scroll",
        () => {
          this.#scroll = parts.scrollTop;
          rememberScroll(parts.scrollTop);
        },
        { passive: true, signal },
      );
      const theme = themeButton("row theme", drawWords, signal);
      theme.dataset.key = "theme";
      // The list of notifications, right above Settings, with how many are
      // new: a link, on its page the one marked.
      const notifications = this.#row({
        name: "Notifications",
        path: NOTIFICATIONS_PATH,
        icon: "bell",
        here: this.getAttribute("current") === "notifications",
        unread: true,
      });
      const settings = this.#row({
        name: "Settings",
        path: "/settings",
        icon: "settings",
        here: this.getAttribute("current") === "settings",
      });
      return element(
        "div",
        { class: "side" },
        element(
          "a",
          { class: "brand", href: "/", "data-key": "brand" },
          element("span", { class: "mark" }, icon("box")),
          text("span", "", "Platform"),
        ),
        parts,
        element("div", { class: "foot" }, notifications, settings, theme),
      );
    }

    // Draws the whole bar again. What has the focus keeps it, and the menu
    // keeps its scroll, so nothing moves under the person.
    #render() {
      const focused = this.shadowRoot.activeElement?.closest?.("[data-key]")?.dataset.key;
      this.#listeners?.abort();
      this.#listeners = new AbortController();
      const { signal } = this.#listeners;
      const entries = this.#entries();

      const nav = element(
        "nav",
        { "aria-label": "Platform" },
        this.#side(entries, signal),
        this.#links(this.#tabs(entries), signal),
      );
      const pick = this.#pick(entries);
      if (pick) {
        nav.append(pick);
      }
      const style = element("style");
      style.textContent = STYLE;
      this.shadowRoot.replaceChildren(style, nav);
      const parts = this.shadowRoot.querySelector(".parts");
      if (parts) {
        parts.scrollTop = this.#scroll;
      }
      if (focused !== undefined) {
        this.shadowRoot
          .querySelector(`[data-key="${CSS.escape(focused)}"]`)
          ?.focus({ preventScroll: true });
      }
    }
  }

  if (!customElements.get("platform-nav")) {
    customElements.define("platform-nav", PlatformNav);
  }
  if (!customElements.get("platform-theme")) {
    customElements.define("platform-theme", PlatformTheme);
  }
  if (!customElements.get("platform-unread")) {
    customElements.define("platform-unread", PlatformUnread);
  }
})();
