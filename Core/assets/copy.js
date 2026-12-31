// The Copy button of a command the core shows, such as the one that connects
// Claude Code on the answer to making an agent key: a button with
// `data-copy` naming the id of the element whose text it copies. Pressed, it
// puts that text on the clipboard and says "Copied"; where the browser
// refuses, it says "Select and copy it", and the text stays selectable where
// it is. "Copied" turns back to "Copy" after a moment, so it can be pressed
// again; "Select and copy it" stays, since it is what to do. See "The
// core's frontend" in Core/docs/core-architecture.md.
(() => {
  const AGAIN = 2000;
  for (const button of document.querySelectorAll("button[data-copy]")) {
    const source = document.getElementById(button.dataset.copy);
    if (!source) continue;
    let timer;
    button.addEventListener("click", async () => {
      clearTimeout(timer);
      try {
        await navigator.clipboard.writeText(source.textContent);
        button.textContent = "Copied";
        timer = setTimeout(() => {
          button.textContent = "Copy";
        }, AGAIN);
      } catch {
        button.textContent = "Select and copy it";
      }
    });
  }
})();
