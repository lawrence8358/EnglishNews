<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import {
  ApiError,
  fetchLessonExercises,
  fetchMyLessonAttempts,
  submitAttempt,
  type Attempt,
  type Exercise,
  type ExerciseQuestion,
  type LessonExercises,
  type QuestionResult,
} from '../api'

const props = defineProps<{
  lessonId: number
  category: string
  unit?: string
  scoreId?: string
  /** layout 為 jumble 的題型用「點字詞排句子」作答，其餘在課文空格裡打字或選。 */
  kinds: readonly { kind: string; label: string; how: string; layout?: 'jumble' }[]
}>()
const scoreId = computed(() => props.scoreId ?? 'grammar-score')

/** 各分頁傳入題型與說明，共用作答、批改與訂正流程。 */
const kinds = computed(() => props.kinds)

type State =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'ready'; data: LessonExercises }
const state = ref<State>({ kind: 'loading' })
let controller: AbortController | undefined

/** 各練習目前的作答（依題號）與最近一次的批改結果。 */
const responses = ref<Record<number, string[]>>({})
/** 重組句子正在排的字詞：每題一串字詞的編號（對應題目的 options）。作答字串由它組成。 */
const picks = ref<Record<number, number[][]>>({})
const attempts = ref<Record<number, Attempt | undefined>>({})
const selectedKind = ref(props.kinds[0].kind)
const submitting = ref(false)
const submitError = ref<string | null>(null)
/** 「只改錯的」：保留答對的、清掉答錯的，可以再對一次答案。 */
const revisions = ref<Record<number, boolean>>({})
const revising = computed({
  get: () => exercise.value ? revisions.value[exercise.value.id] ?? false : false,
  set: (value: boolean) => { if (exercise.value) revisions.value[exercise.value.id] = value },
})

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
    picks.value = Object.fromEntries(data.exercises.map((e) => [e.id, e.questions.map(() => [])]))
    attempts.value = {}
    for (const attempt of mine.attempts) showAttempt(attempt)
    revisions.value = {}
    state.value = { kind: 'ready', data }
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
const available = computed(() => kinds.value.filter((k) => data.value?.exercises.some((e) => e.kind === k.kind)))
watch(available, (items) => { if (!items.some((k) => k.kind === selectedKind.value) && items.length) selectedKind.value = items[0].kind })
watch(selectedKind, () => { submitError.value = null })
const exercise = computed<Exercise | undefined>(() => data.value?.exercises.find((e) => e.kind === selectedKind.value))
const info = computed(() => kinds.value.find((k) => k.kind === selectedKind.value)!)
const layout = computed(() => info.value.layout ?? (exercise.value?.questions.some((q) => q.options.length) ? 'choice' : 'typed'))
/** 作答單位：預設「格」（各分頁可改，例如聽寫是「句」），重組句子是「題」。 */
const unit = computed(() => props.unit ?? (layout.value === 'jumble' ? '題' : '格'))
const attempt = computed(() => (exercise.value ? attempts.value[exercise.value.id] : undefined))
/** 已對過答案、還沒按「只改錯的」或「全部重做」：作答鎖住，顯示對錯。 */
const checked = computed(() => !!attempt.value && !revising.value)

function resultOf(position: number): QuestionResult | undefined {
  return checked.value ? attempt.value?.results[position] : undefined
}

/** 自訂題目互動仍寫入同一份作答，由共用流程提交。 */
function updateResponse(position: number, value: string) {
  if (exercise.value && !submitting.value && !locked(position)) responses.value[exercise.value.id][position] = value
}

/** 課文拆成文字與空格交錯的片段；文字裡的 \n 是換行（兩個是分段）。 */
const parts = computed(() => {
  const e = exercise.value
  if (!e || layout.value === 'jumble') return []
  type Part =
    | { type: 'text'; text: string; key: string }
    | { type: 'break'; key: string }
    | { type: 'gap'; position: number; hint: string | null; key: string }
  const list: Part[] = []
  // 分段（\n\n）換成一個較矮的區塊間距，不讓兩整行的空白打斷閱讀
  const pushText = (text: string, key: string) =>
    text.split('\n\n').forEach((piece, i) => {
      if (i > 0) list.push({ type: 'break', key: `${key}b${i}` })
      if (piece) list.push({ type: 'text', text: piece, key: `${key}p${i}` })
    })
  e.questions.forEach((q) => {
    if (q.prompt) pushText(q.prompt, `t${q.position}`)
    list.push({ type: 'gap', position: q.position, hint: q.hint, key: `g${q.position}` })
  })
  if (e.ending) pushText(e.ending, 'end')
  return list
})

