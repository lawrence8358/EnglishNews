<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { ApiError, fetchFlashcardReview, reviewFlashcard, type Flashcard, type FlashcardReview } from '../api'
import { formatDueDay } from '../format'
import FormError from './FormError.vue'

// 四段評分與間隔預告均由伺服器計算。再一次的卡排到這一輪最後。
// 保留舊鍵盤操作 1 再一次、2 記得，新增 3 有點難、4 很簡單；Enter／空白鍵操作焦點按鈕。
type Phase = 'front' | 'back' | 'answered'
type Answered = { remembered: boolean; dueToday: boolean; dueAt: string; intervalDays: number }

const loading = ref(true)
const loadError = ref('')
const review = ref<FlashcardReview | null>(null)
const queue = ref<Flashcard[]>([])
const phase = ref<Phase>('front')
const answered = ref<Answered | null>(null)
const submitting = ref(false)
const submitError = ref('')
const reviewedCount = ref(0)
const rememberedCount = ref(0)
const cardRegion = ref<HTMLElement>()
const flipButton = ref<HTMLButtonElement>()
const nextButton = ref<HTMLButtonElement>()
let controller: AbortController | undefined

const current = computed(() => queue.value[0])
const finished = computed(() => review.value !== null && queue.value.length === 0)
const ratings = [{ id: 'again', label: '再一次' }, { id: 'hard', label: '有點難' }, { id: 'good', label: '記得' }, { id: 'easy', label: '很簡單' }]
const progress = computed(() => Math.round(100 * reviewedCount.value / Math.max(1, reviewedCount.value + queue.value.length - (phase.value === 'answered' ? 1 : 0))))
function interval(rating: string) { const days = current.value && review.value?.intervals?.[current.value.id]?.[rating]; return days ? `${days} 天` : '今天再練' }

async function load() {
  controller?.abort()
  const request = new AbortController()
  controller = request
  loading.value = true
  loadError.value = ''
  try {
    const data = await fetchFlashcardReview(request.signal)
    if (request.signal.aborted) return
    review.value = data
    queue.value = [...data.cards]
    phase.value = 'front'
    answered.value = null
    reviewedCount.value = 0
    rememberedCount.value = 0
  } catch (error) {
    if (request.signal.aborted) return
    loadError.value = error instanceof ApiError ? error.message : '連線中斷，暫時讀不到單字卡。'
  } finally {
    if (!request.signal.aborted) loading.value = false
  }
}

/** 一輪結束後重新問伺服器，才有最新的下次到期時間。 */
async function refresh() {
  try {
    review.value = await fetchFlashcardReview()
  } catch {
    // 讀不到就沿用舊資料：完成畫面照常顯示，只是少了下次到期時間
  }
}

async function flip() {
  if (phase.value !== 'front') return
  phase.value = 'back'
  await nextTick()
  cardRegion.value?.focus()
}

async function answer(rating: string) {
  const remembered = rating !== 'again'
  const card = current.value
  if (phase.value !== 'back' || !card || submitting.value) return
  submitting.value = true
  submitError.value = ''
  try {
    const result = await reviewFlashcard(card.id, rating)
    const refreshed = await fetchFlashcardReview().catch(() => null)
    if (refreshed && review.value) review.value.intervals = refreshed.intervals
    reviewedCount.value++
    if (remembered) rememberedCount.value++
    answered.value = { remembered, dueToday: result.dueToday, dueAt: result.card.dueAt, intervalDays: result.card.intervalDays }
    // 今天還要再出現的卡（不記得）排到這一輪的最後；換成伺服器最新的排程資料
    queue.value[0] = result.card
    phase.value = 'answered'
    await nextTick()
    nextButton.value?.focus()
  } catch (error) {
    submitError.value = error instanceof ApiError ? error.message : '儲存失敗，請再按一次。'
  } finally {
    submitting.value = false
  }
}

async function next() {
  if (phase.value !== 'answered') return
  const [done, ...rest] = queue.value
  queue.value = answered.value?.dueToday ? [...rest, done] : rest
  answered.value = null
  phase.value = 'front'
  if (queue.value.length === 0) {
    await refresh()
    return
  }
  await nextTick()
  flipButton.value?.focus()
}

