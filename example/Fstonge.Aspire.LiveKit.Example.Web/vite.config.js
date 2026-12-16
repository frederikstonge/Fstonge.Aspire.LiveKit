import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const api = process.env.services__apiservice__http__0;

export default defineConfig({
  plugins: [react()],
  server: {
    proxy: api ? { '/api': { target: api, changeOrigin: true } } : undefined,
  },
});
