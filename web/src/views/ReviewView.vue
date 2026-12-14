<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { completeMistakeReview, fetchMistakePractice, fetchMistakeSettings, listMistakes, saveMistakeSettings, submitMistakePractice, type Exercise, type Mistake, type MistakePracticeResult } from '../api'
import FlashcardReview from '../components/FlashcardReview.vue'
import FormError from '../components/FormError.vue'
import FilterPill from '../components/FilterPill.vue'

// Operate：沿用報紙式版面與既有表單，列表、作答、結果逐步呈現。
const names: Record<string, string> = {
  'verb-tense': '動詞時態填空', articles: '冠詞', prepositions: '介系詞', jumble: '重組句子',
  'word-pairs': '二選一', 'paragraph-choice-a': '段落選詞填空（一）', 'paragraph-choice-b': '段落選詞填空（二）',
  dictation: '聽寫', spelling: '聽音拼字', 'no-letters': '去掉字母還原', 'discussion-questions': '重組問句',
  'vocabulary-match': '單字配對', 'synonym-match': '同義字配對', 'phrase-match': '片語配對',
  'true-false': '是非題', 'reading-quiz': '閱讀測驗', 'listening-choice': '聽力選擇題', 'listening-gap': '聽力填空',
}
const mobilePane = ref('cards')
const visibleCount = ref(5)
const mistakes = ref<Mistake[]>([])
const lesson = ref('')
const kind = ref('')
const threshold = ref(2)
const savedThreshold = ref(2)
const loading = ref(true)
const busy = ref(false)
const error = ref('')
const notice = ref('')
const queue = ref<Mistake[]>([])
const reviewTokens = ref<string[]>([])
const index = ref(0)
const exercise = ref<Exercise>()
const answer = ref('')
const result = ref<MistakePracticeResult>()
const answerField = ref<HTMLInputElement | HTMLSelectElement>()
const feedback = ref<HTMLElement>()
const heading = ref<HTMLElement>()
const controller = new AbortController()
onBeforeUnmount(() => controller.abort())
const lessons = computed(() => [...new Map(mistakes.value.map(m => [m.lessonId, m.lessonTitle])).entries()])
const kinds = computed(() => [...new Set(mistakes.value.map(m => m.kind))])
const filtered = computed(() => mistakes.value.filter(m => (!lesson.value || m.lessonId === Number(lesson.value)) && (!kind.value || m.kind === kind.value)))
const current = computed(() => queue.value[index.value])
const question = computed(() => exercise.value?.questions[0])
const isJumble = computed(() => ['jumble', 'discussion-questions'].includes(exercise.value?.kind ?? ''))
const options = computed(() => {
  if (isJumble.value) return []
  if (question.value?.options.length) return question.value.options
  return exercise.value?.kind.endsWith('-match') ? exercise.value.wordBank : []
})
function fail(e: unknown) { error.value = e instanceof Error ? e.message : '載入失敗，請再試一次。' }
async function load() {
  loading.value = true; error.value = ''
  try {
    const [rows, settings] = await Promise.all([listMistakes(undefined, controller.signal), fetchMistakeSettings()])
    if (controller.signal.aborted) return
    mistakes.value = rows; threshold.value = savedThreshold.value = settings.requiredCorrect
    if (lesson.value && !rows.some(m => m.lessonId === Number(lesson.value))) lesson.value = ''
    if (kind.value && !rows.some(m => m.kind === kind.value)) kind.value = ''
  } catch (e) { if (!controller.signal.aborted) fail(e) }
  finally { loading.value = false }
}
async function save() {
  busy.value = true; error.value = ''; notice.value = ''
  try { savedThreshold.value = (await saveMistakeSettings(threshold.value)).requiredCorrect; notice.value = '已儲存你的移出門檻；下次批改時生效。' }
  catch (e) { fail(e) } finally { busy.value = false }
}
async function openQuestion() {
  if (!current.value) return
  busy.value = true; error.value = ''; exercise.value = undefined; result.value = undefined; answer.value = ''
  try { exercise.value = await fetchMistakePractice(current.value.questionId); busy.value = false; await nextTick(); answerField.value?.focus() }
  catch (e) { fail(e) } finally { busy.value = false }
}
async function start(rows = filtered.value) { queue.value = [...rows]; reviewTokens.value = []; index.value = 0; notice.value = ''; await openQuestion() }
async function check() {
  if (!current.value || busy.value || result.value) return
  busy.value = true; error.value = ''
  try {
    const suffix = question.value?.suffix ?? ''
    const response = isJumble.value && suffix && !answer.value.trimEnd().endsWith(suffix) ? answer.value.trimEnd() + suffix : answer.value
    const checked = await submitMistakePractice(current.value.questionId, response)
    result.value = checked
    reviewTokens.value.push(checked.reviewToken)
    const row = mistakes.value.find(m => m.questionId === current.value?.questionId)
    if (checked.removed) mistakes.value = mistakes.value.filter(m => m.questionId !== current.value?.questionId)
    else if (row) row.consecutiveCorrect = checked.consecutiveCorrect
    await nextTick(); feedback.value?.focus()
  } catch (e) { fail(e) } finally { busy.value = false }
}
async function finish() {
  if (busy.value) return
  busy.value = true; error.value = ''
  try {
    await completeMistakeReview(reviewTokens.value)
    queue.value = []; reviewTokens.value = []; exercise.value = undefined; result.value = undefined
    await load()
    notice.value = mistakes.value.length ? '本輪複習完成。未達門檻的題目仍留在錯題本，可以再練一輪。' : '本輪複習完成，所有錯題都已練熟！'
    await nextTick(); heading.value?.focus()
  } catch (e) { fail(e) } finally { busy.value = false }
}
async function next() { if (index.value + 1 >= queue.value.length) await finish(); else { index.value++; await openQuestion() } }
async function leave() { queue.value = []; reviewTokens.value = []; exercise.value = undefined; result.value = undefined; await load() }
void load()
</script>

