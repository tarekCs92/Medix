import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Dev: the API runs on http://localhost:5080 (src/backend/src/Medix.Api). Same-origin /api in prod/Edge.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://localhost:5080',
    },
  },
});
