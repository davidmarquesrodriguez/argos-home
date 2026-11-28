import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// The build goes into the Windows project, which embeds it in the .exe.
// In dev mode (npm run dev) /api is forwarded to the app started with ARGOSHOME_DEV_URL=http://localhost:5173.
export default defineConfig({
  plugins: [react()],
  build: {
    outDir: "../src/ArgosHome.Windows/wwwroot",
    emptyOutDir: true,
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      "/api": { target: "http://127.0.0.1:5180", changeOrigin: true },
    },
  },
});
