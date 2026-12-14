<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import { ApiError, fetchLessonVocabulary, type LessonVocabulary } from '../api'

/**
 * 單字分頁的單字卡：正面是單字，點一下翻面看本課例句與英文釋義（沿用單字卡複習的翻面樣式）。
 * 釋義會透露單字配對的答案，所以要先做完單字配對並對答案（reviewAvailable）才顯示。
 */
const props = defineProps<{ lessonId: number; reviewAvailable: boolean }>()
/** 翻到背面的卡（單字）。 */
const flipped = ref<Set<string>>(new Set())
type State = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'ready'; data: LessonVocabulary }
const state = ref<State>({ kind: 'loading' })
let controller: AbortController | undefined

watch(() => [props.lessonId, props.reviewAvailable], () => { flipped.value = new Set() })

async function load() {
  controller?.abort()
  const request = new AbortController()
  controller = request
  state.value = { kind: 'loading' }
  try {
    const data = await fetchLessonVocabulary(props.lessonId, request.signal)
    if (request.signal.aborted) return
    state.value = { kind: 'ready', data }
  } catch (error) {
    if (request.signal.aborted) return
    state.value = { kind: 'error', message: error instanceof ApiError ? error.message : '連線中斷，暫時讀不到單字表。' }
  }
}
watch(() => props.lessonId, load, { immediate: true })
onBeforeUnmount(() => controller?.abort())

function flip(word: string) {
  const next = new Set(flipped.value)
  if (next.has(word)) next.delete(word)
  else next.add(word)
  flipped.value = next
}

const allFlipped = (entries: LessonVocabulary['entries']) => entries.length > 0 && entries.every((e) => flipped.value.has(e.word))

function flipAll(entries: LessonVocabulary['entries']) {
  flipped.value = allFlipped(entries) ? new Set() : new Set(entries.map((e) => e.word))
}
</script>

<template>
  <section class="vocabulary" :aria-busy="state.kind === 'loading'" aria-labelledby="vocabulary-title">
    <div class="vocabulary-head">
      <div>
        <h2 id="vocabulary-title">本課單字卡</h2>
        <p class="intro">取自主課程頁，各難度共用。點卡片翻面看本課例句與原站的英文釋義。</p>
      </div>
      <button
        v-if="state.kind === 'ready' && state.data.entries.length"
        class="btn btn-ghost"
        type="button"
        :aria-pressed="allFlipped(state.data.entries)"
        @click="flipAll(state.data.entries)"
      >{{ allFlipped(state.data.entries) ? '全部蓋回' : '全部翻面' }}</button>
    </div>

    <p v-if="state.kind === 'loading'" role="status">正在載入單字表…</p>
    <div v-else-if="state.kind === 'error'" class="vocabulary-notice" role="alert">
      <p>{{ state.message }}</p>
      <button class="btn" type="button" @click="load">重新載入單字表</button>
    </div>
    <template v-else>
      <div v-if="state.data.status === 'Pending'" class="empty" role="status">
        <h3>單字還沒有下載</h3>
        <p>下次同步時會整理這一課的單字。</p>
      </div>
      <div v-else-if="state.data.status === 'Missing'" class="empty" role="status">
        <h3>這一課尚無單字資料</h3>
        <p>原站主課程頁沒有提供單字表。可以切回「閱讀與聽力」複習課文。</p>
      </div>
      <div v-if="state.data.status === 'Failed'" class="vocabulary-notice" role="status">
        <h3>單字資料尚未完整</h3>
        <p>仍可複習已取得的單字與例句，缺少的解釋會在下次同步時重試。</p>
        <details><summary>查看原因</summary><p>{{ state.data.error }}</p></details>
      </div>
      <p v-if="state.data.entries.length && !reviewAvailable" class="locked" role="status">先完成下方的單字配對並對答案，卡片背面才會顯示釋義。</p>

      <ul v-if="state.data.entries.length" class="cards" :aria-label="`本課 ${state.data.entries.length} 張單字卡`">
        <li v-for="entry in state.data.entries" :key="entry.word">
          <button
            class="flash"
            :class="{ 'is-flipped': flipped.has(entry.word) }"
            type="button"
            :aria-pressed="flipped.has(entry.word)"
            @click="flip(entry.word)"
          >
            <span class="face front" :aria-hidden="flipped.has(entry.word)">
              <span class="word" lang="en">{{ entry.word }}</span>
              <span class="tap">點一下翻面</span>
            </span>
            <span class="face back" :aria-hidden="!flipped.has(entry.word)">
              <span class="word" lang="en">{{ entry.word }}</span>
              <span v-if="!reviewAvailable" class="def is-locked">做完單字配對後顯示釋義</span>
              <span v-else-if="entry.definition" class="def" lang="en">{{ entry.definition }}</span>
              <span v-else class="def is-locked">尚未取得原站解釋。</span>
              <span v-if="entry.example" class="ex" lang="en">{{ entry.example }}</span>
              <span v-else class="ex is-missing">主課文沒有找到對應例句。</span>
            </span>
          </button>
        </li>
      </ul>
    </template>
  </section>
