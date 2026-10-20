import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// أثناء التطوير: الواجهة على 5173 وتُحوَّل طلبات /api و /hubs إلى الخادم
// عند البناء: تُنسخ الملفات إلى wwwroot في مشروع الـ API لتعمل المنظومة من موقع واحد
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://localhost:5080', changeOrigin: true },
      '/hubs': { target: 'http://localhost:5080', ws: true, changeOrigin: true }
    }
  },
  build: {
    outDir: '../backend/AAMS.Api/wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 900
  }
});
