import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Build trafia do wwwroot backendu, żeby ASP.NET serwował aplikację z jednego portu.
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: { '/api': 'http://localhost:8090' },
  },
  build: {
    outDir: '../backend/PrintShare/wwwroot',
    emptyOutDir: true,
  },
});