const hasHints = computed(() => exercise.value?.questions.some((q) => q.hint) ?? false)
const answeredCount = computed(() => (exercise.value ? (responses.value[exercise.value.id] ?? []).filter((r) => r.trim()).length : 0))
const wrongCount = computed(() => attempt.value?.results.filter((r) => r.correct === false).length ?? 0)
const noAnswerCount = computed(() => attempt.value?.results.filter((r) => r.correct === null).length ?? 0)

const submittedText = computed(() => {
  if (!attempt.value) return ''
  const at = new Date(attempt.value.submittedAt)
  return `${at.getMonth() + 1} 月 ${at.getDate()} 日 ${String(at.getHours()).padStart(2, '0')}:${String(at.getMinutes()).padStart(2, '0')}`
})

/** 空格寬度：依提示字與已填的字長調整，讓課文不會被一排同寬的框打斷節奏。 */
function gapWidth(position: number, hint: string | null) {
  const value = exercise.value ? responses.value[exercise.value.id]?.[position] ?? '' : ''
  return `${Math.min(Math.max(value.length, (hint?.length ?? 6) + 3, 7) + 1, 22)}ch`
}

const gapInputs = ref<(HTMLInputElement | HTMLSelectElement)[]>([])
const checkButton = ref<HTMLButtonElement>()

/* 重組句子：點下面的字詞依序排進句子，點已排好的字詞可以撤回 */

/** 排好的字詞組成的作答；沒排完（字詞沒用完）算沒作答。 */
function sentenceOf(question: ExerciseQuestion, order: number[]) {
  if (order.length === 0 || order.length < question.options.length) return ''
  return order.map((i) => question.options[i]).join(' ') + question.suffix
}

function syncJumble(position: number) {
  const e = exercise.value
  if (!e) return
  responses.value[e.id][position] = sentenceOf(e.questions[position], picks.value[e.id][position])
}

function tileId(position: number, index: number) {
  return `tile-${exercise.value?.id}-${position}-${index}`
}

function pickTile(position: number, index: number) {
  const order = picks.value[exercise.value!.id][position]
  if (order.includes(index)) return
  order.push(index)
  syncJumble(position)
}

/** 撤回：index 省略時撤回最後一個字詞；撤回後把焦點還給回到字詞區的那個字詞。 */
async function unpickTile(position: number, index?: number) {
  const order = picks.value[exercise.value!.id][position]
  const at = index === undefined ? order.length - 1 : order.indexOf(index)
  if (at < 0) return
  const [removed] = order.splice(at, 1)
  syncJumble(position)
  await nextTick()
  document.getElementById(tileId(position, removed))?.focus()
}

async function clearTiles(position: number) {
  const order = picks.value[exercise.value!.id][position]
  const first = order[0]
  order.splice(0)
  syncJumble(position)
  await nextTick()
  if (first !== undefined) document.getElementById(tileId(position, first))?.focus()
}

function focusQuestion(position: number) {
  if (layout.value === 'jumble') document.getElementById(tileId(position, 0))?.focus()
  else gapInputs.value.find((el) => Number(el.dataset.position) === position)?.focus()
}

/** Enter 跳到下一格；最後一格按 Enter 移到「對答案」。 */
function onGapEnter(position: number) {
  const next = gapInputs.value.find((el) => Number(el.dataset.position) === position + 1)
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
    document.getElementById(scoreId.value)?.focus()
  } catch (error) {
    submitError.value = error instanceof ApiError ? error.message : '連線中斷，這次的作答沒有送出，請再按一次「對答案」。'
  } finally {
    submitting.value = false
  }
}

