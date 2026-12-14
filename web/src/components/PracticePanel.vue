<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import {
  ApiError,
  fetchLessonExercises,
  fetchMyLessonAttempts,
  submitAttempt,
  type Attempt,
  type Exercise,
  type LessonExercises,
  type MainPageExerciseKind,
  type QuestionResult,
} from '../api'

/**
 * 主課程頁上的練習（單字、聽力、閱讀分頁共用）：配對題、選擇題／是非題、聽力填空。
 * 走練習題主幹：題目不含答案，按「對答案」後由伺服器批改，答錯的題目自動加入目前成員的錯題。
 */
export type PracticeKind = { kind: MainPageExerciseKind; label: string; how: string }

const props = defineProps<{
  lessonId: number
  /** 區塊標題，例如「單字練習」。 */
  title: string
  /** 這個區塊的練習種類（依畫面上的排列順序）。 */
  kinds: readonly PracticeKind[]
  /** 元素 id 的前綴，同一頁有多個區塊時不重複。 */
  idPrefix: string
}>()
const emit = defineEmits<{ 'vocabulary-review': [available: boolean] }>()

type State =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'ready'; data: LessonExercises }
const state = ref<State>({ kind: 'loading' })
let controller: AbortController | undefined

const responses = ref<Record<number, string[]>>({})
const attempts = ref<Record<number, Attempt | undefined>>({})
const selectedKind = ref<MainPageExerciseKind>(props.kinds[0].kind)
const submitting = ref(false)
const submitError = ref<string | null>(null)
/** 「只改錯的」或「全部重做」：解開作答，可以再對一次答案。 */
const revising = ref(false)

async function load() {
  controller?.abort()
  const request = new AbortController()
  controller = request
  state.value = { kind: 'loading' }
  try {
    const [data, mine] = await Promise.all([
      fetchLessonExercises(props.lessonId, request.signal),
      fetchMyLessonAttempts(props.lessonId, request.signal),
    ])
    if (request.signal.aborted) return
    responses.value = Object.fromEntries(data.exercises.map((e) => [e.id, e.questions.map(() => '')]))
    attempts.value = {}
    for (const attempt of mine.attempts) showAttempt(attempt)
    revising.value = false
    state.value = { kind: 'ready', data }
    const first = props.kinds.find((k) => data.exercises.some((e) => e.kind === k.kind))
    if (first && !data.exercises.some((e) => e.kind === selectedKind.value)) selectedKind.value = first.kind
  } catch (error) {
    if (request.signal.aborted) return
    state.value = { kind: 'error', message: error instanceof ApiError ? error.message : '連線中斷，暫時讀不到練習。' }
  }
}

function showAttempt(attempt: Attempt) {
  attempts.value[attempt.exerciseId] = attempt
  responses.value[attempt.exerciseId] = attempt.results.map((r) => r.response)
}

watch(() => props.lessonId, load, { immediate: true })
onBeforeUnmount(() => controller?.abort())

const data = computed(() => (state.value.kind === 'ready' ? state.value.data : null))
const available = computed(() => props.kinds.filter((k) => data.value?.exercises.some((e) => e.kind === k.kind)))
const exercise = computed<Exercise | undefined>(() => data.value?.exercises.find((e) => e.kind === selectedKind.value))
const info = computed(() => props.kinds.find((k) => k.kind === selectedKind.value)!)
const shape = computed(() => {
  const kind = exercise.value?.kind
  if (kind === 'listening-gap') return 'gap'
  if (kind === 'vocabulary-match' || kind === 'synonym-match' || kind === 'phrase-match') return 'match'
  return 'choice'
})
const attempt = computed(() => (exercise.value ? attempts.value[exercise.value.id] : undefined))
/** 已對過答案、還沒按「只改錯的」或「全部重做」：作答鎖住，顯示對錯。 */
const checked = computed(() => !!attempt.value && !revising.value)
// 釋義會透露單字配對的答案；依目前成員載入的作答紀錄開放複習，重做時再次隱藏。
watch(() => {
  if (!data.value) return false
  const matching = data.value.exercises.find((e) => e.kind === 'vocabulary-match')
  return !matching || (!!attempts.value[matching.id] && !(selectedKind.value === 'vocabulary-match' && revising.value))
}, (available) => emit('vocabulary-review', available), { immediate: true })
const answers = computed(() => (exercise.value ? responses.value[exercise.value.id] ?? [] : []))

