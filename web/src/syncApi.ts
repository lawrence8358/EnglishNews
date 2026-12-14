// 同步與排程管理的 API（對應 src/EnglishNews.Web/Api/SyncEndpoints.cs），只有管理員能用
import { notifyAdminUnauthorized } from './api'

export type SyncFailure = { item: string; reason: string }

export type SyncRun = {
  id: number
  trigger: 'Scheduled' | 'Manual' | 'Backfill'
  status: 'Running' | 'Succeeded' | 'CompletedWithErrors' | 'Failed'
  startedAt: string
  finishedAt: string | null
  newLessonCount: number
  failures: SyncFailure[]
  /** 補抓的月份（yyyy-MM），只有補抓才有 */
  targetMonth: string | null
}

export type SyncStatus = {
  running: boolean
  runningRunId: number | null
  lastRun: SyncRun | null
  lessonCount: number
}

export type SyncSchedule = {
  kind: 'Daily' | 'EveryHours' | 'Custom'
  /** Daily 的時間（HH:mm） */
  time: string | null
  everyHours: number | null
  cron: string
  timeZone: string
  nextFireTime: string | null
  allowedEveryHours: number[]
}

export type ScheduleInput =
  | { kind: 'Daily'; time: string }
  | { kind: 'EveryHours'; everyHours: number }

/** 立即同步的結果：開始了，或因為已有同步在執行而被擋下。 */
export type StartSyncResult = { started: true; runId: number } | { started: false; message: string }

async function readError(response: Response): Promise<string> {
  // 管理員登入失效：交給應用程式導向登入頁
  if (response.status === 401) notifyAdminUnauthorized()
  try {
    const body = (await response.json()) as { message?: string }
    if (body.message) return body.message
  } catch {
    // 沒有 JSON 內容時用狀態碼說明
  }
  return `API 回應 ${response.status}`
}

async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(url, { signal, headers: { Accept: 'application/json' } })
  if (!response.ok) throw new Error(await readError(response))
  return (await response.json()) as T
}

export const fetchSyncStatus = (signal?: AbortSignal) => getJson<SyncStatus>('/api/sync/status', signal)

export const fetchSyncRuns = (limit = 20, signal?: AbortSignal) =>
  getJson<SyncRun[]>(`/api/sync/runs?limit=${limit}`, signal)

export const fetchSyncSchedule = (signal?: AbortSignal) => getJson<SyncSchedule>('/api/sync/schedule', signal)

export async function startSync(): Promise<StartSyncResult> {
  const response = await fetch('/api/sync', { method: 'POST', headers: { Accept: 'application/json' } })
  if (response.status === 202) {
    const body = (await response.json()) as { runId: number }
    return { started: true, runId: body.runId }
  }
  if (response.status === 409) return { started: false, message: await readError(response) }
  throw new Error(await readError(response))
}

/** 補抓指定月份（yyyy-MM）的舊課程；月份不合法會丟出錯誤（訊息是 API 給的說明），已有同步在跑則回傳未開始。 */
export async function startBackfill(month: string): Promise<StartSyncResult> {
  const response = await fetch('/api/sync/backfill', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify({ month }),
  })
  if (response.status === 202) {
    const body = (await response.json()) as { runId: number }
    return { started: true, runId: body.runId }
  }
  if (response.status === 409) return { started: false, message: await readError(response) }
  throw new Error(await readError(response))
}

export async function saveSyncSchedule(input: ScheduleInput): Promise<SyncSchedule> {
  const response = await fetch('/api/sync/schedule', {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(input),
  })
  if (!response.ok) throw new Error(await readError(response))
  return (await response.json()) as SyncSchedule
}