<template>
  <section class="review-page">
    <header class="page-header"><div><h1 ref="heading" tabindex="-1">錯題與單字卡</h1><p class="lede">複習今天到期的單字卡，把做錯的題目再練熟。</p></div><img src="/images/a04-header-review.webp" alt="" width="132" height="100" /></header>
    <FormError v-if="error" :message="error" />
    <p v-if="notice" class="notice" role="status">{{ notice }}</p>
    <section v-if="queue.length" aria-label="錯題本">
      <div class="review-toolbar">
        <h2>只練錯題</h2><span>第 {{ index + 1 }} / {{ queue.length }} 題</span>
        <button class="btn btn-ghost" :disabled="busy" @click="leave">返回錯題本</button>
      </div>
      <p v-if="busy && !exercise" role="status">正在載入題目…</p>
      <article v-if="current && question && exercise" class="review-practice">
        <p class="muted">{{ current.lessonTitle }} · {{ names[current.kind] ?? current.kind }} · 第 {{ current.position + 1 }} 題</p>
        <p class="review-prompt" lang="en">{{ question.prompt }}<span v-if="question.hint"> ({{ question.hint }})</span></p>
        <audio v-if="question.audioUrl || exercise.audioUrl" controls preload="metadata" :src="question.audioUrl ?? exercise.audioUrl ?? undefined" aria-label="本題音檔" />
        <p v-if="isJumble" class="hint" lang="en">可用字詞：{{ question.options.join(' / ') }}</p>
        <form class="review-answer" @submit.prevent="check">
          <label for="review-answer">{{ isJumble ? '排出完整句子' : '你的答案' }}</label>
          <select v-if="options.length" id="review-answer" ref="answerField" v-model="answer" class="input" :disabled="busy || !!result">
            <option value="">選擇答案</option><option v-for="(option, n) in options" :key="n" :value="option">{{ option }}</option>
          </select>
          <input v-else id="review-answer" ref="answerField" v-model="answer" class="input" :readonly="!!result" :disabled="busy" maxlength="600" autocomplete="off" autocapitalize="off" spellcheck="false" />
          <p v-if="question.after || question.suffix" lang="en">{{ question.after }}{{ question.suffix }}</p>
          <button v-if="!result" class="btn" :disabled="busy || !exercise.hasAnswers" type="submit">{{ busy ? '批改中…' : '對答案' }}</button>
          <p v-if="!exercise.hasAnswers" class="notice">此題沒有答案，暫時不能對答案。</p>
        </form>
        <div v-if="result" ref="feedback" class="notice" role="status" tabindex="-1">
          <p v-if="result.result.correct">答對了！連續答對 {{ result.consecutiveCorrect }} / {{ result.requiredCorrect }} 次。{{ result.removed ? '已移出錯題本。' : '再接再厲，下輪繼續。' }}</p>
          <template v-else><p>這次答錯，連續答對次數已歸零。</p><p>正確答案：<span lang="en">{{ result.result.answers.join(' / ') }}</span></p></template>
        </div>
        <button v-if="result" class="btn" :disabled="busy" @click="next">{{ busy ? '儲存中…' : index + 1 < queue.length ? '下一題' : '完成本輪' }}</button>
        <button v-else-if="error || (exercise && !exercise.hasAnswers)" class="btn btn-ghost" :disabled="busy" @click="next">略過這題</button>
      </article>
      <button v-else-if="error" class="btn btn-ghost" :disabled="busy" @click="openQuestion">重新載入題目</button>
    </section>
    <template v-else>
      <div class="review-tabs"><FilterPill :selected="mobilePane === 'cards'" @click="mobilePane = 'cards'">單字卡</FilterPill><FilterPill :selected="mobilePane === 'mistakes'" @click="mobilePane = 'mistakes'">錯題本 {{ mistakes.length }}</FilterPill></div>
      <div class="review-layout" :data-pane="mobilePane">
      <FlashcardReview class="cards-pane" />
      <section class="mistakes-pane" aria-label="錯題本">

      <div class="review-toolbar">
        <h2>錯題本</h2>
        <button class="btn" :disabled="loading || !!error || !filtered.length" @click="start()">只練錯題</button>
      </div>
      <div class="review-filters">
        <label>課程<select v-model="lesson" class="input" :disabled="loading"><option value="">全部課程</option><option v-for="[id, title] in lessons" :key="id" :value="String(id)">{{ title }}</option></select></label>
        <label>題型<select v-model="kind" class="input" :disabled="loading"><option value="">全部題型</option><option v-for="k in kinds" :key="k" :value="k">{{ names[k] ?? k }}</option></select></label>
      </div>
      <details class="threshold"><summary>錯題移出設定</summary>
      <form class="review-settings" @submit.prevent="save">
        <label for="review-threshold">連續答對幾次後移出錯題本</label>
        <input id="review-threshold" v-model.number="threshold" class="input" type="number" min="1" max="10" required :disabled="loading || busy" />
        <button class="btn btn-ghost" :disabled="loading || busy || threshold === savedThreshold">{{ busy ? '儲存中…' : '儲存門檻' }}</button>
        <p class="hint">預設 2 次；答錯會歸零。每輪每題練一次，達門檻後才會移出。</p>
      </form>
      </details>
      <p v-if="loading" role="status">正在載入錯題…</p>
      <div v-else-if="error" class="notice"><button class="btn btn-ghost" @click="load">重新載入</button></div>
      <template v-else>
        <p class="list-status muted" role="status">共 {{ filtered.length }} 題待複習</p>
        <div v-if="!mistakes.length" class="notice"><h2>目前沒有錯題</h2><p>練習中答錯的題目會自動收在這裡。</p><RouterLink to="/lessons">前往課程清單</RouterLink></div>
        <div v-else-if="!filtered.length" class="notice"><p>沒有符合篩選的錯題。</p><button class="btn btn-ghost" @click="lesson = ''; kind = ''">清除篩選</button></div>
        <ul v-else class="review-rows">
          <li v-for="m in filtered.slice(0, visibleCount)" :key="m.questionId">
            <RouterLink :to="`/lessons/${m.lessonId}`">{{ m.lessonTitle }}</RouterLink>
            <p class="muted">{{ names[m.kind] ?? m.kind }} · 第 {{ m.position + 1 }} 題 · 連續答對 {{ m.consecutiveCorrect }} / {{ savedThreshold }} 次</p>
            <p class="review-prompt" lang="en">{{ m.prompt }} <span v-if="m.hint">({{ m.hint }})</span></p>
            <div class="mistake-answers"><p>上次錯答：<s lang="en">{{ m.lastResponse || '未作答' }}</s></p><p>正確答案：<strong lang="en">{{ m.answers.join(' / ') }}</strong></p></div>
            <button class="btn btn-ghost" @click="start([m])">再練一次</button>
          </li>
        </ul>
        <button v-if="filtered.length > visibleCount" class="btn btn-ghost" @click="visibleCount += 5">顯示更多錯題（還有 {{ filtered.length - visibleCount }} 題）</button>
      </template>
      </section>
      </div>
    </template>
  </section>
