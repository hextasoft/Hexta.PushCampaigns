import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';

// The demo uses the library's sources, so changes show at once. Port 4300 is allowed by the campaigns sample host's
// CORS policy (4200 is the Angular demo's).
export default defineConfig({
  root: fileURLToPath(new URL('.', import.meta.url)),
  plugins: [react()],
  resolve: {
    alias: {
      '@hexta/push-campaigns-react': fileURLToPath(new URL('../src/index.ts', import.meta.url)),
    },
  },
  server: { port: 4300, strictPort: true },
  preview: { port: 4300, strictPort: true },
  build: { outDir: 'dist', emptyOutDir: true },
});
