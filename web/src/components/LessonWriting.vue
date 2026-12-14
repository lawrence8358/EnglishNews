<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { onBeforeRouteLeave, onBeforeRouteUpdate } from 'vue-router'
import { ApiError, call } from '../api'

type Writing = {
  note: string
  answers: Record<string, string>
  updatedAt: string | null
  questions: { id: number; position: number; prompt: string }[]
}
const props = withDefaults(defineProps<{ lessonId: number; showDiscussion?: boolean }>(), { showDiscussion: true })
const writing = ref<Writing | null>(null)
const saved = ref('')
const error = ref('')
const loading = ref(false)
const saving = ref(false)
const snapshot = () => JSON.stringify({ note: writing.value?.note ?? '', answers: writing.value?.answers ?? {} })
const dirty = computed(() => writing.value !== null && snapshot() !== saved.value)
let controller: AbortController | undefined

async function load() {
  controller?.abort()
  controller = new AbortController()
  const signal = controller.signal
  writing.value = null
  error.value = ''
  loading.value = true
  try {
    writing.value = await call<Writing>('GET', `/api/me/lessons/${props.lessonId}/writing`, { signal })
    // 空白回答一併初始化，避免點入尚未回答的題目就標為已修改。
    writing.value.answers = Object.fromEntries(writing.value.questions.map(q => [q.id, writing.value!.answers[q.id] ?? '']))
    saved.value = snapshot()
  } catch (e) {
    if (signal.aborted) return
    error.value = e instanceof ApiError ? e.message : '讀不到筆記與回答，請重試。'
  } finally {
    if (!signal.aborted) loading.value = false
  }
}
watch(() => props.lessonId, load, { immediate: true })

/** 自動儲存：停止輸入約 1 秒後存一次；存的當下又有修改，存完再存一次。失敗時不自動重試，等下一次修改或按「立即儲存」。 */
const AUTOSAVE_MS = 1000
let autosaveTimer: number | undefined
let again = false

function cancelAutosave() {
  if (autosaveTimer !== undefined) window.clearTimeout(autosaveTimer)
  autosaveTimer = undefined
}

watch(() => (writing.value ? snapshot() : null), (value) => {
  if (value === null || value === saved.value) return
  cancelAutosave()
  autosaveTimer = window.setTimeout(() => void save(), AUTOSAVE_MS)
})

async function save() {
  cancelAutosave()
  if (!writing.value) return
  if (saving.value) {
    again = true
    return
  }
  const body = JSON.parse(snapshot())
  saving.value = true
  error.value = ''
  try {
    const result = await call<Writing>('PUT', `/api/me/lessons/${props.lessonId}/writing`, { body })
    saved.value = JSON.stringify(body)
    if (writing.value) writing.value.updatedAt = result.updatedAt
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : '儲存失敗，內容仍保留在畫面上，請重試。'
  } finally {
    saving.value = false
  }
  if (again) {
    again = false
    if (dirty.value && !error.value) void save()
  }
}

const savedTime = computed(() => {
  if (!writing.value?.updatedAt) return ''
  const at = new Date(writing.value.updatedAt)
  return `${String(at.getHours()).padStart(2, '0')}:${String(at.getMinutes()).padStart(2, '0')}`
})
const statusText = computed(() => {
  if (saving.value) return '正在儲存…'
  if (error.value) return '還沒存起來'
  if (dirty.value) return '有尚未儲存的修改'
  return writing.value?.updatedAt ? `已自動儲存（${savedTime.value}）` : '還沒有筆記或回答'
})

/** 離開前：有修改就先存（不必等）；上次儲存失敗時才請使用者確認。 */
function confirmLeave() {
  if (!dirty.value) return true
  if (!error.value) {
    void save()
    return true
  }
  return window.confirm('筆記或討論回答沒有存起來。確定要離開並放棄修改嗎？')
}
onBeforeRouteLeave(confirmLeave)
onBeforeRouteUpdate((to, from) => to.params.id === from.params.id || confirmLeave())
function beforeUnload(event: BeforeUnloadEvent) {
  if (!dirty.value) return
  event.preventDefault()
  event.returnValue = ''
}
window.addEventListener('beforeunload', beforeUnload)
onBeforeUnmount(() => {
  controller?.abort()
  window.removeEventListener('beforeunload', beforeUnload)
  // 換分頁時元件會被移除：還沒存的修改照樣送出
  if (autosaveTimer !== undefined && dirty.value) void save()
  cancelAutosave()
})
</script>

