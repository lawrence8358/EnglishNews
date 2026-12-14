import { reactive } from 'vue'
import { fetchMe, type Member } from './api'

/** 目前通過 PIN 驗證的成員。`loaded` 為 false 代表還沒問過伺服器。 */
export const session = reactive<{ member: Member | null; loaded: boolean }>({ member: null, loaded: false })

/** 向伺服器確認目前的身分（cookie 是否仍有效），結果寫入 session。 */
export async function refreshSession(): Promise<Member | null> {
  session.member = await fetchMe()
  session.loaded = true
  return session.member
}

export function setMember(member: Member | null) {
  session.member = member
  session.loaded = true
}
