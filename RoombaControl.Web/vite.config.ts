import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// In dev, proxy API + SignalR to the .NET backend so the frontend can use
// same-origin relative URLs (identical to production, where it's served from wwwroot).
const backend = 'http://localhost:5180'

// https://vite.dev/config/
export default defineConfig({
  plugins: [vue()],
  build: {
    // Emit straight into the API's wwwroot so `dotnet run` serves the built SPA.
    outDir: '../RoombaControl.Api/wwwroot',
    emptyOutDir: true,
  },
  server: {
    proxy: {
      '/api': { target: backend, changeOrigin: true },
      '/hub': { target: backend, changeOrigin: true, ws: true },
    },
  },
})
