import { svelte } from '@sveltejs/vite-plugin-svelte'
import { defineConfig } from 'vite'

const api = 'http://127.0.0.1:5180'

export default defineConfig({
  plugins: [svelte()],
  build: { license: { fileName: 'third-party-notices.txt' } },
  server: {
    host: '127.0.0.1',
    port: 5173,
    strictPort: true,
    proxy: {
      '/api': api,
      '/hubs': { target: api, ws: true }
    }
  }
})