function resultOf(position: number): QuestionResult | undefined {
  return checked.value ? attempt.value?.results[position] : undefined
}

function stateClass(position: number) {
  const r = resultOf(position)
  return { 'is-right': r?.correct === true, 'is-wrong': r?.correct === false, 'is-none': r?.correct === null }
}

/** 「只改錯的」時答對的題目維持鎖定。 */
function locked(position: number) {
  if (checked.value) return true
  const previous = attempt.value?.results[position]
  return revising.value && previous?.correct === true && answers.value[position] === previous.response
}

const answeredCount = computed(() => answers.value.filter((r) => r.trim()).length)
const wrongCount = computed(() => attempt.value?.results.filter((r) => r.correct === false).length ?? 0)
const noAnswerCount = computed(() => attempt.value?.results.filter((r) => r.correct === null).length ?? 0)
const unit = computed(() => (shape.value === 'gap' ? '格' : '題'))

const submittedText = computed(() => {
  if (!attempt.value) return ''
  const at = new Date(attempt.value.submittedAt)
  return `${at.getMonth() + 1} 月 ${at.getDate()} 日 ${String(at.getHours()).padStart(2, '0')}:${String(at.getMinutes()).padStart(2, '0')}`
})

const letter = (index: number) => String.fromCharCode(97 + index)

/** 配對題：右欄已被選走的選項（在右欄清單上淡化，仍然可以重複選）。 */
const usedOptions = computed(() => new Set(answers.value.filter((r) => r)))

/** 正確答案的顯示：配對題加上右欄字母，方便對照。 */
function answerText(answers: string[]) {
  const bank = exercise.value?.wordBank ?? []
  return answers
    .map((a) => {
      const i = shape.value === 'match' ? bank.indexOf(a) : -1
      return i >= 0 ? `${letter(i)}. ${a}` : a
    })
    .join(' / ')
}

function resultText(result: QuestionResult) {
  if (result.correct === null) return '此題沒有答案'
  if (result.correct) return '答對'
  return `答錯，正確答案：${result.answers.join(' 或 ')}`
}

/** 聽力填空：課文拆成文字與空格交錯的片段。 */
const parts = computed(() => {
  const e = exercise.value
  if (!e || shape.value !== 'gap') return []
  type Part = { type: 'text'; text: string; key: string } | { type: 'break'; key: string } | { type: 'gap'; position: number; key: string }
  const list: Part[] = []
  const pushText = (text: string, key: string) =>
    text.split('\n\n').forEach((piece, i) => {
      if (i > 0) list.push({ type: 'break', key: `${key}b${i}` })
      if (piece) list.push({ type: 'text', text: piece, key: `${key}p${i}` })
    })
  e.questions.forEach((q) => {
    if (q.prompt) pushText(q.prompt, `t${q.position}`)
    list.push({ type: 'gap', position: q.position, key: `g${q.position}` })
  })
  if (e.ending) pushText(e.ending, 'end')
  return list
})

function gapWidth(position: number) {
  const value = answers.value[position] ?? ''
  return `${Math.min(Math.max(value.length + 2, 14), 30)}ch`
}

const root = ref<HTMLElement>()
const checkButton = ref<HTMLButtonElement>()

function focusQuestion(position: number) {
  root.value?.querySelector<HTMLElement>(`[data-position="${position}"]:not([readonly]):not(:disabled)`)?.focus()
}

/** 填空題 Enter 跳到下一格；最後一格按 Enter 移到「對答案」。 */
function onGapEnter(position: number) {
  const next = root.value?.querySelector<HTMLElement>(`[data-position="${position + 1}"]`)
  if (next) next.focus()
  else checkButton.value?.focus()
}