function onKey(event: KeyboardEvent) {
  if (event.ctrlKey || event.metaKey || event.altKey || event.isComposing) return
  if (cardRegion.value && !cardRegion.value.getClientRects().length) return
  const target = event.target as HTMLElement | null
  if (target && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))) return
  if (phase.value === 'back' && event.key === '1') { event.preventDefault(); void answer('again') }
  else if (phase.value === 'back' && event.key === '2') { event.preventDefault(); void answer('good') }
  else if (phase.value === 'back' && event.key === '3') { event.preventDefault(); void answer('hard') }
  else if (phase.value === 'back' && event.key === '4') { event.preventDefault(); void answer('easy') }
}

onMounted(() => { window.addEventListener('keydown', onKey); void load() })
onBeforeUnmount(() => { window.removeEventListener('keydown', onKey); controller?.abort() })
</script>

<template>
  <section class="flashcards" aria-labelledby="flashcards-title" :aria-busy="loading">
    <h2 id="flashcards-title">單字卡複習</h2>

    <p v-if="loading" class="muted" role="status">正在載入今天的單字卡…</p>
    <div v-else-if="loadError" class="notice" role="alert">
      <p>{{ loadError }}</p>
      <button class="btn" type="button" @click="load">重新載入</button>
    </div>

    <template v-else-if="review">
      <dl class="flash-stats">
        <div><dt>今天到期</dt><dd>{{ review.dueCount }}<small> 張</small></dd></div>
        <div><dt>我的單字卡</dt><dd>{{ review.totalCount }}<small> 張</small></dd></div>
      </dl>

      <!-- 還沒有任何單字卡 -->
      <div v-if="review.totalCount === 0" class="empty">
        <h3>還沒有單字卡</h3>
        <p>在課文閱讀頁點重點單字，按「加入單字卡」，就會出現在這裡等你複習。</p>
        <RouterLink class="btn btn-ghost" to="/lessons">到課程清單挑一課</RouterLink>
      </div>

      <!-- 今天沒有（或已經複習完）到期的卡 -->
      <div v-else-if="finished" class="empty finished" role="status">
        <h3>{{ reviewedCount > 0 ? '今天的單字卡複習完了' : '今天沒有要複習的單字卡' }}</h3>
        <p v-if="reviewedCount > 0">這一輪複習 {{ reviewedCount }} 次，記得 {{ rememberedCount }} 次。</p>
        <p v-if="review.nextDueAt">下次複習：<b>{{ formatDueDay(review.nextDueAt) }}</b>。</p>
      </div>

      <!-- 複習中 -->
      <div v-else-if="current" class="session">
        <p class="remaining" role="status">這一輪還剩 {{ queue.length }} 張</p>
        <progress :value="progress" max="100" aria-label="單字卡複習進度">{{ progress }}%</progress>
        <article ref="cardRegion" class="flash" :class="{ turned: phase !== 'front' }" tabindex="-1" aria-live="polite" aria-label="單字卡">
          <b class="flash-word" lang="en">{{ current.word }}</b>
          <template v-if="phase === 'front'">
            <p class="muted">先想一想意思，再翻面看答案。</p>
          </template>
          <dl v-else class="flash-back">
            <div>
              <dt>意思／解釋</dt>
              <dd v-if="current.definition" lang="en">{{ current.definition }}</dd>
              <dd v-else class="muted">原站沒有提供解釋。</dd>
            </div>
            <div v-if="current.example">
              <dt>本課例句</dt>
              <dd lang="en">{{ current.example }}</dd>
            </div>
          </dl>
        </article>

        <div v-if="phase === 'front'" class="actions">
          <button ref="flipButton" class="btn" type="button" @click="flip">翻面看答案<span class="key">空白鍵</span></button>
        </div>
        <div v-else-if="phase === 'back'" class="actions" role="group" aria-label="你記得這個字嗎？">
          <button v-for="rating in ratings" :key="rating.id" class="btn rating" :class="{ 'btn-ghost': rating.id !== 'good', again: rating.id === 'again' }" type="button" :disabled="submitting" @click="answer(rating.id)">{{ rating.label }}<small>{{ interval(rating.id) }}</small></button>
        </div>
        <template v-else-if="answered">
          <p class="answered" role="status">
            <template v-if="answered.dueToday">已標記為不記得，今天這一輪稍後會再出現一次。</template>
            <template v-else>記得。下次複習：<b>{{ formatDueDay(answered.dueAt) }}</b>（間隔 {{ answered.intervalDays }} 天）。</template>
          </p>
          <div class="actions"><button ref="nextButton" class="btn" type="button" @click="next">{{ queue.length > 1 || answered.dueToday ? '下一張' : '完成這一輪' }}</button></div>
        </template>
        <FormError v-if="submitError" :message="submitError" />
        <p class="hint">用間隔重複排程：記得的字隔越久才再出現，不記得的字今天會再看一次。</p>
      </div>
    </template>
  </section>
