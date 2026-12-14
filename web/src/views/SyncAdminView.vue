<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import StatCard from '../components/StatCard.vue'
import AppIcon from '../components/AppIcon.vue'
import StatusBadge from '../components/StatusBadge.vue'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { formatDateTime, formatWhen } from '../format'
import {
  fetchSyncRuns,
  fetchSyncSchedule,
  saveSyncSchedule,
  startBackfill,
  startSync,
  type SyncRun,
  type SyncSchedule,
} from '../syncApi'
import { syncStatusChanged, useSyncStatus } from '../syncStatus'

const { status, start, stop } = useSyncStatus()

const runs = ref<SyncRun[] | null>(null)
const runsError = ref('')
const schedule = ref<SyncSchedule | null>(null)
const scheduleError = ref('')
const loaded = ref(false)

// 立即同步
const syncNotice = ref('')
const syncError = ref('')
const starting = ref(false)
const running = computed(() => starting.value || backfilling.value || (status.value?.running ?? false))

// 補抓舊課程：月份用 yyyy-MM，最晚是本月（API 也會擋未來的月份）
const now = new Date()
const maxMonth = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`
const backfillMonth = ref('')
const backfillNotice = ref('')
const backfillError = ref('')
const backfilling = ref(false)

// 頻率表單
const freqKind = ref<'Daily' | 'EveryHours'>('Daily')
const freqTime = ref('06:00')
const freqHours = ref(6)
const saving = ref(false)
const saveNotice = ref('')
const saveError = ref('')

const everyHoursOptions = computed(() => schedule.value?.allowedEveryHours ?? [1, 2, 3, 4, 6, 8, 12])

function describeFrequency(value: SyncSchedule): string {
  if (value.kind === 'Daily') return `每天 ${value.time}`
  if (value.kind === 'EveryHours') return value.everyHours === 1 ? '每小時' : `每 ${value.everyHours} 小時`
  return '自訂排程'
}

const frequencyText = computed(() => (schedule.value ? describeFrequency(schedule.value) : '—'))
const nextText = computed(() =>
  schedule.value?.nextFireTime ? formatWhen(schedule.value.nextFireTime) : '—',
)

function fillForm(value: SyncSchedule) {
  if (value.kind === 'Daily' && value.time) {
    freqKind.value = 'Daily'
    freqTime.value = value.time
  } else if (value.kind === 'EveryHours' && value.everyHours) {
    freqKind.value = 'EveryHours'
    freqHours.value = value.everyHours
  }
}

async function loadRuns() {
  try {
    runs.value = await fetchSyncRuns(20)
    runsError.value = ''
  } catch (error) {
    runsError.value = error instanceof Error ? error.message : '未知的錯誤'
  }
}

async function loadSchedule() {
  try {
    const value = await fetchSyncSchedule()
    schedule.value = value
    scheduleError.value = ''
    fillForm(value)
  } catch (error) {
    scheduleError.value = error instanceof Error ? error.message : '未知的錯誤'
  }
}

async function loadAll() {
  await Promise.all([loadRuns(), loadSchedule(), syncStatusChanged()])
  loaded.value = true
}

onMounted(() => {
  start()
  void loadAll()
})
onBeforeUnmount(stop)

// 同步開始、結束（包含排程在背景觸發的）時重新讀紀錄，同步中的那一列才會出現並更新
watch(
  () => `${status.value?.running}-${status.value?.runningRunId}-${status.value?.lastRun?.id}`,
  () => {
    if (!loaded.value) return
    void loadRuns()
    // 同步結束後排程的下次觸發時間可能已經往後
    if (!status.value?.running) void loadSchedule()
  },
)

// 同步結束後提示不再適用
watch(running, (now, before) => {
  if (before && !now) {
    syncNotice.value = ''
    backfillNotice.value = ''
  }
})

async function syncNow() {
  syncNotice.value = ''
  syncError.value = ''
  if (running.value) {
    syncNotice.value = '已有同步正在執行，請等它完成後再試。'
    return
  }
  starting.value = true
  try {
    const result = await startSync()
    // 等回應的這段時間使用者可能又按了一次（已經顯示「已有同步正在執行」），不要蓋掉那則提示
    if (!syncNotice.value) {
      syncNotice.value = result.started ? '已開始同步，完成後紀錄會自動更新。' : `${result.message}。`
    }
    await Promise.all([syncStatusChanged(), loadRuns()])
  } catch (error) {
    syncError.value = `無法開始同步：${error instanceof Error ? error.message : '未知的錯誤'}`
  } finally {
    starting.value = false
  }
}

function describeMonth(month: string): string {
  const [year, number] = month.split('-')
  return `${year} 年 ${Number(number)} 月`
}

async function backfillNow() {
  backfillNotice.value = ''
  backfillError.value = ''
  if (!backfillMonth.value) {
    backfillError.value = '請先選擇要補抓的月份。'
    return
  }
  if (running.value) {
    backfillNotice.value = '已有同步正在執行，請等它完成後再試。'
    return
  }
  backfilling.value = true
  try {
    const month = backfillMonth.value
    const result = await startBackfill(month)
    if (!backfillNotice.value) {
      backfillNotice.value = result.started
        ? `已開始補抓 ${describeMonth(month)}，完成後紀錄會自動更新。`
        : `${result.message}。`
    }
    await Promise.all([syncStatusChanged(), loadRuns()])
  } catch (error) {
    backfillError.value = error instanceof Error ? error.message : '未知的錯誤'
  } finally {
    backfilling.value = false
  }
}

async function saveFrequency() {
  saveNotice.value = ''
  saveError.value = ''
  saving.value = true
  try {
    const saved = await saveSyncSchedule(
      freqKind.value === 'Daily'
        ? { kind: 'Daily', time: freqTime.value }
        : { kind: 'EveryHours', everyHours: freqHours.value },
    )
    schedule.value = saved
    fillForm(saved)
    saveNotice.value = saved.nextFireTime
      ? `已儲存：${describeFrequency(saved)}，下次同步 ${formatWhen(saved.nextFireTime)}。`
      : `已儲存：${describeFrequency(saved)}。`
  } catch (error) {
    saveError.value = error instanceof Error ? error.message : '未知的錯誤'
  } finally {
    saving.value = false
  }
}

const triggerText = { Scheduled: '排程', Manual: '手動', Backfill: '補抓' } as const

function resultOf(run: SyncRun): { text: string; tone: 'good' | 'bad' | 'plain' } {
  switch (run.status) {
    case 'Running':
      return { text: '同步中', tone: 'plain' }
    case 'Succeeded':
      return { text: '成功', tone: 'good' }
    case 'CompletedWithErrors':
      return { text: '部分失敗', tone: 'bad' }
    default:
      return { text: '失敗', tone: 'bad' }
  }
}

function contentOf(run: SyncRun): string {
  if (run.status === 'Running') return '正在抓取…'
  if (run.status === 'Failed') return run.targetMonth ? `${describeMonth(run.targetMonth)}沒有補抓完成` : '這次同步沒有完成'
  const added = run.newLessonCount > 0 ? `新增 ${run.newLessonCount} 課` : '沒有新課程'
  return run.targetMonth ? `${describeMonth(run.targetMonth)}：${added}` : added
}
</script>

<template>
  <section class="admin">
    <PageHeader class="sync-heading" title="排程管理" illustration="/images/a07-header-admin.webp"><p class="lede">{{ frequencyText }} 自動同步，也可以現在同步或補抓舊課程。</p></PageHeader>

    <div class="facts">
      <StatCard label="已下載課程" :value="status ? `${status.lessonCount} 課` : '—'"><template #icon><AppIcon name="book" /></template></StatCard>
      <StatCard label="下次同步" :value="nextText"><template #icon><AppIcon name="review" /></template></StatCard>
    </div>

    <div class="sync-start">
      <div class="action-row">
        <button
          class="btn"
          type="button"
          data-testid="sync-now"
          :aria-disabled="running"
          :aria-busy="running"
          :class="{ 'is-busy': running }"
          @click="syncNow"
        >
          {{ running ? '同步中…' : '立即同步' }}
        </button>
        <p class="note" role="status" data-testid="sync-notice">{{ syncNotice }}</p>
      </div>
      <p v-if="syncError" class="note note-bad" role="alert">{{ syncError }}</p>
    </div>

    <div class="admin-block runs-block">
      <h2>同步紀錄</h2>
      <div v-if="runsError" class="notice" role="alert">
        <p>無法讀取同步紀錄：{{ runsError }}</p>
        <button class="btn" type="button" @click="loadRuns">重新讀取</button>
      </div>
      <div v-else-if="runs === null" class="skeleton" role="status">
        <span class="visually-hidden">正在讀取同步紀錄…</span>
        <i></i><i></i><i></i>
      </div>
      <div v-else-if="runs.length === 0" class="empty">
        <h3>還沒有同步紀錄</h3>
        <p>按「立即同步」抓第一批課程，或等排程時間到了自動同步。</p>
      </div>
      <div v-else class="table-wrap">
        <table class="runs" data-testid="sync-runs">
          <thead>
            <tr>
              <th scope="col">時間</th>
              <th scope="col">觸發</th>
              <th scope="col">結果</th>
              <th scope="col">內容</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="run in runs" :key="run.id" :data-run-id="run.id" :class="{ 'run-failed': resultOf(run).tone === 'bad' }">
              <td data-label="時間">
                <time :datetime="run.startedAt">{{ formatDateTime(run.startedAt) }}</time>
              </td>
              <td data-label="觸發">{{ triggerText[run.trigger] }}</td>
              <td data-label="結果" :class="`result-${resultOf(run).tone}`"><StatusBadge v-if="run.status !== 'Running'" :kind="resultOf(run).tone === 'bad' ? 'failure' : 'success'">{{ resultOf(run).text }}</StatusBadge><span v-else>{{ resultOf(run).text }}</span></td>
              <td data-label="內容">
                <span>{{ contentOf(run) }}</span>
                <div v-if="run.failures.length > 0" class="failures">
                  <p>{{ run.failures.length }} 項失敗</p>
                  <ul>
                    <li v-for="(failure, index) in run.failures" :key="index">
                      <code>{{ failure.item }}</code>
                      <span>{{ failure.reason }}</span>
                    </li>
                  </ul>
                  <p class="recovery">{{ run.targetMonth ? '請稍後補抓同一月份；已下載的課程會保留。' : '下次同步會重新檢查；也可以稍後按「立即同步」重試。' }} 若仍失敗，請確認原站是否能連線、該課程是否仍存在。</p>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
    <form class="admin-block frequency-block" aria-labelledby="freq-title" @submit.prevent="saveFrequency">
      <h2 id="freq-title">同步頻率</h2>
      <p v-if="scheduleError" class="note note-bad" role="alert">無法讀取目前的頻率：{{ scheduleError }}</p>
      <p v-if="schedule?.kind === 'Custom'" class="muted">
        目前使用設定檔的排程（<code>{{ schedule.cron }}</code>）。在這裡儲存後，會改用這裡的設定。
      </p>
      <fieldset class="freq">
        <legend class="visually-hidden">選擇同步頻率</legend>
        <div class="freq-row">
          <label class="choice">
            <input v-model="freqKind" type="radio" name="freq-kind" value="Daily" />
            每天固定時間
          </label>
          <input
            v-model="freqTime"
            class="input"
            type="time"
            required
            aria-label="每天同步的時間"
            :disabled="freqKind !== 'Daily'"
          />
        </div>
        <div class="freq-row">
          <label class="choice">
            <input v-model="freqKind" type="radio" name="freq-kind" value="EveryHours" />
            每隔幾小時
          </label>
          <select
            v-model.number="freqHours"
            class="input"
            aria-label="每隔幾小時同步一次"
            :disabled="freqKind !== 'EveryHours'"
          >
            <option v-for="hours in everyHoursOptions" :key="hours" :value="hours">
              {{ hours === 1 ? '每小時' : `每 ${hours} 小時` }}
            </option>
          </select>
        </div>
      </fieldset>
      <p v-if="schedule" class="muted">時間以 {{ schedule.timeZone }} 時區計算；每隔幾小時是從 00:00 起整點對齊。</p>
      <div class="action-row">
        <button class="btn" type="submit" :disabled="saving || !schedule">儲存頻率</button>
        <p class="note" role="status" data-testid="save-notice">{{ saveNotice }}</p>
      </div>
      <p v-if="saveError" class="note note-bad" role="alert">{{ saveError }}</p>
    </form>

    <form class="admin-block backfill-block" aria-labelledby="backfill-title" @submit.prevent="backfillNow">
      <h2 id="backfill-title">補抓舊課程</h2>
      <p class="muted">選一個月份，從原站該月的課程列表補抓還沒下載的課程；已經有的不會重抓。補抓和同步共用同一個流程，同一時間只會跑一個。</p>
      <div class="action-row">
        <label class="month-field">
          <span>要補抓的月份</span>
          <input v-model="backfillMonth" class="input" type="month" min="2000-01" :max="maxMonth" required />
        </label>
        <button
          class="btn"
          type="submit"
          data-testid="backfill-now"
          :aria-disabled="running"
          :aria-busy="backfilling"
          :class="{ 'is-busy': backfilling }"
        >
          {{ backfilling ? '補抓中…' : '補抓這個月' }}
        </button>
      </div>
      <p class="note" role="status" data-testid="backfill-notice">{{ backfillNotice }}</p>
      <p v-if="backfillError" class="note note-bad" role="alert" data-testid="backfill-error">{{ backfillError }}</p>
    </form>

  </section>
</template>

<style scoped>
.main > section.admin { max-width: 64rem; }
.admin { display: grid; grid-template-columns: minmax(0, 2fr) minmax(280px, 1fr); grid-template-areas: "header header" "start start" "facts facts" "runs frequency" "runs backfill"; gap: 20px; align-items: start; }
.sync-heading { grid-area: header; margin-bottom: 0; }
.sync-start { grid-area: start; display: grid; gap: 12px; }
.facts { grid-area: facts; display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; margin: 0; width: min(100%, 560px); }
.runs-block { grid-area: runs; }
.frequency-block { grid-area: frequency; }
.backfill-block { grid-area: backfill; }
.facts :deep(strong) { font-size: var(--text-stat); overflow-wrap: anywhere; }
.admin-block { display: grid; gap: 12px; justify-items: start; background: var(--surface); padding: 20px; border-radius: var(--radius-card); box-shadow: var(--shadow); }
.admin-block > * { max-width: 100%; }
.admin-block h2 { font-size: var(--text-section); }
.admin-block h3 { margin: 0; font-size: 1rem; }
.muted, .note { max-width: 65ch; }
.action-row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 16px; }
.note { min-height: 1.5em; font-size: var(--text-small); }
.note:empty { display: none; }
.note-bad { color: var(--danger); font-weight: var(--weight-heading); }
.btn.is-busy { display: inline-flex; align-items: center; gap: 10px; border-color: var(--border); background: var(--primary-light); color: var(--text); cursor: progress; }
.btn.is-busy::before { content: ""; width: 8px; height: 8px; background: var(--primary-ink); }
@media(prefers-reduced-motion: no-preference) { .btn.is-busy::before { animation: blink 1s steps(2, jump-none) infinite; } }
@keyframes blink { from { opacity: 1; } to { opacity: 0.25; } }
.month-field { display: grid; gap: 4px; font-weight: var(--weight-heading); }
.freq { display: grid; gap: 8px; margin: 0; padding: 0; border: 0; }
.freq-row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 16px; }
.choice { display: inline-flex; align-items: center; gap: 10px; min-width: 11rem; min-height: 44px; font-weight: var(--weight-heading); }
.choice input { width: 20px; height: 20px; margin: 0; accent-color: var(--primary-button); }
.input { width: auto; max-width: 100%; }
.input:disabled { border-color: var(--border); color: var(--muted); }
code { font-family: ui-monospace, Consolas, monospace; font-size: 0.875em; overflow-wrap: anywhere; }
.table-wrap { width: 100%; overflow-x: auto; }
.runs { width: 100%; border-collapse: collapse; font-size: var(--text-small); }
.runs th { text-align: start; font-size: var(--text-caption); color: var(--muted); }
.runs th, .runs td { padding: 12px; vertical-align: top; border-bottom: 1px solid var(--border); }
.runs td:first-child { white-space: nowrap; font-variant-numeric: tabular-nums; }
.runs th:nth-child(2), .runs td:nth-child(2), .runs :deep(.status-badge) { white-space: nowrap; }
.run-failed { background: var(--warm-accent-light); }
.result-plain { font-weight: var(--weight-heading); }
.failures { margin-top: 8px; }
.failures ul { display: grid; gap: 8px; margin: 8px 0; padding: 0; list-style: none; }
.failures li { display: grid; gap: 2px; }
.recovery { color: var(--warm-ink); max-width: 55ch; }
@media(max-width: 1100px) { .admin { grid-template-columns: minmax(0, 1fr); grid-template-areas: "header" "start" "facts" "runs" "frequency" "backfill"; } }
@media(max-width: 600px) {
  .facts { gap: 12px; }
  .facts :deep(.stat-card) { padding: 12px; gap: 8px; }
  .facts :deep(.stat-card-icon) { width: 28px; height: 32px; flex: none; }
  .facts :deep(.stat-card > div) { min-width: 0; }
}
@media(max-width: 600px) {
  .runs thead { display: none; }
  .runs tr { display: grid; padding-block: 10px; }
  .runs td { display: flow-root; padding: 8px 12px 8px 76px; border: 0; }
  .runs td::before { content: attr(data-label); float: inline-start; width: 56px; margin-inline-start: -64px; color: var(--muted); }
  .runs td:first-child { white-space: normal; }
}
</style>
