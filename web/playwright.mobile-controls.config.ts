import { defineConfig } from '@playwright/test'
import config from './playwright.screenshots.config'

// 獨立暫存站台，僅重拍手機按鈕與 PIN 修正的審查截圖。
export default defineConfig({ ...config, testMatch: 'mobile-controls.spec.ts' })
