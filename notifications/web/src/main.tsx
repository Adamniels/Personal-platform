import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App, SETTINGS_PATH } from "./app";

const root = document.getElementById("root");
if (!root) throw new Error("index.html has no #root element");

// Notification settings is a page under Settings, which the menu marks, as Agent keys is.
if (window.location.pathname === SETTINGS_PATH) {
	document.querySelector("platform-nav")?.setAttribute("current", "settings");
}

createRoot(root).render(
	<StrictMode>
		<App />
	</StrictMode>,
);