/** 只改錯的：答對的保留，答錯的清空，焦點移到第一個要改的格子。 */
async function reviseWrong() {
  const e = exercise.value
  const a = attempt.value
  if (!e || !a) return
  responses.value[e.id] = a.results.map((r) => (r.correct === false ? '' : r.response))
  picks.value[e.id] = e.questions.map(() => [])
  revising.value = true
  await nextTick()
  const first = a.results.find((r) => r.correct === false)
  focusQuestion(first?.position ?? 0)
}

async function restart() {
  const e = exercise.value
  if (!e) return
  responses.value[e.id] = e.questions.map(() => '')
  picks.value[e.id] = e.questions.map(() => [])
  revising.value = true
  await nextTick()
  focusQuestion(0)
}

/** 「只改錯的」時答對的格子維持鎖定。 */
function locked(position: number) {
  if (checked.value) return true
  return revising.value && attempt.value?.results[position]?.correct === true
    && responses.value[exercise.value!.id][position] === attempt.value.results[position].response
}

function gapLabel(position: number, hint: string | null) {
  return hint ? `第 ${position + 1} 格，動詞 ${hint}` : `第 ${position + 1} 格`
}

function resultText(result: QuestionResult) {
  if (result.correct === null) return '此題沒有答案'
  if (result.correct) return '答對'
  return `答錯，正確答案：${result.answers.join(' 或 ')}`
}
</script>

