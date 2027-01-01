// Follows a release on Settings › Release while it runs. The page loads this
// only while `status` says running or a request waits, and marks the last
// release's card `data-follow`, with the `started` of the release it shows.
// Every 3 seconds, and only once the last answer is in, it asks
// /settings/release/status: while the same release runs it shows its steps,
// the newest last and marked Running, its message and its log in place; when
// that release has ended, or another has started, it loads the page again,
// which shows how it ended and what can be released now, and stops. A failed
// or missing answer, as while the platform restarts during the release, says
// "The platform is restarting…" and it keeps asking, never an error. Without
// JavaScript the page stays as it was loaded, with its Reload link. See
// "The release page" in Core/docs/core-architecture.md.
(() => {
  const card = document.querySelector("[data-follow]");
  if (!card) return;
  const EVERY = 3000;
  // An answer that takes longer counts as none, so a hung request during the
  // restart never stops the asking.
  const PATIENCE = 10000;
  const started = card.dataset.started || "";
  const restarting = card.querySelector(".release-restarting");
  const reload = card.querySelector(".release-reload");
  if (reload) reload.hidden = true;

  // The steps, the newest last and marked Running, as the page draws them.
  const showSteps = (steps) => {
    const list = card.querySelector(".release-steps");
    if (!list) return;
    const items = steps.map((step, at) => {
      const item = document.createElement("li");
      item.className = "release-step";
      const title = document.createElement("span");
      title.className = "step-title";
      title.textContent = step;
      item.append(title);
      if (at === steps.length - 1) {
        item.classList.add("current");
        item.setAttribute("aria-current", "step");
        const label = document.createElement("span");
        label.className = "status running";
        label.textContent = "Running";
        item.append(label);
      }
      return item;
    });
    list.replaceChildren(...items);
  };

  // A paragraph of the card, made after `after` when it is not there yet.
  const paragraph = (className, after) => {
    let found = card.querySelector(`.${className}`);
    if (!found) {
      found = document.createElement("p");
      found.className = className;
      after.after(found);
    }
    return found;
  };

  const showMessage = (message) => {
    const steps = card.querySelector(".release-steps");
    if (!steps) return;
    if (message) {
      paragraph("release-message", steps).textContent = message;
    } else {
      card.querySelector(".release-message")?.remove();
    }
  };

  const showLog = (log) => {
    if (!log) return;
    let details = card.querySelector(".release-log");
    if (!details) {
      details = document.createElement("details");
      details.className = "release-log";
      const summary = document.createElement("summary");
      summary.textContent = "Technical details";
      details.append(summary, document.createElement("pre"));
      card.append(details);
      card.classList.add("wide");
    }
    details.querySelector("pre").textContent = log;
  };

  const answer = async () => {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), PATIENCE);
    try {
      const response = await fetch("/settings/release/status", {
        cache: "no-store",
        headers: { Accept: "application/json" },
        signal: controller.signal,
      });
      if (!response.ok) return null;
      const status = await response.json();
      return status && typeof status === "object" && "state" in status ? status : null;
    } catch {
      return null;
    } finally {
      clearTimeout(timer);
    }
  };

  const ask = async () => {
    const status = await answer();
    if (!status) {
      if (restarting) restarting.hidden = false;
      setTimeout(ask, EVERY);
      return;
    }
    if (restarting) restarting.hidden = true;
    const busy = status.state === "running" || status.requested === true;
    if (!busy || (status.started || "") !== started) {
      // Ended, or another release: the page as it is now, without what the
      // address asked for, so a confirmation is not said again.
      window.location.replace(window.location.pathname);
      return;
    }
    if (status.state === "running") {
      showSteps(Array.isArray(status.steps) ? status.steps : []);
      showMessage(status.message);
      showLog(status.log);
    }
    setTimeout(ask, EVERY);
  };

  setTimeout(ask, EVERY);
})();
