import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// 正式環境：建置結果輸出到 ASP.NET Core 的 wwwroot，由同一個站台提供（同 origin、不需 CORS）。
// 開發環境：Vite 開發伺服器把 /api 轉發給本機的 API（預設 http://localhost:5080）。
const apiTarget = process.env.API_PROXY_TARGET ?? 'http://localhost:5080'

export default defineConfig({
  plugins: [vue()],
  build: {
    outDir: '../src/EnglishNews.Web/wwwroot',
    emptyOutDir: true,
  },
  server: {
    port: 5173,
    proxy: {
      '/api': { target: apiTarget, changeOrigin: false },
    },
  },
})
