<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import {
  ApiError,
  fetchHint,
  fetchLessonAudio,
  fetchLessonExercises,
  fetchMyLessonAttempts,
  submitAttempt,
  type Attempt,
  type AudioTrack,
  type Exercise,
  type Hint,
  type LessonExercises,
  type QuestionResult,
  type WordMark,
} from '../api'

const props = defineProps<{ lessonId: number }>()

type Kind = 'dictation' | 'spelling' | 'no-letters'

/** 拼字與聽寫分頁的三種練習；標籤裡的數量依這一課實際的題數。 */
const kinds: { kind: Kind; label: (count: number) => string; how: string }[] = [
  { kind: 'dictation', label: (n) => `聽寫 ${n} 句`, how: '按播放聽每一句，把聽到的句子打出來。不用打標點，大小寫也沒有影響。' },
  { kind: 'spelling', label: (n) => `聽音拼字 ${n} 字`, how: '播放音檔，每個字會念兩次。把聽到的字依序拼進空格。' },
  { kind: 'no-letters', label: () => '去掉字母還原', how: '課文的字母都拿掉了，只剩標點與字數（一顆星號是一個字母）。聽課文音檔，把每一句還原出來。' },
]

type State =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'ready'; data: LessonExercises }
const state = ref<State>({ kind: 'loading' })
let controller: AbortController | undefined

/** 各練習目前的作答（依題號）與最近一次的批改結果。 */
const responses = ref<Record<number, string[]>>({})
const attempts = ref<Record<number, Attempt | undefined>>({})
const selectedKind = ref<Kind>('dictation')
const submitting = ref(false)
const submitError = ref<string | null>(null)
/** 「只改錯的」：保留答對的、清掉答錯的，可以再對一次答案。 */
const revising = ref(false)
/** 課文音檔（去掉字母還原聽的是本課的聽力音檔）。 */
const lessonTracks = ref<AudioTrack[]>([])
const accent = ref<'medium-american' | 'medium-british'>('medium-american')

