import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// The notification service serves the build: index.html for its pages, the files under
// /notifications/assets/, and the service worker, built from src/sw/worker.ts to sw.js beside
// index.html, at a fixed name, since a browser registers it by its address. The page loads the
// design files and the nav bar from the proxy at runtime, as every frontend does; they are not
// bundled. See notifications/README.md.
export default defineConfig({
	base: "/notifications/",
	plugins: [react()],
	// @platform/ui is linked from design/ui, which has React in its own node_modules for its
	// tests. Two copies of React on one page break hooks.
	resolve: { dedupe: ["react", "react-dom"] },
	build: {
		outDir: "dist",
		emptyOutDir: true,
		rollupOptions: {
			input: { main: "index.html", sw: "src/sw/worker.ts" },
			output: {
				entryFileNames: (chunk) =>
					chunk.name === "sw" ? "sw.js" : "assets/[name]-[hash].js",
			},
		},
	},
});