async function check() {
  const e = exercise.value
  if (!e || !e.hasAnswers || submitting.value) return
  submitting.value = true
  submitError.value = null
  try {
    const result = await submitAttempt(e.id, responses.value[e.id])
    showAttempt(result)
    revising.value = false
    await nextTick()
    document.getElementById(`${props.idPrefix}-score`)?.focus()
  } catch (error) {
    submitError.value = error instanceof ApiError ? error.message : '連線中斷，這次的作答沒有送出，請再按一次「對答案」。'
  } finally {
    submitting.value = false
  }
}

async function reviseWrong() {
  const e = exercise.value
  const a = attempt.value
  if (!e || !a) return
  responses.value[e.id] = a.results.map((r) => (r.correct === false ? '' : r.response))
  revising.value = true
  await nextTick()
  const first = a.results.find((r) => r.correct === false)
  if (first) focusQuestion(first.position)
}

async function restart() {
  const e = exercise.value
  if (!e) return
  responses.value[e.id] = e.questions.map(() => '')
  revising.value = true
  await nextTick()
  focusQuestion(0)
}

function selectKind(kind: MainPageExerciseKind) {
  selectedKind.value = kind
  revising.value = false
  submitError.value = null
}
</script>

<template>
  <section ref="root" class="practice" :aria-busy="state.kind === 'loading'" :aria-labelledby="`${idPrefix}-title`">
    <h2 :id="`${idPrefix}-title`" class="practice-title">{{ title }}</h2>

    <div v-if="state.kind === 'loading'" class="skeleton" role="status">
      <span class="visually-hidden">正在載入練習…</span>
      <i></i><i></i><i></i>
    </div>

    <div v-else-if="state.kind === 'error'" class="notice" role="alert">
      <p>{{ state.message }}</p>
      <button class="btn" type="button" @click="load">重新載入練習</button>
    </div>

    <template v-else-if="data">
      <p v-if="data.status === 'Pending'" class="muted" role="status">練習還沒有下載，下次同步時會整理。</p>

      <p v-else-if="available.length === 0" class="muted" role="status">
        <template v-if="data.status === 'Failed'">這一課的練習沒有整理成功，下次同步時會再試一次。</template>
        <template v-else>原站這一課沒有提供這些練習。</template>
      </p>

      <template v-else-if="exercise">
        <div v-if="available.length > 1" class="kinds" role="group" :aria-label="`${title}種類`">
          <button
            v-for="k in available"
            :key="k.kind"
            class="kind"
            type="button"
            :aria-pressed="k.kind === selectedKind"
            @click="selectKind(k.kind)"
          >{{ k.label }}</button>
        </div>
        <h3 v-else class="kind-title">{{ info.label }}</h3>

        <div v-if="!exercise.hasAnswers" class="notice no-answer" role="status">
          <h4>此題沒有答案</h4>
          <p>原站的 PDF 或課文對應不到這個練習的答案，所以不能自動對答案，也不計入進度。仍然可以讀題目、自己試著做做看。</p>
          <details v-if="exercise.answerProblem" class="why"><summary>查看原因</summary><p class="reason">{{ exercise.answerProblem }}</p></details>
        </div>
        <details v-else-if="exercise.answerProblem" class="why partial">
          <summary>有些題目沒有答案</summary>
          <p class="reason">{{ exercise.answerProblem }}</p>
          <p class="reason">這些題目對答案時標示「此題沒有答案」，不算對也不算錯。</p>
        </details>

        <p class="how">
          {{ info.how }}
          <template v-if="!checked">已作答 <span class="num">{{ answeredCount }} / {{ exercise.questions.length }}</span> {{ unit }}。</template>
        </p>

        <!-- 配對題：左欄每一題從右欄選一個 -->
        <form v-if="shape === 'match'" class="match" :class="{ 'is-checked': checked }" @submit.prevent="check">
          <ol class="match-rows">
            <li v-for="q in exercise.questions" :key="q.position" class="match-row" :class="stateClass(q.position)">
              <label :for="`${idPrefix}-q${q.position}`" class="match-prompt">
                <span class="qno num" aria-hidden="true">{{ q.position + 1 }}.</span>
                <span lang="en">{{ q.prompt }}</span>
              </label>
              <select
                :id="`${idPrefix}-q${q.position}`"
                v-model="responses[exercise.id][q.position]"
                class="match-select"
                :class="{ 'is-empty': !answers[q.position] }"
                lang="en"
                :data-position="q.position"
                :disabled="locked(q.position)"
                :aria-describedby="resultOf(q.position) ? `${idPrefix}-r${q.position}` : undefined"
              >
                <option value="" lang="zh-Hant">選一個…</option>
                <option v-for="(o, i) in exercise.wordBank" :key="i" :value="o">{{ letter(i) }}. {{ o }}</option>
              </select>
              <p v-if="resultOf(q.position)" :id="`${idPrefix}-r${q.position}`" class="verdict">
                <template v-if="resultOf(q.position)!.correct === true">
                  <svg class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                  <span>答對</span>
                </template>
                <template v-else-if="resultOf(q.position)!.correct === false">
                  <svg class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                  <span>{{ resultOf(q.position)!.response ? '答錯' : '沒作答' }}，正確答案</span>
                  <span class="fix" lang="en">{{ answerText(resultOf(q.position)!.answers) }}</span>
                </template>
                <span v-else class="none">此題沒有答案</span>
              </p>
            </li>
          </ol>
          <div class="bank-list" aria-hidden="true">
            <p class="bank-label">選項</p>
            <ol lang="en">
              <li v-for="(o, i) in exercise.wordBank" :key="i" :class="{ used: usedOptions.has(o) }">
                <span class="letter">{{ letter(i) }}.</span> {{ o }}
              </li>
            </ol>
          </div>
        </form>

        <!-- 選擇題、是非題：每一題自己的選項 -->
        <form v-else-if="shape === 'choice'" class="choices" :class="{ 'is-checked': checked }" @submit.prevent="check">
          <fieldset v-for="q in exercise.questions" :key="q.position" class="choice" :class="stateClass(q.position)">
            <legend class="choice-prompt">
              <span class="qno num">{{ q.position + 1 }}.</span>
              <span lang="en">{{ q.prompt }}</span>
            </legend>
            <div class="options" lang="en">
              <label
                v-for="(o, i) in q.options"
                :key="i"
                class="option"
                :class="{
                  'is-picked': answers[q.position] === o,
                  'is-answer': !!resultOf(q.position)?.answers.includes(o),
                }"
              >
                <input
                  v-model="responses[exercise.id][q.position]"
                  type="radio"
                  :name="`${idPrefix}-${exercise.id}-${q.position}`"
                  :value="o"
                  :data-position="i === 0 ? q.position : undefined"
                  :disabled="locked(q.position)"
                />
                <span class="option-letter" aria-hidden="true">{{ exercise.kind === 'true-false' ? '' : `${letter(i)}.` }}</span>
                <span>{{ o }}</span>
              </label>
            </div>
            <p v-if="resultOf(q.position)" class="verdict">
              <template v-if="resultOf(q.position)!.correct === true">
                <svg class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                <span>答對</span>
              </template>
              <template v-else-if="resultOf(q.position)!.correct === false">
                <svg class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                <span>{{ resultOf(q.position)!.response ? '答錯' : '沒作答' }}，正確答案</span>
                <span class="fix" lang="en">{{ answerText(resultOf(q.position)!.answers) }}</span>
              </template>
              <span v-else class="none">此題沒有答案</span>
            </p>
          </fieldset>
        </form>

        <!-- 聽力填空：空格嵌在課文裡 -->
        <form v-else class="passage" lang="en" :class="{ 'is-checked': checked }" @submit.prevent="check">
          <template v-for="part in parts" :key="part.key">
            <span v-if="part.type === 'text'" class="text">{{ part.text }}</span>
            <span v-else-if="part.type === 'break'" class="para-break" aria-hidden="true"></span>
            <span v-else class="gap" :class="stateClass(part.position)">
              <input
                v-model="responses[exercise.id][part.position]"
                class="gap-input"
                type="text"
                :data-position="part.position"
                :aria-label="`第 ${part.position + 1} 格`"
                :aria-describedby="resultOf(part.position) ? `${idPrefix}-r${part.position}` : undefined"
                :readonly="locked(part.position)"
                :style="{ width: gapWidth(part.position) }"
                autocomplete="off"
                autocapitalize="off"
                spellcheck="false"
                :maxlength="200"
                @keydown.enter.prevent="onGapEnter(part.position)"
              />
              <span v-if="resultOf(part.position)" class="gap-verdict" lang="zh-Hant">
                <svg v-if="resultOf(part.position)!.correct === true" class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                <template v-else-if="resultOf(part.position)!.correct === false">
                  <svg class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                  <span class="fix" lang="en">{{ resultOf(part.position)!.answers.join(' / ') }}</span>
                </template>
                <span v-else class="none">此題沒有答案</span>
                <span :id="`${idPrefix}-r${part.position}`" class="visually-hidden">{{ resultText(resultOf(part.position)!) }}</span>
              </span>
            </span>
          </template>
        </form>

        <div class="actions">
          <template v-if="checked && attempt">
            <p :id="`${idPrefix}-score`" class="score" tabindex="-1" role="status">
              <strong class="num">答對 {{ attempt.correctCount }} / {{ attempt.questionCount - noAnswerCount }}</strong>
              <span class="score-bar" aria-hidden="true"><i :style="{ width: `${attempt.questionCount - noAnswerCount > 0 ? (attempt.correctCount / (attempt.questionCount - noAnswerCount)) * 100 : 0}%` }"></i></span>
              <span v-if="wrongCount">錯的 {{ wrongCount }} {{ unit }}已加入錯題</span>
              <span v-else class="good">全部答對</span>
              <span v-if="noAnswerCount" class="muted">{{ noAnswerCount }} {{ unit }}沒有答案，不計分</span>
              <span class="muted">{{ submittedText }} 作答</span>
            </p>
            <div class="buttons">
              <button v-if="wrongCount" class="btn" type="button" @click="reviseWrong">只改錯的</button>
              <button class="btn btn-ghost" type="button" @click="restart">全部重做</button>
            </div>
          </template>
          <template v-else>
            <p v-if="exercise.hasAnswers && answeredCount < exercise.questions.length" class="muted">
              還有 <span class="num">{{ exercise.questions.length - answeredCount }}</span> {{ unit }}沒作答；沒作答的對答案時算錯，也會加入錯題。
            </p>
            <p v-if="attempt" class="muted">上次答對 {{ attempt.correctCount }} / {{ attempt.questionCount - noAnswerCount }}，修改後再對一次答案。</p>
            <div class="buttons">
              <button
                ref="checkButton"
                class="btn"
                type="button"
                :disabled="!exercise.hasAnswers || submitting"
                @click="check"
              >{{ submitting ? '批改中…' : '對答案' }}</button>
            </div>
          </template>
          <p v-if="submitError" class="form-error" role="alert">{{ submitError }}</p>
        </div>
      </template>
    </template>
  </section>
