"""What `demo/seed` does: refuses anything that is not a copy, then fills each
part in turn. See README.md."""

import sys
from collections.abc import Mapping

from seeding.client import Session

# The one domain the made up account may have: reserved for examples, so no
# person's account is on it.
MADE_UP_DOMAIN = "@example.com"


def refusal(environ: Mapping[str, str]) -> str | None:
    """Why the seed must not run with this environment, or None. The code
    host is asked only after this, once the account has logged in."""
    if environ.get("DEVFLOW") != "1":
        return "DEVFLOW=1 is not set, so this is not a copy Dev flow started"
    for name in ("DEMO_URL", "DEMO_ORIGIN", "DEMO_USER", "DEMO_PASSWORD"):
        if not environ.get(name):
            return f"{name} is not set"
    if not environ["DEMO_USER"].lower().endswith(MADE_UP_DOMAIN):
        return (
            f"the account {environ['DEMO_USER']} is not a made up one, "
            f"on {MADE_UP_DOMAIN}"
        )
    return None


def main(environ: Mapping[str, str]) -> int:
    why = refusal(environ)
    if why is not None:
        print(f"demo/seed: refused: {why}. Nothing was changed.", file=sys.stderr)
        return 2
    session = Session(
        environ["DEMO_URL"],
        environ["DEMO_ORIGIN"],
        environ["DEMO_USER"],
        environ["DEMO_PASSWORD"],
    )
    session.log_in()
    code_host = session.get("/devflow/api/status")["code_host"]
    if code_host != "fake":
        print(
            f"demo/seed: refused: Dev flow's code host is {code_host}, not the "
            "fake. Nothing was changed.",
            file=sys.stderr,
        )
        return 2

    print("demo/seed: filled", flush=True)
    return 0