</template>

<style scoped>
.flashcards { min-width: 0; }
.flash-stats { display: flex; flex-wrap: wrap; gap: 0.75rem 2.5rem; margin: 1rem 0 0; padding-block: 0.875rem; }
.flash-stats div { display: grid; }
.flash-stats dt { color: var(--mute); font-size: 0.8125rem; }
.flash-stats dd { margin: 0; font-size: 1.75rem; font-weight: 800; line-height: 1.2; font-variant-numeric: tabular-nums; }
.flash-stats small { font-size: 0.875rem; font-weight: 400; color: var(--mute); }
.empty { margin-top: 1rem; }
.empty h3 { margin: 0; font-size: 1.125rem; }
.empty .btn { justify-self: start; }
.session { display: grid; gap: 1rem; margin-top: 1rem; }
.remaining { color: var(--mute); font-size: 0.875rem; }
.flash { display: grid; align-content: center; text-align: center; gap: 1rem; min-height: 23rem; padding: 1.5rem; border-radius: var(--radius-card); box-shadow: var(--shadow); background: var(--surface); }
.flash:focus-visible { outline: 3px solid var(--red); outline-offset: 2px; }
.flash.turned { animation: card-turn .3s ease-out; }
@keyframes card-turn { from { transform: perspective(900px) rotateY(-12deg); opacity: .6; } to { transform: perspective(900px) rotateY(0); opacity: 1; } }
@media (prefers-reduced-motion: reduce) { .flash.turned { animation: none; } }
.flash-word { font-size: 2.125rem; font-weight: 800; line-height: 1.2; overflow-wrap: anywhere; }
.flash-back { display: grid; gap: 0.875rem; margin: 0; }
.flash-back dt { color: var(--mute); font-size: 0.8125rem; }
.flash-back dd { margin: 0; overflow-wrap: anywhere; }
.actions { display: flex; flex-wrap: wrap; gap: 0.75rem; }
.actions .rating { display: grid; flex: 1; gap: .25rem; padding: .75rem .4rem; }
.rating small { font-weight: 400; }
.rating.again { color: var(--warm-ink); background: var(--warm-accent-light); border-color: var(--warm-accent); }
progress { width: 100%; height: .5rem; accent-color: var(--primary-button); }
progress::-webkit-progress-bar { background: var(--border); border-radius: var(--radius-pill); }
progress::-webkit-progress-value { background: var(--primary-button); border-radius: var(--radius-pill); }
.actions .btn { display: inline-flex; align-items: center; gap: 0.625rem; }
.actions:has(.rating) { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: .5rem; }
.actions .btn.rating { display: grid; min-width: 0; font-size: var(--text-small); white-space: nowrap; gap: .25rem; }
.rating small { font-size: .75rem; }
.key { padding: 0 0.4rem; border: 1px solid currentColor; font-size: 0.75rem; font-weight: 600; line-height: 1.4; }
.answered b { white-space: nowrap; }
@media (max-width: 580px) {
  .flashcards h2 { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
  .flash { padding: 1.25rem 1rem; min-height: 16rem; }
  .flash-stats { padding-block: .25rem; margin-top: 0; }
  .flash-stats dd { font-size: 1.25rem; }
  .session { gap: .75rem; }
  .actions .btn { flex: 1 1 6rem; justify-content: center; }
  .key { display: none; }
}
</style>