</template>

<style scoped>
.practice-title {
  margin-bottom: 1rem;
  font-size: var(--text-section);
  color: var(--text);
}

.practice h3,
.practice h4 {
  margin: 0;
  font-size: 1rem;
}

.kinds {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}

.kind {
  min-height: 2.75rem;
  padding: 0.5rem 1.125rem;
  border: 1px solid var(--border);
  border-radius: var(--radius-pill);
  background: var(--surface);
  color: var(--text);
  font: inherit;
  font-size: 0.9375rem;
  font-weight: 600;
  cursor: pointer;
  transition: background-color 150ms ease-out, color 150ms ease-out, border-color 150ms ease-out;
}

.kind[aria-pressed='true'] {
  background: var(--primary-light);
  border-color: var(--primary);
  color: var(--primary-ink);
}

@media (hover: hover) {
  .kind[aria-pressed='false']:hover {
    border-color: var(--primary);
  }
}

.no-answer {
  margin-top: 1.25rem;
}

.no-answer p {
  max-width: 60ch;
}

.how {
  margin-top: 1.25rem;
  color: var(--mute);
}

.num {
  font-variant-numeric: tabular-nums;
}

.qno {
  min-width: 1.75rem;
  color: var(--mute);
  font-weight: 700;
}

/* ── 配對題 ── */
.match {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 22rem);
  gap: 1rem 2.5rem;
  align-items: start;
  margin-top: 1rem;
}