</template>

<style scoped>
.vocabulary-head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 12px 16px; margin-bottom: 16px; }
.vocabulary h2 { margin: 0; font-size: var(--text-section); color: var(--text); }
.intro { margin-top: 4px; font-size: var(--text-small); color: var(--muted); max-width: 52ch; }
.locked { margin: 0 0 16px; padding: 10px 14px; border-radius: var(--radius-control); background: var(--warm-accent-light); color: var(--warm-ink); font-size: var(--text-small); }
.cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 15rem), 1fr)); gap: 14px; margin: 0; padding: 0; list-style: none; }
.cards li { display: grid; }

/* 翻面：兩面疊在同一格，卡片高度取兩面較高的那面 */
.flash { display: grid; width: 100%; min-height: 11rem; padding: 0; border: 0; background: none; color: inherit; font: inherit; text-align: left; cursor: pointer; perspective: 1200px; }
.face { grid-area: 1 / 1; display: flex; flex-direction: column; gap: 8px; padding: 20px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--surface); box-shadow: var(--shadow); backface-visibility: hidden; transition: transform 450ms cubic-bezier(0.2, 0.8, 0.2, 1); }
.front { align-items: center; justify-content: center; text-align: center; background: linear-gradient(160deg, var(--surface) 55%, var(--warm-accent-light)); }
.back { transform: rotateY(180deg); }
.flash.is-flipped .front { transform: rotateY(-180deg); }
.flash.is-flipped .back { transform: rotateY(0); }
.front .word { font-size: 1.75rem; font-weight: 700; color: var(--text); overflow-wrap: anywhere; }
.tap { font-size: var(--text-caption); color: var(--muted); }
.back .word { font-size: 1.125rem; font-weight: 700; color: var(--primary-ink); }
.def { font-size: 15px; line-height: 1.6; color: var(--text); overflow-wrap: anywhere; }
.def.is-locked { color: var(--muted); font-size: var(--text-small); }
.ex { padding: 8px 12px; border-radius: var(--radius-control); background: var(--warm-accent-light); color: var(--text); font-size: 14.5px; font-style: italic; line-height: 1.6; overflow-wrap: anywhere; }
.ex.is-missing { font-style: normal; color: var(--muted); background: none; padding: 0; }
.flash:focus-visible { outline: none; }
.flash:focus-visible .face { outline: 2px solid var(--primary-ink); outline-offset: 2px; }
@media (hover: hover) { .flash:hover .face { border-color: var(--primary); } }
@media (prefers-reduced-motion: reduce) {
  .face { transition: none; }
}

.vocabulary-notice { display: grid; gap: 8px; justify-items: start; padding: 1rem; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--surface); margin-bottom: 1.5rem; overflow-wrap: anywhere; }
.vocabulary-notice h3 { margin: 0; font-size: 1rem; }
.vocabulary-notice summary { min-height: 2.75rem; display: flex; align-items: center; cursor: pointer; text-decoration: underline; text-underline-offset: 0.2em; }
</style>
