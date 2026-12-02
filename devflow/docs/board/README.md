# Dev flow: the board

The pictures here are the design for "Dev flow: the board", planned with the owner on 2026-12-02 and approved by him on a design canvas the same day. Each slice of that feature that builds what a picture shows links it under Context.

**How to read them.** A slice's text is binding; where it and a picture differ, the slice is right. A picture fixes the layout, the order of what is on a page, the hierarchy and which components are used. Every title, number, name, date and count in it is sample data and never a fact about Dev flow. Colours, sizes, radii and type come only from `design/tokens.css` and the rules in `design/DESIGN.md`, never from a picture. The pictures show the plan, not the result: what was built is in each pull request's screenshots.

| Picture | What it shows |
|---|---|
| `board-desktop.png` | A project's page with its board: five columns (Backlog, Queued, In progress, Needs you, Done) as one header row, a swimlane per feature with its header, state, progress and actions, a feature not started with "Start feature" and an owner step in Backlog, the "On their own" lane with a held card and its open "…" menu, a card being dragged into Queued with the drop target marked, an ignored card with its reason, a refused action's error on a card, an owner step in Needs you, and a finished feature collapsed to one line. Workers and Settings sit under the board. |
| `board-phone.png` | The same board at 390px: one column at a time, picked with tabs that carry each column's count, here Needs you; each lane's cards under its header, the main action of a card that needs the owner as a button on it, and a lane with nothing in the column folded to one line. |

Two differences from the rest of the design system, decided with the owner: the board's columns share the content's width equally, about 230px each at the widest, rather than the 300px "Kanban column and card" in `design/DESIGN.md` gives a column, since nothing may scroll sideways; and Workers and Settings move from beside the cards to under the board.