.match-rows {
  display: grid;
  gap: 0;
  margin: 0;
  padding: 0;
  list-style: none;
  border-top: 2px solid var(--ink);
}

.match-row {
  display: grid;
  grid-template-columns: minmax(8rem, 0.8fr) minmax(0, 1.2fr);
  gap: 0.25rem 1rem;
  align-items: center;
  padding: 0.625rem 0;
  border-bottom: 1px solid var(--line);
}

.match-prompt {
  display: flex;
  gap: 0.25rem;
  font-size: 1.0625rem;
  font-weight: 700;
}

.match-select {
  width: 100%;
  min-height: 2.75rem;
  padding: 0.375rem 0.5rem;
  border: 2px solid var(--ink);
  border-radius: 0;
  background: var(--bg);
  color: var(--ink);
  font: inherit;
  font-size: 0.9375rem;
  text-overflow: ellipsis;
}

.match-select:disabled {
  opacity: 1;
  cursor: default;
}

.is-right .match-select {
  border-color: var(--ok);
  color: var(--ok);
}

.is-wrong .match-select {
  border-color: var(--danger);
  color: var(--danger);
  text-decoration: line-through;
}

.is-wrong .match-select.is-empty {
  color: var(--mute);
  text-decoration: none;
}

.match-row .verdict {
  grid-column: 2;
}

