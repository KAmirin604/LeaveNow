import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@': path.resolve(import.meta.dirname, './src') },
  },
  server: {
    port: 5173,
    // The API runs on :5272 (see src/LeaveNow.Api/Properties/launchSettings.json).
    proxy: {
      '/api': 'http://localhost:5272',
      '/hangfire': 'http://localhost:5272',
    },
  },
})
