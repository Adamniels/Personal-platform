"""Memory and Review, filled from data/memory.json and data/review.json
through the brain's and Review's own routes. Each part adds only what is not
there yet, so a second run changes nothing."""

from datetime import datetime, timedelta
from typing import Any

from seeding.client import Session


def _at(now: datetime, days_ago: int) -> str:
    return (now - timedelta(days=days_ago)).isoformat()


def fill_memory(session: Session, data: dict[str, Any], now: datetime) -> None:
    """The person's topics with their levels and focus, profile, rules, what
    is going on now, decisions, what happened and a misconception."""
    topics = {topic["slug"]: topic for topic in session.get("/brain/api/topics")}
    for topic in data["topics"]:
        if topic["slug"] not in topics:
            session.post(
                "/brain/api/topics", {"name": topic["name"], "slug": topic["slug"]}
            )
    names = {topic["slug"]: topic["name"] for topic in data["topics"]}
    have = {(item["kind"], item["content"]) for item in session.get("/brain/api/items")}

    def add(kind: str, content: str, body: dict[str, Any]) -> None:
        if (kind, content) in have:
            return
        session.post("/brain/api/items", {"kind": kind, **body})
        have.add((kind, content))

    for topic in data["topics"]:
        level = f"Level for {topic['name']}: {topic['level']}"
        add(
            "topic_level",
            level,
            {"topic": topic["slug"], "value": topic["level"]},
        )
        focus = f"Focus for {topic['name']}: {topic['focus']}"
        add(
            "topic_focus",
            focus,
            {"topic": topic["slug"], "value": topic["focus"]},
        )
    for entry in data["profile"]:
        add(
            "profile",
            entry["content"],
            {
                "category": entry["category"],
                "content": entry["content"],
                "topics": entry.get("topics", []),
            },
        )
    for rule in data["rules"]:
        add("rule", rule, {"content": rule})
    for entry in data["now"]:
        add(
            "state",
            entry["content"],
            {
                "content": entry["content"],
                "topics": entry["topics"],
                "occurred_at": _at(now, entry["days_ago"]),
            },
        )
    for entry in data["decisions"]:
        add(
            "decision",
            entry["content"],
            {
                "content": entry["content"],
                "details": {
                    "reasoning": entry["reasoning"],
                    "rejected": entry["rejected"],
                },
                "topics": entry["topics"],
                "occurred_at": _at(now, entry["days_ago"]),
                "occurred_precision": "day",
            },
        )
    for entry in data["history"]:
        add(
            "history",
            entry["content"],
            {
                "content": entry["content"],
                "topics": entry["topics"],
                "occurred_at": _at(now, entry["days_ago"]),
                "occurred_precision": "day",
            },
        )
    for entry in data["misconceptions"]:
        content = (
            f"Misconception about {names[entry['topic']]}\n"
            f"Believed: {entry['believed']}\nCorrect: {entry['correct']}"
        )
        if any(
            kind == "history" and text.startswith(content.split("\n", 1)[0])
            for kind, text in have
        ):
            continue
        add(
            "history",
            content,
            {
                "topic": entry["topic"],
                "details": {
                    "misconception": True,
                    "believed": entry["believed"],
                    "correct": entry["correct"],
                },
                "occurred_at": _at(now, entry["days_ago"]),
                "occurred_precision": "day",
            },
        )


def fill_review(
    session: Session, data: dict[str, Any], topic_names: dict[str, str]
) -> None:
    """The decks and their cards, each new card graded as the data says, so
    some are due now and some later, with a history of grades."""
    decks = {deck["name"]: deck["id"] for deck in session.get("/review/api/decks")}
    for deck in data["decks"]:
        deck_id = decks.get(deck["name"])
        if deck_id is None:
            deck_id = session.post("/review/api/decks", {"name": deck["name"]})["id"]
        fronts = {
            card["front"] for card in session.get(f"/review/api/cards?deck={deck_id}")
        }
        for card in deck["cards"]:
            if card["front"] in fronts:
                continue
            made = session.post(
                "/review/api/cards",
                {
                    "deck_id": deck_id,
                    "front": card["front"],
                    "back": card["back"],
                    "topics": [
                        {"slug": slug, "name": topic_names[slug]}
                        for slug in card["topics"]
                    ],
                },
            )
            version = made["version"]
            for rating in card["grades"]:
                graded = session.post(
                    f"/review/api/cards/{made['id']}/grades",
                    {"rating": rating, "version": version},
                )
                version = (
                    graded["card"]["version"] if "card" in graded else graded["version"]
                )
