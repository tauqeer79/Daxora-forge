import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
export default defineConfig({
  plugins: [react()],
  base: "/etl-ui/",
  build: {
    outDir: "../src/DataEngineering.Web/wwwroot/etl-ui",
    emptyOutDir: true,
    cssCodeSplit: false,
    rollupOptions: {
      output: {
        entryFileNames: "assets/workspace.js",
        assetFileNames: (asset) =>
          asset.name?.endsWith(".css")
            ? "assets/workspace.css"
            : "assets/[name]-[hash][extname]",
      },
    },
  },
  server: { proxy: { "/api": "http://localhost:51793" } },
});

