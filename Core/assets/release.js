// The release dialogs of Settings › Release: a button with `data-dialog`
// naming a dialog's id opens it as the browser's modal dialog, and a dialog
// with `data-open`, the one a refused password came from, opens with the
// page. Cancel, Escape and the backdrop close it. Once its form is sent the
// confirming button is busy, saying "Releasing…", and Cancel, Escape and the
// backdrop do nothing until the answer replaces the page, as the dialog rule
// in design/DESIGN.md says. See "The release page" in
// Core/docs/core-architecture.md.
(() => {
  for (const opener of document.querySelectorAll("button[data-dialog]")) {
    const dialog = document.getElementById(opener.dataset.dialog);
    if (!dialog) continue;
    opener.addEventListener("click", () => dialog.showModal());
  }
  for (const dialog of document.querySelectorAll("dialog.release-dialog")) {
    const form = dialog.querySelector("form");
    const cancel = dialog.querySelector("button[data-cancel]");
    const confirm = form.querySelector('button[type="submit"]');
    let busy = false;
    const close = () => {
      if (!busy) dialog.close();
    };
    cancel.addEventListener("click", close);
    // A click on the dialog itself, not its content, is on the backdrop.
    dialog.addEventListener("click", (event) => {
      if (event.target === dialog) close();
    });
    dialog.addEventListener("cancel", (event) => {
      if (busy) event.preventDefault();
    });
    form.addEventListener("submit", (event) => {
      if (busy) {
        event.preventDefault();
        return;
      }
      busy = true;
      confirm.textContent = "Releasing…";
      confirm.setAttribute("aria-busy", "true");
      cancel.setAttribute("aria-disabled", "true");
    });
    if (dialog.hasAttribute("data-open")) dialog.showModal();
  }
})();
