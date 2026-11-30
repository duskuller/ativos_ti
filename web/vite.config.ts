import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Build vai direto para o wwwroot do NetMap.Server (o servidor serve a SPA).
export default defineConfig({
  plugins: [react()],
  build: {
    outDir: '../src/NetMap.Server/wwwroot',
    emptyOutDir: true,
  },
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://localhost:5080', changeOrigin: true },
      '/hubs': { target: 'http://localhost:5080', changeOrigin: true, ws: true },
    },
  },
});