</template>

<style scoped>
.review-page { max-width: 76rem; }
.review-layout { display: grid; grid-template-columns: minmax(0, 1fr) minmax(18rem, .8fr); align-items: start; gap: 1.75rem; }
.review-layout > * { min-width: 0; }
.review-tabs { display: none; }
.threshold { margin-bottom: 1rem; }
.mistake-answers { display: flex; flex-wrap: wrap; gap: .5rem 1rem; margin-bottom: .75rem; font-size: var(--text-small); }
.mistake-answers s { color: var(--warm-ink); }
.mistake-answers strong { color: var(--primary-ink); }
.review-page .notice { border-color: var(--line); }
.review-toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 1rem; margin-block: 1.5rem 1rem; }
.review-toolbar h2 { margin-right: auto; }
.mistakes-pane > .review-toolbar { margin-top: 0; }
.review-settings { display: flex; flex-wrap: wrap; align-items: center; gap: .75rem; padding-block: 1rem; }
.review-settings input { width: 5rem; }
.review-settings .hint { flex-basis: 100%; }
.review-filters { display: grid; grid-template-columns: minmax(0, 2fr) minmax(0, 1fr); gap: 1rem; }
.review-filters label { display: grid; gap: .25rem; }
.review-rows { list-style: none; margin: 0; padding: 0; }
.review-rows li { padding: 1.25rem; margin-bottom: 1rem; border-radius: var(--radius-card); box-shadow: var(--shadow); background: var(--surface); }
.review-prompt { white-space: pre-line; overflow-wrap: anywhere; margin-block: .75rem; }
.review-answer { display: grid; gap: .75rem; max-width: 42rem; margin-block: 1rem; }
.review-answer .btn { justify-self: start; }
.review-practice audio { display: block; width: 100%; max-width: 32rem; }
.review-practice > .btn { margin-top: 1rem; }
summary { cursor: pointer; min-height: 2.75rem; padding-block: .5rem; }
@media (max-width: 60rem) { .review-layout { grid-template-columns: 1fr; } .review-tabs { display: flex; gap: .75rem; margin-bottom: 1.25rem; } .review-layout[data-pane=cards] .mistakes-pane, .review-layout[data-pane=mistakes] .cards-pane { display: none; } }
@media (max-width: 40rem) { .review-filters { grid-template-columns: 1fr; } }
</style>
