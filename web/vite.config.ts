/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The API runs on http://localhost:5032 (dotnet run). Proxying keeps the SPA and API same-origin,
// so the auth cookie stays SameSite=Strict and no CORS policy is needed.
const api = process.env.ATTENDANCE_API_URL ?? 'http://localhost:5032';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': { target: api, changeOrigin: false },
      '/health': { target: api, changeOrigin: false },
    },
  },
  build: {
    // Served by the API in production-like runs (`dotnet run` after `npm run build`).
    outDir: '../src/AttendanceManagement.Api/wwwroot',
    emptyOutDir: true,
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
  },
});