.bank-list {
  position: sticky;
  top: 1rem;
  padding: 0.75rem 1rem;
  background: var(--soft);
}

.bank-label {
  margin: 0 0 0.25rem;
  font-weight: 700;
}

.bank-list ol {
  display: grid;
  gap: 0.375rem;
  margin: 0;
  padding: 0;
  list-style: none;
  font-size: 0.9375rem;
  line-height: 1.45;
}

.bank-list li {
  transition: color 150ms ease-out;
}

.bank-list li.used {
  color: var(--mute);
}

.letter {
  font-weight: 700;
}

/* ── 選擇題、是非題 ── */
.choices {
  display: grid;
  gap: 0;
  max-width: 68ch;
  margin-top: 1rem;
  border-top: 2px solid var(--ink);
}

.choice {
  margin: 0;
  padding: 0.875rem 0 1rem;
  border: 0;
  border-bottom: 1px solid var(--line);
}

.choice-prompt {
  display: flex;
  gap: 0.25rem;
  padding: 0;
  font-size: 1.0625rem;
  font-weight: 700;
}

.options {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  margin-top: 0.625rem;
}

.option {
  position: relative;
  display: inline-flex;
  align-items: center;
  gap: 0.375rem;
  min-height: 2.75rem;
  padding: 0.375rem 0.875rem;
  /* 選項的邊框要看得出是可以點的控制項（深色模式下 --line 太淡） */
  border: 2px solid var(--mute);
  cursor: pointer;
  transition: border-color 150ms ease-out, background-color 150ms ease-out;
}

.option input {
  position: absolute;
  opacity: 0;
  pointer-events: none;
}

.option-letter {
  color: var(--mute);
  font-weight: 700;
}

.option.is-picked {
  border-color: var(--ink);
  background: var(--ink);
  color: var(--bg);
}

.option.is-picked .option-letter {
  color: inherit;
}

.option:has(input:focus-visible) {
  outline: 3px solid var(--red);
  outline-offset: 2px;
}

.option:has(input:disabled) {
  cursor: default;
}

@media (hover: hover) {
  .option:not(.is-picked):not(:has(input:disabled)):hover {
    border-color: var(--ink);
  }
}

.is-checked .is-wrong .option.is-picked {
  border-color: var(--danger);
  background: transparent;
  color: var(--danger);
  text-decoration: line-through 2px;
}

