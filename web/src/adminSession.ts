import { reactive } from 'vue'
import { fetchAdminStatus } from './adminApi'

/**
 * 管理員身分與首次設定狀態。和家人的成員身分（session.ts）分開：管理員不是家庭成員。
 * `setupRequired` 為 null 代表還沒問過伺服器。
 */
export const adminSession = reactive<{ setupRequired: boolean | null; username: string | null }>({
  setupRequired: null,
  username: null,
})

/** 向伺服器確認「要不要首次設定」與「這個瀏覽器是不是管理員」，結果寫入 adminSession。 */
export async function refreshAdmin(): Promise<void> {
  const status = await fetchAdminStatus()
  adminSession.setupRequired = status.setupRequired
  adminSession.username = status.signedIn ? status.username : null
}

export function setAdmin(username: string | null) {
  adminSession.setupRequired = false
  adminSession.username = username
}
