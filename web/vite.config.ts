import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

const apiUrl = process.env.LEAVENOW_API_URL ?? 'http://localhost:5272'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@': path.resolve(import.meta.dirname, './src') },
  },
  server: {
    port: 5173,
    // The API runs on :5272 (src/LeaveNow.Api/Properties/launchSettings.json). Verification runs set LEAVENOW_API_URL
    // to point at their own isolated API instance.
    proxy: {
      '/api': apiUrl,
      '/hangfire': apiUrl,
    },
  },
})