.is-checked .option.is-answer {
  border-color: var(--ok);
  background: transparent;
  color: var(--ok);
  font-weight: 700;
}

/* ── 對錯標示（配對、選擇） ── */
.verdict {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0.25rem 0.375rem;
  margin: 0.375rem 0 0;
  font-size: 0.9375rem;
}

.mark {
  width: 1em;
  height: 1em;
  align-self: center;
}

.is-right .verdict,
.is-right .gap-verdict {
  color: var(--ok);
}

.is-wrong .verdict,
.is-wrong .gap-verdict {
  color: var(--danger);
}

.fix {
  color: var(--ink);
  font-weight: 700;
  text-decoration: underline 2px var(--red);
  text-underline-offset: 0.2em;
}

.none {
  color: var(--mute);
  font-size: 0.8125rem;
}

/* ── 聽力填空 ── */
.passage {
  max-width: 68ch;
  margin-top: 1rem;
  padding-top: 1rem;
  border-top: 2px solid var(--ink);
  font-size: 1.1875rem;
  line-height: 2.5;
}

.text {
  white-space: pre-line;
}

.para-break {
  display: block;
  height: 0.75em;
}

.gap {
  white-space: nowrap;
}

.gap-input {
  min-height: 2.25rem;
  padding: 0 0.375rem;
  border: 0;
  border-bottom: 2px solid var(--ink);
  border-radius: 0;
  background: var(--soft);
  color: var(--ink);
  font: inherit;
  font-weight: 600;
  line-height: 1.4;
  vertical-align: baseline;
  caret-color: var(--red);
  transition: background-color 150ms ease-out, border-color 150ms ease-out;
}

.gap-input:focus-visible {
  outline-offset: 1px;
  background: var(--highlight);
}

.gap-input[readonly] {
  cursor: default;
}

.is-right .gap-input {
  border-bottom-color: var(--ok);
  background: transparent;
  color: var(--ok);
}

.is-wrong .gap-input {
  border-bottom-color: var(--danger);
  background: transparent;
  color: var(--danger);
  text-decoration: line-through 2px;
}

.gap-verdict {
  display: inline-flex;
  align-items: baseline;
  gap: 0.25rem;
  margin-left: 0.25rem;
  font-size: 0.9375em;
}

/* ── 動作 ── */
.actions {
  display: grid;
  gap: 0.75rem;
  max-width: 68ch;
  margin-top: 1.5rem;
  padding-top: 1rem;
  border-top: 1px solid var(--line);
}

.buttons {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}

.score {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.5rem 1rem;
  padding: 10px 16px;
  border-radius: 12px;
  background: var(--primary-light);
  color: var(--primary-ink);
}

.score-bar {
  display: block;
  width: 120px;
  height: 6px;
  border-radius: 6px;
  background: color-mix(in srgb, var(--primary) 25%, transparent);
  overflow: hidden;
}

.score-bar i {
  display: block;
  height: 100%;
  border-radius: inherit;
  background: var(--primary-button);
}

.score strong {
  font-size: 1.25rem;
}

.score:focus {
  outline: none;
}

.score:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 3px;
}

.why summary {
  min-height: 2.75rem;
  display: flex;
  align-items: center;
  cursor: pointer;
  text-decoration: underline;
  text-underline-offset: 0.2em;
}

.why.partial {
  margin-top: 0.75rem;
  color: var(--mute);
}

.reason {
  color: var(--mute);
  font-size: 0.875rem;
  overflow-wrap: anywhere;
}

@media (max-width: 760px) {
  .match {
    grid-template-columns: minmax(0, 1fr);
  }

  /* 窄螢幕：選項清單放在題目前面，先看選項再作答 */
  .bank-list {
    position: static;
    order: -1;
  }
}

@media (max-width: 560px) {
  .match-row {
    grid-template-columns: minmax(0, 1fr);
  }

  .match-row .verdict {
    grid-column: 1;
  }

  .passage {
    font-size: 1.0625rem;
    line-height: 2.4;
  }

  .gap {
    white-space: normal;
  }
}
</style>