<template>
  <section class="writing" aria-labelledby="writing-heading">
    <div class="writing-head">
      <h2 id="writing-heading">我的筆記與回答</h2>
      <p v-if="writing" class="writing-status" :class="{ 'is-error': error }" role="status">{{ statusText }}</p>
    </div>
    <p class="muted">只有你自己看得到。打完字會自動儲存。</p>
    <p v-if="loading" role="status">正在載入筆記與回答…</p>
    <form v-else-if="writing" @submit.prevent="save">
      <fieldset>
        <legend>編輯我的筆記與回答</legend>
        <label for="lesson-note">課程筆記</label>
        <textarea id="lesson-note" v-model="writing.note" rows="4" maxlength="10000" aria-describedby="writing-limit" />
        <div v-show="showDiscussion" class="responses">
          <h3>寫下我的討論回答</h3>
          <p v-if="!writing.questions.length" class="muted">本課還沒有可回答的討論題，你仍可寫課程筆記。</p>
          <details v-for="q in writing.questions" :key="q.id">
            <summary><span>第 {{ q.position + 1 }} 題</span> <span lang="en">{{ q.prompt }}</span></summary>
            <label :for="`writing-${q.id}`">第 {{ q.position + 1 }} 題的回答</label>
            <textarea :id="`writing-${q.id}`" v-model="writing.answers[q.id]" rows="4" maxlength="10000" aria-describedby="writing-limit" />
          </details>
        </div>
      </fieldset>
      <p id="writing-limit" class="muted limit">筆記與每題回答最多各 10,000 字；清空即可移除內容。</p>
      <div v-if="error" class="actions">
        <p class="error" role="alert">{{ error }}</p>
        <button type="submit" class="btn" :disabled="saving">{{ saving ? '儲存中…' : '立即儲存' }}</button>
      </div>
    </form>
    <template v-else-if="error">
      <p class="error" role="alert">{{ error }}</p>
      <button class="btn btn-ghost" type="button" @click="load">重新載入筆記與回答</button>
    </template>
  </section>
</template>

<style scoped>
.writing { display: grid; gap: 6px; padding: 22px 20px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--surface); box-shadow: var(--shadow); }
.writing-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 4px 12px; }
h2 { font-size: var(--text-section); color: var(--text); }
.writing-status { font-size: var(--text-caption); color: var(--primary-ink); }
.writing-status.is-error { color: var(--danger); }
fieldset { border: 0; padding: 0; margin: 14px 0 0; min-width: 0; }
legend { position: absolute; width: 1px; height: 1px; padding: 0; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
label { display: block; font-weight: 600; margin-bottom: 0.5rem; color: var(--text); }
textarea { display: block; width: 100%; padding: 12px 14px; resize: vertical; min-height: 7rem; border: 1px solid var(--border); border-radius: var(--radius-control); background: var(--surface); color: var(--text); font: inherit; line-height: 1.7; }
textarea:focus-visible { outline: 2px solid var(--primary); outline-offset: 1px; border-color: var(--primary); }
.responses { margin-top: 1.5rem; }
h3 { margin-bottom: 0.5rem; font-size: 1rem; font-weight: 600; color: var(--text); }
details { border-bottom: 1px solid var(--border); padding-bottom: 0.5rem; }
summary { min-height: 2.75rem; padding: 0.75rem 0; cursor: pointer; overflow-wrap: anywhere; line-height: 1.7; }
summary span:first-child { font-weight: 600; margin-right: 0.5rem; color: var(--primary-ink); }
details textarea { margin-bottom: 0.75rem; }
.limit { margin-top: 0.75rem; font-size: var(--text-caption); }
.actions { display: flex; flex-wrap: wrap; align-items: center; gap: 0.75rem; margin-top: 1rem; }
.error { color: var(--danger); }
</style>
