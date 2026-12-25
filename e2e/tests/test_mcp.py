"""The MCP service at /mcp, behind Caddy: an agent sends the key the owner
made on /settings/agents in `Authorization: Bearer`, and the service exchanges
it at the core and answers MCP over streamable HTTP. See agents/README.md."""

import json

from playwright.sync_api import APIResponse, Page, expect

from conftest import log_in, register

HEADERS = {
    "Content-Type": "application/json",
    "Accept": "application/json, text/event-stream",
}


def make_key(page: Page, level: str, password: str) -> str:
    page.goto("/settings/agents")
    page.fill("[name=name]", f"Claude at {level}")
    page.locator(f"input[name=level][value={level}]").check()
    page.fill("[name=current_password]", password)
    page.get_by_role("button", name="Make key").click()
    key = page.locator("code.key")
    expect(key).to_be_visible()
    return key.inner_text()


def rpc(page: Page, key: str | None, method: str, params: dict) -> APIResponse:
    headers = dict(HEADERS)
    if key is not None:
        headers["Authorization"] = f"Bearer {key}"
    return page.request.post(
        "/mcp",
        headers=headers,
        data=json.dumps(
            {"jsonrpc": "2.0", "id": 1, "method": method, "params": params}
        ),
    )


def answer(response: APIResponse) -> dict:
    """The JSON-RPC answer, from a JSON body or the one event of an event stream."""
    text = response.text()
    if response.headers.get("content-type", "").startswith("text/event-stream"):
        text = next(
            line[len("data:") :].strip()
            for line in text.splitlines()
            if line.startswith("data:")
        )
    return json.loads(text)


INITIALIZE = {
    "protocolVersion": "2025-06-18",
    "capabilities": {},
    "clientInfo": {"name": "e2e", "version": "1"},
}


def test_mcp_answers_behind_caddy(page: Page, invite_code: str, base_url: str):
    email, password = register(page, invite_code)
    log_in(page, email, password)
    expect(page).to_have_url(f"{base_url}/")
    key = make_key(page, "read", password)

    refused = rpc(page, None, "initialize", INITIALIZE)
    assert refused.status == 401

    initialized = rpc(page, key, "initialize", INITIALIZE)
    assert initialized.status == 200, initialized.text()
    result = answer(initialized)["result"]
    assert result["serverInfo"]["name"] == "platform"
    assert "tools" in result["capabilities"]

    # The tools of a read key, and none above it.
    listed = answer(rpc(page, key, "tools/list", {}))["result"]["tools"]
    assert [tool["name"] for tool in listed] == [
        "whoami",
        "review_queue",
        "review_find",
        "brain_search",
        "brain_item",
        "brain_now",
        "brain_history",
    ]

    # whoami, answered from the token the core gave.
    called = answer(rpc(page, key, "tools/call", {"name": "whoami", "arguments": {}}))
    text = called["result"]["content"][0]["text"]
    assert "at level read" in text
    assert f"{base_url}/settings/agents" in text

    # review_queue, through Review itself, which takes the read token on its queue.
    queue = answer(
        rpc(page, key, "tools/call", {"name": "review_queue", "arguments": {}})
    )["result"]
    assert queue.get("isError") is not True, queue
    text = queue["content"][0]["text"]
    assert "No card is due now" in text
    assert f"{base_url}/review/study" in text

    # brain_now, through the brain itself, which takes the read token on the
    # profile and the now view.
    now = answer(rpc(page, key, "tools/call", {"name": "brain_now", "arguments": {}}))[
        "result"
    ]
    assert now.get("isError") is not True, now
    text = now["content"][0]["text"]
    assert "identity: nothing" in text
    assert f"{base_url}/brain/now" in text
