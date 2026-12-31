"""The brain's HTTP schema, pinned by `contracts/brain/openapi.json`, so a
change to what the brain serves shows up as a diff to review rather than as a
caller failing at runtime. See contracts/README.md."""

import json
import os
from pathlib import Path

from brain import topics
from brain.app import create_app
from brain.settings import load
from tests.harness import MINIMAL_ENV

SCHEMA = Path(__file__).resolve().parents[2] / "contracts/brain/openapi.json"


def canonical(document: object) -> str:
    """Keys sorted, two space indent, a trailing newline."""
    return json.dumps(document, sort_keys=True, indent=2) + "\n"


def test_the_committed_schema_matches_the_app() -> None:
    generated = canonical(create_app(load(MINIMAL_ENV)).openapi())

    # Regenerated on purpose, and its diff reviewed, like the token fixture.
    if os.environ.get("UPDATE_CONTRACTS") == "1":
        SCHEMA.parent.mkdir(exist_ok=True)
        SCHEMA.write_text(generated)
        return

    assert SCHEMA.exists(), f"{SCHEMA} is missing, write it with UPDATE_CONTRACTS=1"
    assert SCHEMA.read_text() == generated, (
        "the brain's schema changed, regenerate contracts/brain/openapi.json "
        "with UPDATE_CONTRACTS=1 and review the diff"
    )


def test_a_slug_in_an_address_is_described_as_a_slug() -> None:
    document = create_app(load(MINIMAL_ENV)).openapi()
    route = document["paths"]["/brain/api/topics/slug/{slug}"]["get"]
    (slug,) = [each for each in route["parameters"] if each["name"] == "slug"]
    assert slug["schema"] == {
        "type": "string",
        "pattern": topics.SLUG_PATTERN,
        "maxLength": topics.SLUG_MAX,
    }


def test_retiring_says_why_it_is_refused() -> None:
    document = create_app(load(MINIMAL_ENV)).openapi()
    route = document["paths"]["/brain/api/topics/{id}/retire"]["post"]
    assert "Something is about the topic" in route["responses"]["409"]["description"]
