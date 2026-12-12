import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// The development proxy forwards /api to the backend; BACKEND_URL changes where (e.g. another port).
const backend = process.env.BACKEND_URL ?? "http://localhost:8000";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    proxy: {
      "/api/v1/ws": { target: backend.replace(/^http/, "ws"), ws: true },
      "/api": { target: backend },
    },
  },
});
