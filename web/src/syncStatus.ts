import { readonly, ref } from 'vue'
import { fetchSyncStatus, type SyncStatus } from './syncApi'

// 全站共用的同步狀態：側邊欄顯示上次同步，排程管理頁用它判斷「同步中」。
// 同步進行時每 2 秒更新一次，平常每 30 秒更新一次（只要有畫面在用就會持續）。
const status = ref<SyncStatus | null>(null)
const failed = ref(false)

let users = 0
let timer: number | undefined
let inFlight: Promise<void> | undefined

const FAST_MS = 2_000
const SLOW_MS = 30_000

export function refreshSyncStatus(): Promise<void> {
  // 同時間只問一次，避免輪詢與手動更新重疊
  inFlight ??= fetchSyncStatus()
    .then((value) => {
      status.value = value
      failed.value = false
    })
    .catch(() => {
      failed.value = true
    })
    .finally(() => {
      inFlight = undefined
    })
  return inFlight
}

function schedule() {
  window.clearTimeout(timer)
  if (users === 0) return
  timer = window.setTimeout(async () => {
    await refreshSyncStatus()
    schedule()
  }, status.value?.running ? FAST_MS : SLOW_MS)
}

/** 通知狀態可能剛改變（例如剛按下立即同步）：立刻更新並調整輪詢頻率。 */
export async function syncStatusChanged() {
  await refreshSyncStatus()
  schedule()
}

/** 有畫面開始使用同步狀態時呼叫，回傳停止使用的函式。 */
export function useSyncStatus() {
  const stop = () => {
    users = Math.max(0, users - 1)
    if (users === 0) window.clearTimeout(timer)
  }
  return {
    status: readonly(status),
    failed: readonly(failed),
    start() {
      users++
      if (users === 1 || status.value === null) void syncStatusChanged()
      else schedule()
    },
    stop,
  }
}
