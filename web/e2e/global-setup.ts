import { request, type FullConfig } from '@playwright/test'
import { E2E_ADMIN } from './support'

// 系統還沒有管理員時，所有頁面都會導向「首次設定」。共用的 E2E 站台在測試開始前先建好一位管理員，
// 其他測試才能直接測自己的流程；首次設定本身由 admin.spec.ts 在自己的站台（空的資料庫）上驗證。
export default async function globalSetup(config: FullConfig) {
  const baseUrls = new Set(
    config.projects
      .filter((project) => ['site', 'sync'].includes(project.name))
      .map((project) => project.use.baseURL)
      .filter((url): url is string => !!url),
  )

  for (const baseURL of baseUrls) {
    const context = await request.newContext({ baseURL })
    const response = await context.post('/api/admin/setup', { data: E2E_ADMIN })
    // 201 建好了；409 代表重複使用的站台已經有管理員
    if (response.status() !== 201 && response.status() !== 409) {
      throw new Error(`無法在 ${baseURL} 建立 E2E 管理員：HTTP ${response.status()}`)
    }
    await context.dispose()
  }
}