<template>
  <section class="grammar" :aria-busy="state.kind === 'loading'" aria-labelledby="grammar-title">
    <h2 id="grammar-title" class="visually-hidden">{{ category }}練習</h2>

    <div v-if="state.kind === 'loading'" class="skeleton" role="status">
      <span class="visually-hidden">正在載入練習…</span>
      <i></i><i></i><i></i>
    </div>

    <div v-else-if="state.kind === 'error'" class="notice" role="alert">
      <p>{{ state.message }}</p>
      <button class="btn" type="button" @click="load">重新載入練習</button>
    </div>

    <template v-else-if="data">
      <div v-if="data.status === 'Pending'" class="empty" role="status">
        <h3>練習還沒有下載</h3>
        <p>下次同步時會整理這一課的練習。</p>
      </div>

      <div v-else-if="data.status === 'Failed' && data.exercises.length === 0" class="notice" role="status">
        <h3>練習整理失敗</h3>
        <p>這一課的練習沒有整理成功，下次同步時會再試一次。可以先複習閱讀、聽力與單字。</p>
        <details class="why"><summary>查看原因</summary><p class="reason">{{ data.error }}</p></details>
      </div>

      <div v-else-if="available.length === 0" class="empty" role="status">
        <h3>這一課沒有{{ category }}練習</h3>
        <p>原站這一課沒有提供{{ category }}練習頁。可以切到其他分頁複習。</p>
      </div>

      <template v-else-if="exercise">
        <div class="kinds" role="group" :aria-label="`${category}練習種類`">
          <button
            v-for="k in available"
            :key="k.kind"
            class="kind"
            type="button"
            :aria-pressed="k.kind === selectedKind"
            :disabled="submitting"
            @click="selectedKind = k.kind"
          >{{ k.label }}</button>
        </div>

        <div v-if="!exercise.hasAnswers" class="notice no-answer" role="status">
          <h3>此題沒有答案</h3>
          <p>原站頁面沒有提供這個練習的答案，所以不能自動對答案，也不計入進度。仍然可以讀課文、自己試著填填看。</p>
        </div>

        <p class="how">
          {{ info.how }}
          <template v-if="!checked">{{ layout === 'jumble' ? '已排好' : unit === '格' ? '已填' : '已作答' }} <span class="num">{{ answeredCount }} / {{ exercise.questions.length }}</span> {{ unit }}。</template>
        </p>

        <p v-if="layout !== 'jumble' && !hasHints && exercise.wordBank.length" class="bank">
          <span class="bank-label">字庫</span>
          <span lang="en">{{ exercise.wordBank.join('、') }}</span>
        </p>

        <slot name="questions" :exercise="exercise" :responses="responses[exercise.id]" :checked="checked"
          :submitting="submitting" :result-of="resultOf" :locked="locked" :update-response="updateResponse">
        <form v-if="layout !== 'jumble'" class="passage" lang="en" :class="{ 'is-checked': checked }" @submit.prevent="check">
          <template v-for="part in parts" :key="part.key">
            <span v-if="part.type === 'text'" class="text">{{ part.text }}</span>
            <span v-else-if="part.type === 'break'" class="para-break" aria-hidden="true"></span>
            <span
              v-else
              class="gap"
              :class="{
                'is-right': resultOf(part.position)?.correct === true,
                'is-wrong': resultOf(part.position)?.correct === false,
                'is-none': resultOf(part.position)?.correct === null,
              }"
            >
              <span class="gap-field"><select
                v-if="exercise.questions[part.position].options?.length"
                ref="gapInputs"
                v-model="responses[exercise.id][part.position]"
                class="gap-input choice-input"
                :data-position="part.position"
                :aria-label="gapLabel(part.position, null)"
                :aria-describedby="resultOf(part.position) ? `gap-result-${part.position}` : undefined"
                :disabled="locked(part.position)"
              >
                <option value="" lang="zh-Hant">{{ checked ? '未選' : '選擇' }}</option>
                <option v-for="option in exercise.questions[part.position].options" :key="option" :value="option">{{ option }}</option>
              </select><input
                v-else
                ref="gapInputs"
                v-model="responses[exercise.id][part.position]"
                class="gap-input"
                type="text"
                :data-position="part.position"
                :aria-label="gapLabel(part.position, part.hint)"
                :aria-describedby="resultOf(part.position) ? `gap-result-${part.position}` : undefined"
                :readonly="locked(part.position)"
                :style="{ width: gapWidth(part.position, part.hint) }"
                autocomplete="off"
                autocapitalize="off"
                spellcheck="false"
                :maxlength="600"
                @keydown.enter.prevent="onGapEnter(part.position)"
              /><span v-if="part.hint" class="hint-verb" aria-hidden="true">({{ part.hint }})</span></span>
              <span v-if="resultOf(part.position)" class="verdict" lang="zh-Hant">
                <span class="verdict-mark" aria-hidden="true">
                  <svg v-if="resultOf(part.position)!.correct === true" class="mark" viewBox="0 0 16 16"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                  <template v-else-if="resultOf(part.position)!.correct === false">
                    <svg class="mark" viewBox="0 0 16 16"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                    <span class="fix" lang="en">{{ resultOf(part.position)!.answers.join(' / ') }}</span>
                  </template>
                  <span v-else class="none">此題沒有答案</span>
                </span>
                <span :id="`gap-result-${part.position}`" class="visually-hidden">{{ resultText(resultOf(part.position)!) }}</span>
              </span>
            </span>
          </template>
        </form>

        <ol v-else class="jumble">
          <li
            v-for="q in exercise.questions"
            :key="q.position"
            class="jq"
            :class="{
              'is-right': resultOf(q.position)?.correct === true,
              'is-wrong': resultOf(q.position)?.correct === false,
              'is-none': resultOf(q.position)?.correct === null,
            }"
          >
            <span class="jq-no num" aria-hidden="true">{{ q.position + 1 }}</span>
            <div class="jq-body">
              <!-- 已對過答案或答對而鎖住：只顯示排好的句子與對錯 -->
              <template v-if="locked(q.position)">
                <p class="jq-line" lang="en" :aria-label="`第 ${q.position + 1} 題的作答`">
                  <span v-if="responses[exercise.id][q.position]" class="jq-sentence">{{ responses[exercise.id][q.position] }}</span>
                  <span v-else class="jq-empty" lang="zh-Hant">沒有排</span>
                </p>
                <p v-if="resultOf(q.position)" class="verdict jq-verdict" lang="zh-Hant">
                  <span class="verdict-mark" aria-hidden="true">
                    <svg v-if="resultOf(q.position)!.correct === true" class="mark" viewBox="0 0 16 16"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                    <template v-else-if="resultOf(q.position)!.correct === false">
                      <svg class="mark" viewBox="0 0 16 16"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                      <span class="fix" lang="en">{{ resultOf(q.position)!.answers.join(' / ') }}</span>
                    </template>
                    <span v-else class="none">此題沒有答案</span>
                  </span>
                  <span class="visually-hidden">{{ resultText(resultOf(q.position)!) }}</span>
                </p>
              </template>
              <template v-else>
                <div class="jq-line" role="group" :aria-label="`第 ${q.position + 1} 題，排好的句子`" lang="en">
                  <button
                    v-for="index in picks[exercise.id][q.position]"
                    :key="index"
                    type="button"
                    class="tile tile-placed"
                    :aria-label="`${q.options[index]}，撤回`"
                    @click="unpickTile(q.position, index)"
                  >{{ q.options[index] }}</button>
                  <span v-if="picks[exercise.id][q.position].length && q.suffix" class="jq-suffix" aria-hidden="true">{{ q.suffix }}</span>
                  <span v-if="!picks[exercise.id][q.position].length" class="jq-empty" lang="zh-Hant">點下面的字詞，依序排成句子</span>
                </div>
                <div class="jq-pool" role="group" :aria-label="`第 ${q.position + 1} 題，可選的字詞`" lang="en">
                  <button
                    v-for="(word, index) in q.options"
                    :id="tileId(q.position, index)"
                    :key="index"
                    type="button"
                    class="tile"
                    :class="{ 'is-used': picks[exercise.id][q.position].includes(index) }"
                    :aria-disabled="picks[exercise.id][q.position].includes(index) || undefined"
                    @click="pickTile(q.position, index)"
                  >{{ word }}</button>
                </div>
                <div class="jq-tools" lang="zh-Hant">
                  <button class="tool" type="button" :disabled="!picks[exercise.id][q.position].length" @click="unpickTile(q.position)">撤回上一個</button>
                  <button class="tool" type="button" :disabled="!picks[exercise.id][q.position].length" @click="clearTiles(q.position)">全部重排</button>
                </div>
              </template>
            </div>
          </li>
        </ol>
        </slot>

        <div class="actions">
          <template v-if="checked && attempt">
            <p :id="scoreId" class="score" tabindex="-1" role="status">
              <strong class="num">答對 {{ attempt.correctCount }} / {{ attempt.questionCount - noAnswerCount }}</strong>
              <span class="score-bar" aria-hidden="true"><i :style="{ width: `${attempt.questionCount - noAnswerCount > 0 ? (attempt.correctCount / (attempt.questionCount - noAnswerCount)) * 100 : 0}%` }"></i></span>
              <span v-if="wrongCount">錯的 {{ wrongCount }} 題已加入錯題</span>
              <span v-else class="good">全部答對</span>
              <span v-if="noAnswerCount" class="muted">{{ noAnswerCount }} 題沒有答案，不計分</span>
              <span class="muted">{{ submittedText }} 作答</span>
            </p>
            <div class="buttons">
              <button v-if="wrongCount" class="btn" type="button" @click="reviseWrong">只改錯的</button>
              <button class="btn btn-ghost" type="button" @click="restart">全部重做</button>
            </div>
          </template>
          <template v-else>
            <p v-if="exercise.hasAnswers && answeredCount < exercise.questions.length" class="muted">
              還有 <span class="num">{{ exercise.questions.length - answeredCount }}</span> {{ unit }}{{ layout === 'jumble' ? '沒排好；沒排好的題目' : '沒作答；未完成的題目' }}對答案時算錯，也會加入錯題。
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
.grammar h3 {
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

.bank {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem 0.75rem;
  margin-top: 0.75rem;
  padding: 0.75rem 1rem;
  background: var(--soft);
}

.bank-label {
  font-weight: 700;
}

/* 課文：和閱讀分頁同樣的行長與字級，空格嵌在句子裡；行高放大讓輸入框與對錯標示不擠 */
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
  min-height: 2.75rem;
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

.choice-input { max-width: 100%; }
.choice-input:disabled { opacity: 1; -webkit-text-fill-color: currentColor; }

.gap-input:focus-visible {
  outline-offset: 1px;
  background: var(--highlight);
}

.gap-input[readonly] {
  cursor: default;
}

.hint-verb {
  margin-left: 0.25rem;
  color: var(--mute);
  font-size: 0.875em;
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

.verdict,
.verdict-mark {
  display: inline-flex;
  align-items: baseline;
  gap: 0.25rem;
  margin-left: 0.25rem;
  font-size: 0.9375em;
}

.mark {
  width: 1em;
  height: 1em;
  align-self: center;
}

.is-right .verdict {
  color: var(--ok);
}

.is-wrong .verdict {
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

.reason {
  color: var(--mute);
  font-size: 0.875rem;
  overflow-wrap: anywhere;
}

@media (max-width: 560px) {
  .passage {
    font-size: 1.0625rem;
    line-height: 2.4;
  }

  /* 手機：對錯與正確答案可以換到下一行，不撐出橫向捲動；輸入框與提示動詞不分開 */
  .gap {
    white-space: normal;
  }

  .gap-field {
    white-space: nowrap;
  }
}

/* 重組句子：每題一行排好的句子、一排可選的字詞；字詞是真的按鈕，滑鼠、觸控與鍵盤一致 */
.jumble {
  display: grid;
  gap: 1.75rem;
  max-width: 68ch;
  margin: 1rem 0 0;
  padding: 1.25rem 0 0;
  border-top: 2px solid var(--ink);
  list-style: none;
}

.jq {
  display: grid;
  grid-template-columns: 2rem minmax(0, 1fr);
  gap: 0.75rem;
}

.jq-no {
  padding-top: 0.5rem;
  color: var(--mute);
  font-size: 1.125rem;
  font-weight: 800;
}

.jq-line {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.375rem 0.5rem;
  min-height: 3.5rem;
  padding: 0.375rem 0;
  border-bottom: 2px solid var(--ink);
  font-size: 1.1875rem;
}

.jq-empty {
  color: var(--mute);
  font-size: 0.9375rem;
}

.jq-suffix {
  font-weight: 700;
}

.jq-sentence {
  font-weight: 600;
}

.jq-pool {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  margin-top: 0.875rem;
}

.tile {
  min-height: 2.75rem;
  padding: 0 0.875rem;
  border: 2px solid var(--ink);
  background: var(--bg);
  color: var(--ink);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
  transition: background-color 150ms ease-out, color 150ms ease-out;
}

.tile-placed {
  background: var(--soft);
}

/* 已排進句子的字詞留在原位但退成虛線框，字詞區的版面不跳動；用 aria-disabled 讓焦點不會掉走 */
.tile.is-used {
  border-style: dashed;
  background: transparent;
  color: var(--mute);
  cursor: default;
}

@media (hover: hover) {
  .tile:not(.is-used):hover {
    background: var(--highlight);
  }
}

.jq-tools {
  display: flex;
  flex-wrap: wrap;
  gap: 0 0.5rem;
  margin-top: 0.25rem;
}

.tool {
  min-height: 2.75rem;
  padding: 0 0.5rem;
  border: 0;
  background: transparent;
  color: var(--ink);
  font: inherit;
  text-decoration: underline;
  text-underline-offset: 0.2em;
  cursor: pointer;
}

.tool:disabled {
  color: var(--mute);
  text-decoration: none;
  cursor: default;
}

.jq.is-right .jq-line {
  border-bottom-color: var(--ok);
  color: var(--ok);
}

.jq.is-wrong .jq-line {
  border-bottom-color: var(--danger);
}

.jq.is-wrong .jq-sentence {
  color: var(--danger);
  text-decoration: line-through 2px;
}

.jq-verdict {
  margin: 0.25rem 0 0;
}

.jq.is-right .jq-verdict {
  color: var(--ok);
}

.jq.is-wrong .jq-verdict {
  color: var(--danger);
}

@media (max-width: 560px) {
  .jq {
    grid-template-columns: 1.5rem minmax(0, 1fr);
    gap: 0.5rem;
  }

  .jq-line {
    font-size: 1.0625rem;
  }
}
</style>
