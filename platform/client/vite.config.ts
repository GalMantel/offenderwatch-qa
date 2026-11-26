import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv } from 'vite'

// The browser only ever talks to this dev server. /api and /hubs are forwarded to the platform
// API, so the client uses relative URLs (no CORS, and SignalR's WebSocket goes through the same
// origin). Override the API address with PLATFORM_API, e.g. PLATFORM_API=http://localhost:6000.
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '')
  const api = env.PLATFORM_API || 'http://localhost:5080'
  return {
    plugins: [react()],
    server: {
      port: 5173,
      strictPort: true,
      proxy: {
        '/api': { target: api, changeOrigin: true },
        '/hubs': { target: api, changeOrigin: true, ws: true },
      },
    },
  }
})
