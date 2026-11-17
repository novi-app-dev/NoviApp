import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Served by the API at /dispatch/ (Program.cs). `npm run build` writes into the API's wwwroot;
// `npm run dev` (port 5173) proxies /api to the API running in Docker on 8080.
export default defineConfig({
  base: "/dispatch/",
  plugins: [react()],
  build: {
    outDir: "../TaxiDispatch.Api/wwwroot/dispatch",
    emptyOutDir: true,
  },
  server: {
    port: 5173,
    // ws: the live-update hub (/api/hubs/dispatch) uses WebSockets
    proxy: { "/api": { target: process.env.API_URL ?? "http://localhost:8080", ws: true } },
  },
});
