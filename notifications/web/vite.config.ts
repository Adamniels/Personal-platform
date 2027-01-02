import react from "@vitejs/plugin-react";
import { defineConfig, type UserConfig } from "vite";

// The notification service serves the build: index.html for its pages, the files under
// /notifications/assets/, and the service worker, built from src/sw/worker.ts to sw.js beside
// index.html, at a fixed name, since a browser registers it by its address. The page loads the
// design files and the nav bar from the proxy at runtime, as every frontend does; they are not
// bundled. See notifications/README.md.

const page: UserConfig = {
	base: "/notifications/",
	plugins: [react()],
	// @platform/ui is linked from design/ui, which has React in its own node_modules for its
	// tests. Two copies of React on one page break hooks.
	resolve: { dedupe: ["react", "react-dom"] },
	build: {
		outDir: "dist",
		emptyOutDir: true,
		rollupOptions: {
			input: { main: "index.html" },
			output: { entryFileNames: "assets/[name]-[hash].js" },
		},
	},
};

// The worker is a build of its own, `vite build --mode worker`, which npm run build runs after
// the page's: it is registered as a classic worker, which cannot import, so it must be one file,
// and in one build with the page the functions both use, src/sw/logic.ts, would be split into a
// chunk of their own that the worker imports.
const worker: UserConfig = {
	base: "/notifications/",
	build: {
		outDir: "dist",
		emptyOutDir: false,
		copyPublicDir: false,
		rollupOptions: {
			input: { sw: "src/sw/worker.ts" },
			output: { entryFileNames: "sw.js" },
		},
	},
};

export default defineConfig(({ mode }) => (mode === "worker" ? worker : page));
