import { defineConfig } from "vite"
import react from "@vitejs/plugin-react"
import tailwindcss from "@tailwindcss/vite"
import path from "node:path"

// The browser talks to one origin only: the dev server forwards API, session,
// sign-in and SignalR paths to the API (docker compose: http://localhost:8080).
const apiTarget = process.env.VITE_API_PROXY_TARGET ?? "http://localhost:8080"

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: {
      "@": path.resolve(import.meta.dirname, "src"),
    },
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      "/api": apiTarget,
      "/bff": apiTarget,
      "/connect": apiTarget,
      "/hubs": { target: apiTarget, ws: true },
    },
  },
})