async function load() {
  controller?.abort()
  const request = new AbortController()
  controller = request
  stopSentence()
  state.value = { kind: 'loading' }
  try {
    const [data, mine, audio] = await Promise.all([
      fetchLessonExercises(props.lessonId, request.signal),
      fetchMyLessonAttempts(props.lessonId, request.signal),
      // 聽力音檔讀不到不影響練習本身
      fetchLessonAudio(props.lessonId, request.signal).catch(() => null),
    ])
    if (request.signal.aborted) return
    responses.value = Object.fromEntries(data.exercises.map((e) => [e.id, e.questions.map(() => '')]))
    attempts.value = {}
    hints.value = {}
    for (const attempt of mine.attempts) showAttempt(attempt)
    lessonTracks.value = audio?.tracks ?? []
    if (!lessonTracks.value.some((t) => t.kind === accent.value)) {
      accent.value = lessonTracks.value.some((t) => t.kind === 'medium-british') ? 'medium-british' : 'medium-american'
    }
    revising.value = false
    const first = kinds.find((k) => data.exercises.some((e) => e.kind === k.kind))
    if (first && !data.exercises.some((e) => e.kind === selectedKind.value)) selectedKind.value = first.kind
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

const data = computed(() => (state.value.kind === 'ready' ? state.value.data : null))
const available = computed(() => kinds.filter((k) => data.value?.exercises.some((e) => e.kind === k.kind)))
const exercise = computed<Exercise | undefined>(() => data.value?.exercises.find((e) => e.kind === selectedKind.value))
const info = computed(() => kinds.find((k) => k.kind === selectedKind.value)!)
const attempt = computed(() => (exercise.value ? attempts.value[exercise.value.id] : undefined))
/** 已對過答案、還沒按「只改錯的」或「全部重做」：作答鎖住，顯示對錯。 */
const checked = computed(() => !!attempt.value && !revising.value)

function kindLabel(k: (typeof kinds)[number]) {
  const e = data.value?.exercises.find((x) => x.kind === k.kind)
  return k.label(e?.questions.length ?? 0)
}

function resultOf(position: number): QuestionResult | undefined {
  return checked.value ? attempt.value?.results[position] : undefined
}

const answeredCount = computed(() => (exercise.value ? (responses.value[exercise.value.id] ?? []).filter((r) => r.trim()).length : 0))
const wrongCount = computed(() => attempt.value?.results.filter((r) => r.correct === false).length ?? 0)
const noAnswerCount = computed(() => attempt.value?.results.filter((r) => r.correct === null).length ?? 0)
const unitText = computed(() => (selectedKind.value === 'spelling' ? '個字' : '句'))
const missingAudio = computed(() => exercise.value?.kind === 'dictation' && exercise.value.questions.some((q) => !q.audioUrl))

const submittedText = computed(() => {
  if (!attempt.value) return ''
  const at = new Date(attempt.value.submittedAt)
  return `${at.getMonth() + 1} 月 ${at.getDate()} 日 ${String(at.getHours()).padStart(2, '0')}:${String(at.getMinutes()).padStart(2, '0')}`
})

// ── 播放（聽寫每一句；同一時間只播一句） ──────────────────
let player: HTMLAudioElement | undefined
const playingPosition = ref<number | null>(null)
const playedPositions = ref<Set<number>>(new Set())
const playError = ref<string | null>(null)

function stopSentence() {
  player?.pause()
  player = undefined
  playingPosition.value = null
}

/** 播放這一句；正在播放時再按就暫停，暫停後再按從頭重播。 */
async function toggleSentence(position: number, url: string | null) {
  if (!url) return
  if (playingPosition.value === position) {
    stopSentence()
    return
  }
  stopSentence()
  playError.value = null
  const audio = new Audio(url)
  player = audio
  playingPosition.value = position
  audio.addEventListener('ended', () => {
    if (player === audio) stopSentence()
  })
  try {
    await audio.play()
    playedPositions.value.add(position)
  } catch (error) {
    if (player !== audio) return
    stopSentence()
    if (error instanceof DOMException && error.name === 'AbortError') return
    playError.value = '這個音檔播放不了。請管理員在排程管理頁再同步一次。'
  }
}

watch(selectedKind, stopSentence)

// ── 提示：每按一次多露出一個字母 ───────────────────────────
const hints = ref<Record<string, Hint | undefined>>({})
const hintBusy = ref<string | null>(null)

const hintKey = (position: number) => `${exercise.value?.id}:${position}`

async function showHint(position: number) {
  const e = exercise.value
  if (!e || hintBusy.value) return
  const key = hintKey(position)
  const current = hints.value[key]
  if (current && current.level >= current.maxLevel) return
  hintBusy.value = key
  submitError.value = null
  try {
    hints.value[key] = await fetchHint(e.id, position, (current?.level ?? 0) + 1)
  } catch (error) {
    submitError.value = error instanceof ApiError ? error.message : '連線中斷，暫時拿不到提示。'
  } finally {
    hintBusy.value = null
  }
}

const hintLabel = (position: number) => (hints.value[hintKey(position)] ? '再多一點' : '提示')
const hintDone = (position: number) => {
  const h = hints.value[hintKey(position)]
  return !!h && h.level >= h.maxLevel
}

// ── 作答與對答案 ─────────────────────────────────────────
const fields = ref<(HTMLInputElement | HTMLTextAreaElement)[]>([])
const checkButton = ref<HTMLButtonElement>()

function fieldAt(position: number) {
  return fields.value.find((el) => Number(el.dataset.position) === position)
}

/** Enter 跳到下一題；最後一題按 Enter 移到「對答案」。 */
function onEnter(position: number) {
  const next = fieldAt(position + 1)
  if (next) next.focus()
  else checkButton.value?.focus()
}

async function check() {
  const e = exercise.value
  if (!e || !e.hasAnswers || submitting.value) return
  stopSentence()
  submitting.value = true
  submitError.value = null
  try {
    const result = await submitAttempt(e.id, responses.value[e.id])
    showAttempt(result)
    revising.value = false
    await nextTick()
    document.getElementById('spelling-score')?.focus()
  } catch (error) {
    submitError.value = error instanceof ApiError ? error.message : '連線中斷，這次的作答沒有送出，請再按一次「對答案」。'
  } finally {
    submitting.value = false
  }
}

/** 只改錯的：答對的保留，答錯的清空，焦點移到第一個要改的題目。 */
async function reviseWrong() {
  const e = exercise.value
  const a = attempt.value
  if (!e || !a) return
  responses.value[e.id] = a.results.map((r) => (r.correct === false ? '' : r.response))
  revising.value = true
  await nextTick()
  fieldAt(a.results.find((r) => r.correct === false)?.position ?? 0)?.focus()
}

async function restart() {
  const e = exercise.value
  if (!e) return
  responses.value[e.id] = e.questions.map(() => '')
  revising.value = true
  await nextTick()
  fieldAt(0)?.focus()
}

/** 「只改錯的」時答對的題目維持鎖定。 */
function locked(position: number) {
  if (checked.value) return true
  return revising.value && attempt.value?.results[position]?.correct === true
    && responses.value[exercise.value!.id][position] === attempt.value.results[position].response
}

/** 去掉字母還原題目的字數（遮罩裡含星號的字）。 */
function wordCount(mask: string) {
  return mask.split(/\s+/).filter((w) => w.includes('*')).length
}

function label(position: number, prompt: string) {
  if (selectedKind.value === 'dictation') return `第 ${position + 1} 句`
  if (selectedKind.value === 'no-letters') return `第 ${position + 1} 句，共 ${wordCount(prompt)} 個字`
  return `第 ${position + 1} 題`
}

function resultText(result: QuestionResult) {
  if (result.correct === null) return '此題沒有答案'
  if (result.correct) return '答對'
  return `答錯，正確答案：${result.answers.join(' 或 ')}`
}

/** 螢幕閱讀器用的逐字說明：把顏色與刪除線表達的標示說成文字。 */
function marksText(marks: WordMark[]) {
  const notes = marks.flatMap((m) =>
    m.status === 'wrong' ? [`${m.text} 應為 ${m.expected}`]
    : m.status === 'missing' ? [`漏了 ${m.expected}`]
    : m.status === 'extra' ? [`多了 ${m.text}`]
    : [],
  )
  return notes.length ? `答錯，${notes.join('；')}` : '答對'
}

// ── 去掉字母還原：課文音檔 ─────────────────────────────────
const lessonTrack = computed(() => lessonTracks.value.find((t) => t.kind === accent.value) ?? lessonTracks.value.find((t) => t.kind.startsWith('medium')) ?? null)
const accents = computed(() =>
  (['medium-american', 'medium-british'] as const)
    .filter((k) => lessonTracks.value.some((t) => t.kind === k))
    .map((k) => ({ kind: k, label: k === 'medium-american' ? '北美口音' : '英國口音' })),
)
watch(() => props.lessonId, load, { immediate: true })
onBeforeUnmount(() => {
  controller?.abort()
  stopSentence()
})
</script>

<template>
  <section class="spelling" :aria-busy="state.kind === 'loading'" aria-labelledby="spelling-title">
    <h2 id="spelling-title" class="visually-hidden">拼字與聽寫練習</h2>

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

      <div v-else-if="data.status === 'Failed' && available.length === 0" class="notice" role="status">
        <h3>練習整理失敗</h3>
        <p>這一課的練習沒有整理成功，下次同步時會再試一次。可以先複習閱讀、聽力與單字。</p>
        <details class="why"><summary>查看原因</summary><p class="reason">{{ data.error }}</p></details>
      </div>

      <div v-else-if="available.length === 0" class="empty" role="status">
        <h3>這一課沒有拼字與聽寫練習</h3>
        <p>原站這一課沒有提供聽寫與拼字頁。可以切到其他分頁複習。</p>
      </div>

      <template v-else-if="exercise">
        <div class="kinds" role="group" aria-label="拼字與聽寫練習種類">
          <button
            v-for="k in available"
            :key="k.kind"
            class="kind"
            type="button"
            :aria-pressed="k.kind === selectedKind"
            @click="selectedKind = k.kind"
          >{{ kindLabel(k) }}</button>
        </div>

        <div v-if="!exercise.hasAnswers" class="notice no-answer" role="status">
          <h3>此題沒有答案</h3>
          <p>原站頁面沒有提供這個練習的答案，所以不能自動對答案，也不計入進度。</p>
        </div>

        <p class="how">
          {{ info.how }}
          <template v-if="!checked">已填 <span class="num">{{ answeredCount }} / {{ exercise.questions.length }}</span> {{ unitText }}。</template>
        </p>

        <!-- 聽音拼字：整段音檔（每個字念兩次）；去掉字母還原：本課的課文音檔 -->
        <div v-if="exercise.kind === 'spelling'" class="audio">
          <audio v-if="exercise.audioUrl" class="audio-el" controls preload="none" :src="exercise.audioUrl" aria-label="聽音拼字音檔"></audio>
          <p v-else class="muted">這個練習的音檔還沒有下載，下次同步時會補上。</p>
        </div>
        <div v-else-if="exercise.kind === 'no-letters'" class="audio">
          <div v-if="accents.length > 1" class="accents" role="group" aria-label="選擇口音">
            <button
              v-for="a in accents"
              :key="a.kind"
              class="kind kind-small"
              type="button"
              :aria-pressed="a.kind === accent"
              @click="accent = a.kind"
            >{{ a.label }}</button>
          </div>
          <audio v-if="lessonTrack" :key="lessonTrack.kind" class="audio-el" controls preload="none" :src="lessonTrack.url" aria-label="課文音檔"></audio>
          <p v-else class="muted">課文音檔還沒有下載，下次同步時會補上。</p>
        </div>
        <p v-if="missingAudio" class="muted">有幾句的音檔還沒有下載，下次同步時會補上。</p>
        <p v-if="playError" class="form-error" role="alert">{{ playError }}</p>

        <form class="rows-form" :class="{ 'is-checked': checked }" @submit.prevent="check">
          <ol class="rows" :class="`rows-${exercise.kind}`">
            <li
              v-for="q in exercise.questions"
              :key="q.position"
              class="row"
              :class="{
                'is-right': resultOf(q.position)?.correct === true,
                'is-wrong': resultOf(q.position)?.correct === false,
                'is-none': resultOf(q.position)?.correct === null,
              }"
            >
              <span class="no num" aria-hidden="true">{{ q.position + 1 }}</span>

              <div class="body">
                <!-- 聽寫：播放鈕 ＋ 輸入 -->
                <template v-if="exercise.kind === 'dictation'">
                  <div class="line">
                    <button
                      class="say"
                      type="button"
                      :disabled="!q.audioUrl"
                      :aria-pressed="playingPosition === q.position"
                      :aria-label="`${playingPosition === q.position ? '暫停' : playedPositions.has(q.position) ? '重播' : '播放'}第 ${q.position + 1} 句`"
                      @click="toggleSentence(q.position, q.audioUrl)"
                    >
                      <svg v-if="playingPosition === q.position" viewBox="0 0 24 24" aria-hidden="true"><path d="M7 5h3.5v14H7zM13.5 5H17v14h-3.5z" /></svg>
                      <svg v-else viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5.5v13l11-6.5z" /></svg>
                    </button>
                    <input
                      ref="fields"
                      v-model="responses[exercise.id][q.position]"
                      class="field"
                      type="text"
                      lang="en"
                      :data-position="q.position"
                      :aria-label="label(q.position, q.prompt)"
                      :aria-describedby="resultOf(q.position) ? `row-result-${q.position}` : undefined"
                      :readonly="locked(q.position)"
                      autocomplete="off"
                      autocapitalize="off"
                      spellcheck="false"
                      :maxlength="600"
                      @keydown.enter.prevent="onEnter(q.position)"
                    />
                  </div>
                </template>

                <!-- 聽音拼字：一行文字裡的空格 -->
                <template v-else-if="exercise.kind === 'spelling'">
                  <p class="spell-line" lang="en">
                    <span v-if="q.prompt" class="text">{{ q.prompt }}</span>
                    <input
                      ref="fields"
                      v-model="responses[exercise.id][q.position]"
                      class="field field-inline"
                      type="text"
                      :data-position="q.position"
                      :aria-label="label(q.position, q.prompt)"
                      :aria-describedby="resultOf(q.position) ? `row-result-${q.position}` : undefined"
                      :readonly="locked(q.position)"
                      autocomplete="off"
                      autocapitalize="off"
                      spellcheck="false"
                      :maxlength="600"
                      @keydown.enter.prevent="onEnter(q.position)"
                    />
                    <span v-if="q.after" class="text">{{ q.after }}</span>
                  </p>
                </template>

                <!-- 去掉字母還原：遮罩（只剩標點與字數）＋ 輸入 -->
                <template v-else>
                  <p class="mask" lang="en" aria-hidden="true">{{ q.prompt }}</p>
                  <textarea
                    ref="fields"
                    v-model="responses[exercise.id][q.position]"
                    class="field field-area"
                    lang="en"
                    rows="2"
                    :data-position="q.position"
                    :aria-label="label(q.position, q.prompt)"
                    :aria-describedby="resultOf(q.position) ? `row-result-${q.position}` : undefined"
                    :readonly="locked(q.position)"
                    autocomplete="off"
                    autocapitalize="off"
                    spellcheck="false"
                    :maxlength="600"
                    @keydown.enter.exact.prevent="onEnter(q.position)"
                  ></textarea>
                </template>

                <p v-if="hints[hintKey(q.position)]" class="hint-text" lang="en">
                  <span class="hint-level" lang="zh-Hant">提示 {{ hints[hintKey(q.position)]!.level }} / {{ hints[hintKey(q.position)]!.maxLevel }}</span>
                  <span class="hint-body">{{ hints[hintKey(q.position)]!.text }}</span>
                </p>

                <!-- 對答案後：逐字標示（聽寫、去掉字母還原）或對錯與正確答案 -->
                <div v-if="resultOf(q.position)" class="result" lang="zh-Hant">
                  <p v-if="resultOf(q.position)!.correct === null" class="none">此題沒有答案</p>
                  <template v-else-if="resultOf(q.position)!.marks">
                    <p v-if="!resultOf(q.position)!.response.trim()" class="plain plain-wrong" aria-hidden="true">
                      <svg class="mark" viewBox="0 0 16 16"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                      <span class="blank-note">沒有作答，正確答案：<span class="fix" lang="en">{{ resultOf(q.position)!.answers[0] }}</span></span>
                    </p>
                    <p v-else class="marks" lang="en" aria-hidden="true">
                      <svg v-if="resultOf(q.position)!.correct" class="mark" viewBox="0 0 16 16"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                      <svg v-else class="mark" viewBox="0 0 16 16"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                      <template v-for="(m, i) in resultOf(q.position)!.marks" :key="i">
                        <span v-if="m.status === 'correct'" class="w w-correct">{{ m.text }}</span>
                        <span v-else-if="m.status === 'wrong'" class="w-pair"><del class="w w-wrong">{{ m.text }}</del><ins class="w w-fix">{{ m.expected }}</ins></span>
                        <ins v-else-if="m.status === 'missing'" class="w w-missing">{{ m.expected }}</ins>
                        <del v-else class="w w-extra">{{ m.text }}</del>
                      </template>
                    </p>
                  </template>
                  <p v-else class="plain" :class="resultOf(q.position)!.correct ? 'plain-right' : 'plain-wrong'">
                    <svg v-if="resultOf(q.position)!.correct" class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M3 8.5l3.2 3L13 4.5" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                    <template v-else>
                      <svg class="mark" viewBox="0 0 16 16" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" /></svg>
                      <span class="fix" lang="en" aria-hidden="true">{{ resultOf(q.position)!.answers.join(' / ') }}</span>
                    </template>
                  </p>
                  <span :id="`row-result-${q.position}`" class="visually-hidden">{{
                    resultOf(q.position)!.marks && resultOf(q.position)!.correct !== null
                      ? marksText(resultOf(q.position)!.marks!)
                      : resultText(resultOf(q.position)!)
                  }}</span>
                </div>
              </div>

              <button
                v-if="!checked && exercise.hasAnswers"
                class="btn btn-ghost hint-btn"
                type="button"
                :disabled="hintBusy !== null || hintDone(q.position)"
                :aria-label="`${hintLabel(q.position)}：${label(q.position, q.prompt)}`"
                @click="showHint(q.position)"
              >{{ hintLabel(q.position) }}</button>
            </li>
          </ol>
        </form>

        <div class="actions">
          <template v-if="checked && attempt">
            <p id="spelling-score" class="score" tabindex="-1" role="status">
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
              還有 <span class="num">{{ exercise.questions.length - answeredCount }}</span> {{ unitText }}沒填；沒填的對答案時算錯，也會加入錯題。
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
.spelling h3 {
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

.accents {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
}

.no-answer {
  margin-top: 1.25rem;
}

.no-answer p {
  max-width: 60ch;
}

.how {
  max-width: 68ch;
  margin-top: 1.25rem;
  color: var(--mute);
}

.num {
  font-variant-numeric: tabular-nums;
}

.audio {
  display: grid;
  gap: 0.5rem;
  max-width: 68ch;
  margin-top: 1rem;
}

.audio-el {
  width: 100%;
  min-height: 2.75rem;
}

.rows-form {
  max-width: 68ch;
  margin-top: 1rem;
  border-top: 2px solid var(--ink);
}

.rows {
  margin: 0;
  padding: 0;
  list-style: none;
}

.row {
  display: grid;
  grid-template-columns: 2rem 1fr auto;
  gap: 0.25rem 0.75rem;
  align-items: start;
  padding: 0.875rem 0;
  border-bottom: 1px solid var(--line);
}

.no {
  padding-top: 0.5rem;
  color: var(--mute);
  font-weight: 700;
  text-align: right;
}

.body {
  display: grid;
  gap: 0.5rem;
}

.line {
  display: flex;
  align-items: center;
  gap: 0.75rem;
}

.say {
  display: grid;
  flex: none;
  place-items: center;
  width: 2.75rem;
  height: 2.75rem;
  padding: 0;
  border: 2px solid var(--ink);
  border-radius: 50%;
  background: transparent;
  color: var(--ink);
  cursor: pointer;
  transition: background-color 150ms ease-out, color 150ms ease-out;
}

.say svg {
  width: 1.25rem;
  height: 1.25rem;
  fill: currentColor;
}

.say[aria-pressed='true'] {
  background: var(--ink);
  color: var(--bg);
}

.say:disabled {
  border-color: var(--line);
  color: var(--mute);
  cursor: not-allowed;
}

@media (hover: hover) {
  .say:not(:disabled, [aria-pressed='true']):hover {
    background: var(--soft);
  }
}

.field {
  flex: 1;
  min-height: 2.75rem;
  padding: 0 0.5rem;
  border: 0;
  border-bottom: 2px solid var(--ink);
  border-radius: 0;
  background: var(--soft);
  color: var(--ink);
  font: inherit;
  font-size: 1.1875rem;
  font-weight: 600;
  caret-color: var(--red);
  transition: background-color 150ms ease-out, border-color 150ms ease-out;
}

.field:focus-visible {
  outline-offset: 1px;
  background: var(--highlight);
}

.field[readonly] {
  cursor: default;
}

.field-area {
  width: 100%;
  padding-block: 0.5rem;
  min-height: 5rem;
  line-height: 1.6;
  field-sizing: content;
  resize: vertical;
}

.spell-line {
  font-size: 1.1875rem;
  line-height: 2.5;
}

.field-inline {
  width: 11ch;
  min-height: 2.25rem;
  margin-inline: 0.25rem;
  line-height: 1.4;
}

.text {
  white-space: pre-wrap;
}

.mask {
  color: var(--mute);
  font-size: 1.0625rem;
  letter-spacing: 0.04em;
  overflow-wrap: anywhere;
}

.hint-btn {
  align-self: start;
  white-space: nowrap;
}

.hint-text {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0.25rem 0.75rem;
  padding: 0.5rem 0.75rem;
  background: var(--soft);
}

.hint-level {
  color: var(--mute);
  font-size: 0.8125rem;
  font-variant-numeric: tabular-nums;
}

.hint-body {
  font-size: 1.0625rem;
  font-weight: 600;
  letter-spacing: 0.04em;
  overflow-wrap: anywhere;
}

/* 對答案後：以符號與線條表達對錯，不只靠顏色 */
.result {
  display: grid;
  gap: 0.25rem;
}

.marks,
.plain {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 0.25rem 0.5rem;
  font-size: 1.0625rem;
}

.mark {
  width: 1em;
  height: 1em;
  align-self: center;
}

.is-right .mark,
.plain-right {
  color: var(--ok);
}

.is-wrong .mark,
.plain-wrong {
  color: var(--danger);
}

.w {
  text-decoration: none;
}

.w-correct {
  color: var(--ok);
}

.w-pair {
  display: inline-flex;
  gap: 0.25rem;
}

.w-wrong,
.w-extra {
  color: var(--danger);
  text-decoration: line-through 2px;
}

.w-fix,
.w-missing {
  color: var(--ink);
  font-weight: 700;
  text-decoration: underline 2px var(--red);
  text-underline-offset: 0.2em;
}

.w-missing::before {
  content: '＋';
  color: var(--red);
  font-weight: 400;
}

.fix {
  color: var(--ink);
  font-weight: 700;
  text-decoration: underline 2px var(--red);
  text-underline-offset: 0.2em;
}

.is-wrong .field {
  border-bottom-color: var(--danger);
  background: transparent;
}

.is-right .field {
  border-bottom-color: var(--ok);
  background: transparent;
}

.none {
  font-size: 0.9375rem;
}

.blank-note {
  color: var(--ink);
  font-size: 0.9375rem;
}

.none {
  color: var(--mute);
}

.actions {
  display: grid;
  gap: 0.75rem;
  max-width: 68ch;
  margin-top: 1.5rem;
  padding-top: 1rem;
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
  /* 手機：題號放在上方、提示鈕換到輸入下一行，不撐出橫向捲動 */
  .row {
    grid-template-columns: 1.5rem 1fr;
  }

  .hint-btn {
    grid-column: 2;
    justify-self: start;
  }

  .spell-line {
    font-size: 1.0625rem;
  }
}
</style>
