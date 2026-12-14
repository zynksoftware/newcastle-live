import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// In development the React app runs on :5173 and forwards /api to the .NET API.
// In production nginx (or any reverse proxy) does the same - see ../deploy/nginx.conf.
export default defineConfig({
  plugins: [react()],
  preview: { proxy: { '/api': { target: process.env.API_URL ?? 'http://localhost:8080', changeOrigin: true } } },
  server: { proxy: { '/api': { target: process.env.API_URL ?? 'http://localhost:8080', changeOrigin: true } } },
})
