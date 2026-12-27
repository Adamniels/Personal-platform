// Home, read again when the person comes back to it. Home is drawn by the
// core on the server, with no framework, so it is as fresh as its last load:
// when the page becomes visible again more than a minute after it was drawn,
// it is loaded anew, and what needs the person is the menu's number again.
// Only on coming back, never while the person looks at it, so nothing moves
// under them. Coming back by the browser's back button restores the page from
// its cache without a visibility change, so `pageshow` asks the same. See
// "The core's frontend" in Core/docs/core-architecture.md.
(() => {
  const AFTER = 60_000;
  const drawn = Date.now();
  const again = () => {
    if (document.visibilityState === "visible" && Date.now() - drawn > AFTER) {
      location.reload();
    }
  };
  document.addEventListener("visibilitychange", again);
  window.addEventListener("pageshow", (event) => {
    if (event.persisted) again();
  });
})();
