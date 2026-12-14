<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { onBeforeRouteLeave, RouterLink } from 'vue-router'
import { call } from '../api'
import PageHeader from '../components/PageHeader.vue'
import SearchBar from '../components/SearchBar.vue'
import BaseButton from '../components/BaseButton.vue'
import FormError from '../components/FormError.vue'

type Entry = { lessonId: number; lessonTitle: string; questionId: number | null; prompt: string; text: string; updatedAt: string }
type Writing = { note: string; answers: Record<string, string>; updatedAt: string; questions: { id: number }[] }
const entries = ref<Entry[]>([])
const search = ref('')
const selected = ref<Entry>()
const draft = ref('')
const saved = ref('')
const loading = ref(true)
const saving = ref(false)
const error = ref('')
let timer: ReturnType<typeof setTimeout> | undefined
const dirty = computed(() => draft.value !== saved.value)
const filtered = computed(() => entries.value.filter(e => `${e.lessonTitle} ${e.prompt} ${e.text}`.toLocaleLowerCase().includes(search.value.toLocaleLowerCase())))
async function load() {
  loading.value = true; error.value = ''
  try {
    entries.value = await call<Entry[]>('GET', '/api/me/writing')
    if (window.matchMedia('(min-width: 60.01rem)').matches && entries.value[0]) await select(entries.value[0])
  }
  catch (e) { error.value = e instanceof Error ? e.message : '讀不到筆記，請重試。' }
  finally { loading.value = false }
}
async function save(): Promise<boolean> {
  clearTimeout(timer)
  if (!dirty.value || !selected.value) return true
  if (saving.value) return false
  const entry = selected.value
  const text = draft.value
  saving.value = true; error.value = ''
  try {
    // 先取得同課其他回答，僅替換目前這一則，保留未編輯內容。
    const writing = await call<Writing>('GET', `/api/me/lessons/${entry.lessonId}/writing`)
    writing.answers = Object.fromEntries(Object.entries(writing.answers).filter(([id]) => writing.questions.some(q => q.id === Number(id))))
    if (entry.questionId === null) writing.note = text
    else writing.answers[entry.questionId] = text
    const result = await call<Writing>('PUT', `/api/me/lessons/${entry.lessonId}/writing`, { body: { note: writing.note, answers: writing.answers } })
    entry.text = text; entry.updatedAt = result.updatedAt; saved.value = text
    return true
  } catch (e) { error.value = e instanceof Error ? e.message : '儲存失敗，草稿仍在畫面上，請再試一次。'; return false }
  finally { saving.value = false; if (dirty.value && !error.value) timer = setTimeout(() => void save(), 700) }
}
function changed() { clearTimeout(timer); timer = setTimeout(() => void save(), 700) }
async function select(entry?: Entry) {
  if (saving.value || !(await save())) return
  selected.value = entry; draft.value = saved.value = entry?.text ?? ''
}
onBeforeRouteLeave(async () => !saving.value && await save())
function beforeUnload(event: BeforeUnloadEvent) { if (dirty.value || saving.value) { event.preventDefault(); event.returnValue = '' } }
window.addEventListener('beforeunload', beforeUnload)
onBeforeUnmount(() => { clearTimeout(timer); window.removeEventListener('beforeunload', beforeUnload) })
void load()
</script>

<template>
  <section>
    <PageHeader title="我的筆記" description="課程筆記和討論題的回答都在這裡，只有你看得到。" illustration="/images/a06-header-notes.webp" />
    <FormError v-if="error" :message="error" />
    <p v-if="loading" role="status">正在載入筆記…</p>
    <div v-else-if="!entries.length && !error" class="base-card"><h2>還沒有筆記</h2><p>在課程的討論與筆記寫下想法，儲存後就會出現在這裡。</p><RouterLink class="btn btn-ghost" to="/lessons">前往課程清單</RouterLink></div>
    <BaseButton v-if="!loading && error && !entries.length" @click="load">重新載入筆記</BaseButton>
    <div v-if="entries.length" class="notes-layout" :class="{ editing: selected }">
      <div class="notes-list">
        <SearchBar v-model="search" label="搜尋筆記" placeholder="搜尋筆記、課名或題目…" />
        <p class="muted note-count" role="status">{{ filtered.length }} 則筆記與回答</p>
        <p v-if="!filtered.length">沒有符合搜尋的筆記。</p>
        <button v-for="entry in filtered" :key="`${entry.lessonId}-${entry.questionId}`" class="note-entry" :aria-current="selected === entry ? 'true' : undefined" :disabled="saving" @click="select(entry)">
          <span class="muted">{{ entry.lessonTitle }} · {{ new Date(entry.updatedAt).toLocaleDateString('zh-TW') }}</span>
          <strong>{{ entry.prompt }}</strong><span class="excerpt">{{ entry.text }}</span>
        </button>
      </div>
      <section v-if="selected" class="base-card editor" aria-label="編輯筆記">
        <BaseButton class="back-list" variant="secondary" :disabled="saving" @click="select()">返回筆記清單</BaseButton>
        <p class="muted">{{ selected.questionId === null ? '課程筆記' : '討論題' }} · {{ selected.lessonTitle }}</p>
        <h2>{{ selected.prompt }}</h2>
        <label for="note-draft">{{ selected.questionId === null ? '我的筆記' : '我的回答' }}</label>
        <textarea id="note-draft" v-model="draft" maxlength="10000" rows="12" @input="changed" />
        <div class="editor-foot"><p role="status">{{ saving ? '正在儲存…' : dirty ? '尚未儲存' : `已自動儲存 · ${new Date(selected.updatedAt).toLocaleTimeString('zh-TW')}` }}</p><RouterLink class="btn btn-ghost" :to="`/lessons/${selected.lessonId}`">回到這一課</RouterLink></div>
        <BaseButton v-if="dirty && error" :disabled="saving" @click="save">重試儲存</BaseButton>
        <p class="muted">最多 10,000 字。修改後會自動儲存。</p>
      </section>
      <p v-else class="editor-placeholder">選擇左側筆記，繼續整理你的想法。</p>
    </div>
  </section>
</template>

<style scoped>
.notes-layout { display: grid; grid-template-columns: minmax(16rem, 21rem) minmax(0, 1fr); align-items: start; gap: 1.5rem; }
.notes-list { min-width: 0; }
.note-count { margin-block: 1rem; }
.note-entry { display: grid; gap: .6rem; width: 100%; text-align: left; padding: 1.25rem; margin-bottom: .75rem; background: var(--surface); color: var(--text); border: 1px solid var(--border); border-radius: var(--radius-card); font: inherit; cursor: pointer; overflow-wrap: anywhere; }
.note-entry[aria-current=true] { border-color: var(--primary); background: var(--primary-light); }
.note-entry .muted { font-size: var(--text-caption); }
.excerpt { display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; font-size: var(--text-small); }
.editor { display: grid; gap: 1rem; min-width: 0; position: sticky; top: 1rem; }
.editor h2 { font-size: var(--text-section); overflow-wrap: anywhere; }
textarea { width: 100%; min-height: 20rem; padding: 1rem; border: 1px solid var(--border); border-radius: var(--radius-control); color: var(--text); background: var(--cream); font: inherit; line-height: var(--line-reading); resize: vertical; }
.editor-foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: .75rem; font-size: var(--text-small); }
.back-list { display: none; }
@media (max-width: 60rem) { .notes-layout { grid-template-columns: 1fr; } .notes-layout.editing .notes-list, .editor-placeholder { display: none; } .back-list { display: inline-flex; justify-self: start; } .editor { position: static; } }
</style>
