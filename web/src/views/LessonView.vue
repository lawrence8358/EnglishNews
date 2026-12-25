<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import { onBeforeRouteLeave, RouterLink, useRoute, useRouter, type LocationQuery } from 'vue-router'
import VocabularyPanel from '../components/VocabularyPanel.vue'
import LessonPlayer from '../components/LessonPlayer.vue'
import WordPopover from '../components/WordPopover.vue'
import GrammarPanel from '../components/GrammarPanel.vue'
import WordChoicePanel from '../components/WordChoicePanel.vue'
import SpellingPanel from '../components/SpellingPanel.vue'
import DiscussionPanel from '../components/DiscussionPanel.vue'
import LessonWriting from '../components/LessonWriting.vue'
import PracticePanel, { type PracticeKind } from '../components/PracticePanel.vue'
import FilterPill from '../components/FilterPill.vue'
import StatusBadge from '../components/StatusBadge.vue'
import AppIcon from '../components/AppIcon.vue'
import { useNoteSheetDownload } from '../noteSheetDownload'
import { useReadingProgress } from '../readingProgress'
import {
  ApiError,
  addFlashcard,
  fetchLesson,
  fetchLessonLevel,
  fetchLessonVocabulary,
  listLessonFlashcards,
  type LessonDetail,
  type LessonLevel,
  type LessonVocabulary,
  type VocabularyMark,
} from '../api'

const route = useRoute()
const router = useRouter()

const lessonId = computed(() => Number(route.params.id))
const requestedLevel = computed(() => (typeof route.params.level === 'string' ? Number(route.params.level) : null))

// ── 課程（標頭、難度、課文狀態） ───────────────────────────────
type LessonState =
  | { kind: 'loading' }
  | { kind: 'ready'; lesson: LessonDetail }
  | { kind: 'missing' }
  | { kind: 'error'; message: string }

const lessonState = ref<LessonState>({ kind: 'loading' })
let lessonController: AbortController | undefined

async function loadLesson() {
  lessonController?.abort()
  lessonController = new AbortController()
  lessonState.value = { kind: 'loading' }
  try {
    const lesson = await fetchLesson(lessonId.value, lessonController.signal)
    lessonState.value = { kind: 'ready', lesson }
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') return
    lessonState.value =
      error instanceof ApiError && error.status === 404
        ? { kind: 'missing' }
        : { kind: 'error', message: error instanceof ApiError ? error.message : '讀不到這一課。' }
  }
}

const lesson = computed(() => (lessonState.value.kind === 'ready' ? lessonState.value.lesson : null))

/** 目前的難度：網址指定的（且屬於這一課），否則是這一課的預設難度。 */
const level = computed(() => {
  const current = lesson.value
  if (!current) return null
  return requestedLevel.value !== null && current.levels.includes(requestedLevel.value)
    ? requestedLevel.value
    : current.defaultLevel
})

// 網址沒有難度、或指定了這一課沒有的難度時，換成有效的難度，讓網址永遠反映目前看到的內容（分頁一併保留）
watch([level, requestedLevel], ([value]) => {
  if (value === null || value === requestedLevel.value) return
  router.replace({ name: 'lesson-level', params: { id: lessonId.value, level: value }, query: route.query, hash: route.hash })
})

watch(lessonId, loadLesson, { immediate: true })

// 頁籤與手機頂端列的課名：router.afterEach 每次換網址（換難度、換分頁）都會先寫回「課程」，所以換完再寫一次
watch(
  [() => (lessonState.value.kind === 'ready' ? lessonState.value.lesson.title : null), () => route.fullPath],
  ([title]) => {
    if (title) document.title = `${title}｜News English 複習`
  },
  { immediate: true, flush: 'post' },
)

const dateText = computed(() => {
  if (!lesson.value) return ''
  const [y, m, d] = lesson.value.date.split('-').map(Number)
  return `${y} 年 ${m} 月 ${d} 日`
})

// ── 課文筆記單下載 ───────────────────────────────────────
const {
  generating: noteSheetGenerating,
  label: noteSheetLabel,
  failed: noteSheetFailed,
  announcement: noteSheetAnnouncement,
  download: downloadNoteSheet,
} = useNoteSheetDownload(lessonId, level)

// ── 分頁：閱讀與聽力／單字／練習／討論與筆記 ─────────────────
// 分頁記在網址（?tab=vocabulary、?tab=practice&kind=spelling），重新整理或分享連結都回到同一處；閱讀與聽力是預設，不加參數。
const tabs = [
  { key: 'reading', label: '閱讀與聽力' },
  { key: 'vocabulary', label: '單字' },
  { key: 'practice', label: '練習' },
  { key: 'discussion', label: '討論與筆記' },
] as const
type TabKey = (typeof tabs)[number]['key']

// 練習分頁裡用膠囊切換的練習種類
const practiceKinds = [
  { key: 'grammar', label: '文法' },
  { key: 'spelling', label: '拼字與聽寫' },
  { key: 'words', label: '選詞' },
  { key: 'reading', label: '閱讀練習' },
  { key: 'listening', label: '聽力練習' },
] as const
type PracticeKey = (typeof practiceKinds)[number]['key']

/** 改版前的 7 個分頁（閱讀、聽力、單字、文法、拼字與聽寫、選詞、討論題）對應到新分頁；舊連結開啟時換成新網址。 */
const legacyTabs: Record<string, { tab: TabKey; kind?: PracticeKey }> = {
  listening: { tab: 'reading' },
  grammar: { tab: 'practice', kind: 'grammar' },
  spelling: { tab: 'practice', kind: 'spelling' },
  words: { tab: 'practice', kind: 'words' },
  'word-choice': { tab: 'practice', kind: 'words' },
}

const isTab = (value: unknown): value is TabKey => tabs.some((t) => t.key === value)
const isPracticeKey = (value: unknown): value is PracticeKey => practiceKinds.some((k) => k.key === value)

const activeTab = computed<TabKey>(() => (isTab(route.query.tab) ? route.query.tab : 'reading'))
const practiceKind = computed<PracticeKey>(() => (isPracticeKey(route.query.kind) ? route.query.kind : 'grammar'))

function tabQuery(tab: TabKey, kind?: PracticeKey): LocationQuery {
  const query: LocationQuery = { ...route.query }
  delete query.tab
  delete query.kind
  if (tab !== 'reading') query.tab = tab
  if (tab === 'practice' && kind && kind !== 'grammar') query.kind = kind
  return query
}

// 舊網址（?tab=listening、?tab=grammar…）或不認得的分頁：換成新分頁的網址
watch(
  () => route.query.tab,
  (tab) => {
    if (tab === undefined || isTab(tab)) return
    const legacy = typeof tab === 'string' ? legacyTabs[tab] : undefined
    void router.replace({ query: tabQuery(legacy?.tab ?? 'reading', legacy?.kind) })
  },
  { immediate: true },
)

const tabButtons = ref<HTMLButtonElement[]>([])

function selectTab(key: TabKey) {
  if (key === activeTab.value) return
  void router.replace({ query: tabQuery(key, key === 'practice' ? practiceKind.value : undefined) })
}

function selectPractice(key: PracticeKey) {
  void router.replace({ query: tabQuery('practice', key) })
}

watch(activeTab, (key) => {
  // 離開閱讀分頁時暫停速讀，避免沒人看的時候句子繼續往下跑
  if (key !== 'reading' && status.value === 'running') {
    clearTimer()
    status.value = 'paused'
  }
  if (key !== 'reading') openWord.value = null
})

/** tablist 的鍵盤操作：左右鍵移動，Home／End 到頭尾（自動啟用）。 */
function onTabKeydown(event: KeyboardEvent, index: number) {
  const last = tabs.length - 1
  const next =
    event.key === 'ArrowRight' ? (index === last ? 0 : index + 1)
    : event.key === 'ArrowLeft' ? (index === 0 ? last : index - 1)
    : event.key === 'Home' ? 0
    : event.key === 'End' ? last
    : null
  if (next === null) return
  event.preventDefault()
  selectTab(tabs[next].key)
  tabButtons.value[next]?.focus()
}

// ── 主課程頁的練習（答案取自 PDF 或由課文推出） ──────────────
const vocabularyPractice: PracticeKind[] = [
  { kind: 'vocabulary-match', label: '單字配對', how: '替每個單字選出正確的英文解釋。' },
  { kind: 'synonym-match', label: '同義字配對', how: '替每個字選出課文裡意思相同的字。' },
  { kind: 'phrase-match', label: '片語配對', how: '替每個開頭選出課文裡接在後面的片語，有時不只一個答案。' },
]
const listeningPractice: PracticeKind[] = [
  { kind: 'listening-choice', label: '聽力選擇題', how: '先猜答案，再到「閱讀與聽力」播放音檔核對：選出課文裡真正聽到的那一個。' },
  { kind: 'listening-gap', label: '聽力填空', how: '邊聽邊填，每格約 3 個字；大小寫與標點不影響對錯。' },
]
const readingPractice: PracticeKind[] = [
  { kind: 'true-false', label: '是非題', how: '讀完課文，判斷每一句是 True 還是 False。' },
  { kind: 'reading-quiz', label: '閱讀選擇題', how: '依課文內容選出正確答案。' },
]
const vocabularyReviewAvailable = ref(false)
watch(lessonId, () => { vocabularyReviewAvailable.value = false })

// ── 課文 ───────────────────────────────────────────────
type TextState =
  | { kind: 'idle' }
  | { kind: 'loading' }
  | { kind: 'ready'; text: LessonLevel }
  | { kind: 'error'; message: string }

const textState = ref<TextState>({ kind: 'idle' })
let textController: AbortController | undefined

async function loadText() {
  textController?.abort()
  stopReading()
  openWord.value = null
  const current = lesson.value
  if (!current || level.value === null || current.contentStatus !== 'Ready') {
    textState.value = { kind: 'idle' }
    return
  }
  // 網址還沒換成有效的難度時先不載入，等 watch 換好網址再載
  if (requestedLevel.value !== level.value) return

  textController = new AbortController()
  textState.value = { kind: 'loading' }
  try {
    const text = await fetchLessonLevel(current.id, level.value, textController.signal)
    textState.value = { kind: 'ready', text }
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') return
    textState.value = { kind: 'error', message: error instanceof ApiError ? error.message : '讀不到課文。' }
  }
}

watch([lesson, level, requestedLevel], loadText)

const text = computed(() => (textState.value.kind === 'ready' ? textState.value.text : null))

// ── 讀到第幾段：給「繼續上次」用（#72 的 API，捲動、速讀與播放都算） ──
const readingParagraphs = computed(() => text.value?.paragraphs ?? [])
const { paragraphEls, recordParagraph, positionError, flushReadingPosition } = useReadingProgress(
  lessonId,
  level,
  readingParagraphs,
  computed(() => activeTab.value === 'reading'),
)
onBeforeRouteLeave(async () => {
  await flushReadingPosition()
})

/** 依序排好的所有句子（速讀逐句亮起、播放器估算位置用），附上所在段落。 */
const sentences = computed(() =>
  (text.value?.paragraphs ?? []).flatMap((p, paragraph) =>
    p.sentences.map((sentence) => ({ paragraph, sentence, words: sentence.split(/\s+/).filter(Boolean).length })),
  ),
)
const sentenceTexts = computed(() => sentences.value.map((s) => s.sentence))

// ── 點單字看意思、加入單字卡 ───────────────────────────────
// 標示位置由 API 依本課單字表（含詞形變化）算好；單字的意思與例句取自單字表，單字卡依成員保存。
type VocabularyEntry = LessonVocabulary['entries'][number]
const vocabulary = ref<Map<string, VocabularyEntry>>(new Map())
/** 我已經加入單字卡的字（小寫） */
const cardWords = ref<Set<string>>(new Set())
let lookupController: AbortController | undefined

async function loadWordLookup() {
  lookupController?.abort()
  openWord.value = null
  vocabulary.value = new Map()
  cardWords.value = new Set()
  const id = lesson.value?.id
  if (id === undefined || lesson.value?.contentStatus !== 'Ready') return
  const request = new AbortController()
  lookupController = request
  // 單字表讀不到就不標示（課文照常閱讀）；單字卡清單讀不到時，加入仍是冪等的，只是不知道哪些已加入
  const [words, cards] = await Promise.allSettled([
    fetchLessonVocabulary(id, request.signal),
    listLessonFlashcards(id, request.signal),
  ])
  if (request.signal.aborted) return
  if (words.status === 'fulfilled') {
    vocabulary.value = new Map(words.value.entries.map((entry) => [entry.word.toLowerCase(), entry]))
  }
  if (cards.status === 'fulfilled') cardWords.value = new Set(cards.value.map((card) => card.word.toLowerCase()))
}

watch(() => [lesson.value?.id, lesson.value?.contentStatus], loadWordLookup, { immediate: true })

type SentencePart = { text: string; word?: string; start: number }

/** 依 API 標出的位置把句子切成一般文字與單字（只標單字表讀得到的字）。 */
function splitSentence(sentence: string, marks: VocabularyMark[]): SentencePart[] {
  const parts: SentencePart[] = []
  let at = 0
  for (const mark of marks) {
    if (!vocabulary.value.has(mark.word.toLowerCase()) || mark.start < at) continue
    if (mark.start > at) parts.push({ text: sentence.slice(at, mark.start), start: at })
    parts.push({ text: sentence.slice(mark.start, mark.end), word: mark.word, start: mark.start })
    at = mark.end
  }
  if (at < sentence.length) parts.push({ text: sentence.slice(at), start: at })
  return parts
}

const paragraphs = computed(() => {
  let index = 0
  return (text.value?.paragraphs ?? []).map((p) =>
    p.sentences.map((sentence, i) => ({ sentence, index: index++, parts: splitSentence(sentence, p.marks?.[i] ?? []) })),
  )
})

const hasMarks = computed(() => paragraphs.value.some((p) => p.some((s) => s.parts.some((part) => part.word))))

const openWord = ref<{ key: string; paragraph: number; word: string; el: HTMLElement } | null>(null)
const adding = ref(false)
const addError = ref<string | null>(null)

const openEntry = computed(() => (openWord.value ? vocabulary.value.get(openWord.value.word.toLowerCase()) ?? null : null))

function toggleWord(paragraph: number, sentenceIndex: number, part: SentencePart, event: MouseEvent) {
  const el = event.currentTarget as HTMLElement
  const key = `${sentenceIndex}:${part.start}`
  if (openWord.value?.key === key) {
    closeWord(true)
    return
  }
  // 看單字時暫停速讀，讀完說明再按「繼續」
  if (status.value === 'running') {
    clearTimer()
    status.value = 'paused'
  }
  addError.value = null
  openWord.value = { key, paragraph, word: part.word!, el }
}

function closeWord(refocus: boolean) {
  const el = openWord.value?.el
  openWord.value = null
  if (refocus && el?.isConnected) el.focus()
}

async function addCard() {
  const open = openWord.value
  const id = lesson.value?.id
  if (!open || id === undefined || adding.value) return
  adding.value = true
  addError.value = null
  try {
    await addFlashcard(id, open.word)
    cardWords.value = new Set(cardWords.value).add(open.word.toLowerCase())
  } catch (error) {
    addError.value = error instanceof ApiError ? error.message : '加入單字卡失敗，請再試一次。'
  } finally {
    adding.value = false
  }
}

// ── 播放器：正在播的句子、點句子從那句播 ─────────────────────
const player = ref<InstanceType<typeof LessonPlayer>>()
const playerBox = ref<HTMLElement>()
/** 播放器依有效時間軸回報的句子（-1 代表沒有）。 */
const playingSentence = ref(-1)
const audioPlaying = ref(false)
const timelineAvailable = ref(false)

/** 點課文的句子：從那句開始播（點的是本課單字時由單字說明處理；速讀時不搶）。 */
function onSentenceClick(index: number, event: MouseEvent) {
  if (!timelineAvailable.value) return
  if ((event.target as HTMLElement).closest('.word')) return
  if (speedActive.value) return
  // 拖曳選字時不要跳去播放
  if (window.getSelection()?.toString()) return
  player.value?.playFromSentence(index)
}

/** 正在播的句子不在舒適的可視範圍內時，捲到畫面中間（手機要避開底部的播放器）。 */
function keepInView(index: number) {
  const el = sentenceEls.value[index]
  if (!el) return
  const rect = el.getBoundingClientRect()
  const docked = playerBox.value && getComputedStyle(playerBox.value).position === 'sticky' && window.innerWidth < 900
  const bottomLimit = window.innerHeight - (docked ? (playerBox.value?.offsetHeight ?? 0) + 16 : 32)
  if (rect.top >= 140 && rect.bottom <= bottomLimit) return
  el.scrollIntoView({ block: 'center', behavior: reduceMotion ? 'auto' : 'smooth' })
}

watch(playingSentence, (index) => {
  if (index < 0) return
  if (audioPlaying.value) void nextTick(() => keepInView(index))
  // 「繼續上次」：播到哪一段也算讀到哪一段
  if (audioPlaying.value) {
    const paragraph = sentences.value[index]?.paragraph
    if (paragraph !== undefined) recordParagraph(paragraph + 1)
  }
})

// ── 速讀 ───────────────────────────────────────────────
const speeds = [100, 200, 300] as const
const wpm = ref<(typeof speeds)[number]>(200)
type ReadingStatus = 'idle' | 'running' | 'paused' | 'done'
const status = ref<ReadingStatus>('idle')
const current = ref(-1)
let timer: number | undefined
const sentenceEls = ref<HTMLElement[]>([])

const reduceMotion = typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches

function clearTimer() {
  if (timer !== undefined) window.clearTimeout(timer)
  timer = undefined
}

/** 讓第 index 句亮起，依字數與速度決定停留多久，時間到就換下一句。 */
function showSentence(index: number) {
  if (sentences.value[index]) recordParagraph(sentences.value[index].paragraph + 1)
  clearTimer()
  if (index >= sentences.value.length) {
    status.value = 'done'
    current.value = -1
    return
  }
  current.value = index
  void nextTick(() =>
    sentenceEls.value[index]?.scrollIntoView({ block: 'nearest', behavior: reduceMotion ? 'auto' : 'smooth' }),
  )
  const ms = (sentences.value[index].words / wpm.value) * 60_000
  timer = window.setTimeout(() => showSentence(index + 1), Math.max(ms, 400))
}

function toggle() {
  if (status.value === 'running') {
    clearTimer()
    status.value = 'paused'
  } else if (status.value === 'paused') {
    status.value = 'running'
    showSentence(current.value)
  } else if (sentences.value.length > 0) {
    status.value = 'running'
    showSentence(0)
  }
}

function stopReading() {
  clearTimer()
  status.value = 'idle'
  current.value = -1
}

const speedActive = computed(() => status.value === 'running' || status.value === 'paused')
const toggleLabel = computed(() =>
  status.value === 'running' ? '暫停' : status.value === 'paused' ? '繼續' : status.value === 'done' ? '再讀一次' : '開始',
)
const progressText = computed(() => {
  if (status.value === 'done') return `讀完了：共 ${text.value?.wordCount ?? 0} 字，每分鐘 ${wpm.value} 字。`
  if (!speedActive.value) return `每分鐘 ${wpm.value} 字，逐句亮起。`
  return `第 ${current.value + 1} / ${sentences.value.length} 句${status.value === 'paused' ? '・已暫停' : ''}`
})

onBeforeUnmount(() => {
  clearTimer()
  lessonController?.abort()
  textController?.abort()
  lookupController?.abort()
})
</script>

<template>
  <section class="lesson">
    <RouterLink class="back" :to="{ name: 'lessons' }">
      <AppIcon name="back" :size="16" />
      回到課程清單
    </RouterLink>

    <div v-if="lessonState.kind === 'loading'" class="skeleton" role="status">
      <span class="visually-hidden">正在載入課程…</span>
      <i></i><i></i><i></i>
    </div>

    <div v-else-if="lessonState.kind === 'missing'" class="empty">
      <h1>找不到這一課</h1>
      <p>課程可能還沒同步，或網址打錯了。回<RouterLink :to="{ name: 'lessons' }">課程清單</RouterLink>挑一課。</p>
    </div>

    <div v-else-if="lessonState.kind === 'error'" class="notice" role="alert">
      <h1>讀不到這一課</h1>
      <p>{{ lessonState.message }}</p>
      <button class="btn" type="button" @click="loadLesson">重新載入</button>
    </div>

    <template v-else-if="lesson">
      <header class="lesson-head">
        <div class="lesson-meta">
          <p class="meta-row">
            <StatusBadge :kind="lesson.difficulty === 'Easier' ? 'easier' : 'harder'">{{ lesson.difficulty }}</StatusBadge>
            <span class="meta">
              <time :datetime="lesson.date">{{ dateText }}</time>
              <template v-if="text">・約 {{ text.wordCount }} 字</template>
            </span>
          </p>
          <h1>{{ lesson.title }}</h1>
        </div>
        <div v-if="lesson.contentStatus === 'Ready'" class="level-tools">
          <nav class="levels" aria-labelledby="levels-label">
            <span id="levels-label" class="levels-label">難度</span>
            <div class="level-switch">
              <RouterLink
                v-for="n in lesson.levels"
                :key="n"
                :to="{ name: 'lesson-level', params: { id: lesson.id, level: n }, query: route.query }"
                :aria-current="n === level ? 'page' : undefined"
                :aria-label="`難度 ${n}`"
                replace
              >{{ n }}</RouterLink>
            </div>
          </nav>
          <!-- 其他分頁只隱藏、不移除，保留寬度讓難度切換不移位；visibility: hidden 不能聚焦也不會被讀出。
               產生中用 aria-disabled 而不是 disabled，鍵盤焦點才不會遺失。 -->
          <button
            v-if="level !== null"
            type="button"
            class="note-sheet"
            :class="{ 'is-hidden': activeTab !== 'reading' }"
            :aria-label="noteSheetLabel"
            :title="noteSheetLabel"
            :aria-disabled="noteSheetGenerating || undefined"
            @click="downloadNoteSheet"
          >
            <span class="note-sheet-face" :class="{ 'is-hidden': noteSheetGenerating }"><AppIcon name="download" :size="18" />PDF</span>
            <span class="note-sheet-face" :class="{ 'is-hidden': !noteSheetGenerating }">產生中</span>
          </button>
        </div>
        <p v-if="noteSheetFailed && activeTab === 'reading'" class="note-sheet-error" role="alert">PDF 產生失敗，請再試一次</p>
        <span class="visually-hidden" role="status">{{ noteSheetAnnouncement }}</span>
      </header>

      <div class="tabs" role="tablist" aria-label="課程內容">
        <button
          v-for="(tab, index) in tabs"
          :id="`tab-${tab.key}`"
          :key="tab.key"
          ref="tabButtons"
          type="button"
          role="tab"
          :aria-selected="activeTab === tab.key"
          :aria-controls="activeTab === tab.key ? `panel-${tab.key}` : undefined"
          :tabindex="activeTab === tab.key ? 0 : -1"
          @click="selectTab(tab.key)"
          @keydown="onTabKeydown($event, index)"
        >{{ tab.label }}</button>
      </div>

      <!-- 閱讀與聽力：課文在左、播放器在右（手機貼在底部） -->
      <div
        v-if="activeTab === 'reading'"
        id="panel-reading"
        class="panel"
        role="tabpanel"
        aria-labelledby="tab-reading"
      >
        <div v-if="lesson.contentStatus === 'Failed'" class="notice notice-failed">
          <h2>內容解析失敗</h2>
          <p>這一課的課文沒有整理成功，暫時不能閱讀。先回<RouterLink :to="{ name: 'lessons' }">課程清單</RouterLink>挑別的課。</p>
          <details>
            <summary>失敗原因（給維護者）</summary>
            <p class="reason">{{ lesson.contentError }}</p>
            <p class="reason">原站頁面可能改版了。修正解析方式後，可以用保存的原始頁面重新解析，不必重新下載；同步紀錄裡也有這個原因。</p>
          </details>
        </div>

        <div v-else-if="lesson.contentStatus === 'Pending'" class="empty">
          <h2>課文還沒有下載</h2>
          <p>下次同步時會再抓取這一課的課文。</p>
        </div>

        <div v-else class="read-layout">
          <div class="read-main">
            <p v-if="positionError" class="notice" role="status">{{ positionError }} 捲動到段落時會再試一次。</p>
            <article
              class="reading-card"
              :class="{ 'is-speed': speedActive }"
              :aria-busy="textState.kind === 'loading'"
              aria-label="課文"
            >
              <div v-if="textState.kind === 'loading'" class="skeleton reading-skeleton" role="status">
                <span class="visually-hidden">正在載入課文…</span>
                <i></i><i></i><i></i><i></i>
              </div>
              <div v-else-if="textState.kind === 'error'" class="notice" role="alert">
                <p>{{ textState.message }}</p>
                <button class="btn" type="button" @click="loadText">重新載入</button>
              </div>
              <template v-else>
                <p v-if="timelineAvailable || hasMarks" class="hint">
                  <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3v4M12 17v4M3 12h4M17 12h4M5.6 5.6l2.8 2.8M15.6 15.6l2.8 2.8M5.6 18.4l2.8-2.8M15.6 8.4l2.8-2.8" /></svg>
                  <span><template v-if="timelineAvailable">亮起來的是正在播放的句子，點句子可以從那裡開始聽<template v-if="hasMarks">；</template></template><template v-if="hasMarks">綠色點線是本課單字，點一下看意思，也能加入單字卡</template>。</span>
                </p>
                <div class="reading" lang="en">
                  <template v-for="(paragraph, p) in paragraphs" :key="p">
                    <p :id="`paragraph-${p + 1}`" :ref="(el) => { if (el) paragraphEls[p] = el as HTMLElement }" class="paragraph">
                      <template v-for="s in paragraph" :key="s.index">
                        <span
                          :ref="(el) => { if (el) sentenceEls[s.index] = el as HTMLElement }"
                          class="sentence"
                          :class="{ 'is-current': s.index === current, 'is-playing': s.index === playingSentence && !speedActive, 'can-seek': timelineAvailable }"
                          @click="onSentenceClick(s.index, $event)"
                        ><template v-for="part in s.parts" :key="part.start"><button
                          v-if="part.word"
                          type="button"
                          class="word"
                          aria-haspopup="dialog"
                          :aria-expanded="openWord?.key === `${s.index}:${part.start}`"
                          @click="toggleWord(p, s.index, part, $event)"
                        >{{ part.text }}</button><template v-else>{{ part.text }}</template></template></span>{{ ' ' }}
                      </template>
                    </p>
                    <WordPopover
                      v-if="openWord?.paragraph === p"
                      :word="openWord.word"
                      :definition="openEntry?.definition ?? null"
                      :example="openEntry?.example ?? null"
                      :added="cardWords.has(openWord.word.toLowerCase())"
                      :adding="adding"
                      :error="addError"
                      :anchor="openWord.el"
                      @add="addCard"
                      @close="closeWord"
                    />
                  </template>
                </div>
              </template>
            </article>

            <aside class="speed" aria-labelledby="speed-title">
              <div class="speed-head">
                <h2 id="speed-title">速讀模式</h2>
                <p class="speed-note">此模式只有文字，沒有聲音。要聽請用播放器。</p>
              </div>
              <fieldset class="speed-options">
                <legend>每分鐘字數</legend>
                <label v-for="s in speeds" :key="s" class="speed-option">
                  <input v-model="wpm" type="radio" name="wpm" :value="s" />
                  <span>{{ s }}</span>
                </label>
              </fieldset>
              <div class="speed-actions">
                <button class="btn" type="button" :disabled="sentences.length === 0" @click="toggle">{{ toggleLabel }}</button>
                <button v-if="status === 'paused'" class="btn btn-ghost" type="button" @click="stopReading">結束</button>
              </div>
              <p class="speed-progress">{{ progressText }}</p>
            </aside>
          </div>

          <div ref="playerBox" class="player-dock">
            <LessonPlayer
              ref="player"
              :lesson-id="lesson.id"
              :level="level"
              :sentences="sentenceTexts"
              @current="playingSentence = $event"
              @playing="audioPlaying = $event"
              @timeline="timelineAvailable = $event"
            />
          </div>
        </div>
      </div>

      <div v-else-if="activeTab === 'vocabulary'" id="panel-vocabulary" class="panel tab-stack" role="tabpanel" aria-labelledby="tab-vocabulary">
        <div class="card"><VocabularyPanel :lesson-id="lesson.id" :review-available="vocabularyReviewAvailable" /></div>
        <div class="card"><PracticePanel :lesson-id="lesson.id" title="單字練習" :kinds="vocabularyPractice" id-prefix="vocabulary-practice" @vocabulary-review="vocabularyReviewAvailable = $event" /></div>
      </div>

      <div v-else-if="activeTab === 'practice'" id="panel-practice" class="panel" role="tabpanel" aria-labelledby="tab-practice">
        <div class="practice-kinds" role="group" aria-label="練習種類">
          <FilterPill
            v-for="k in practiceKinds"
            :key="k.key"
            :selected="practiceKind === k.key"
            @click="selectPractice(k.key)"
          >{{ k.label }}</FilterPill>
        </div>
        <div class="card">
          <GrammarPanel v-if="practiceKind === 'grammar'" :lesson-id="lesson.id" />
          <SpellingPanel v-else-if="practiceKind === 'spelling'" :lesson-id="lesson.id" />
          <WordChoicePanel v-else-if="practiceKind === 'words'" :lesson-id="lesson.id" />
          <PracticePanel v-else-if="practiceKind === 'reading'" :lesson-id="lesson.id" title="閱讀練習" :kinds="readingPractice" id-prefix="reading-practice" />
          <PracticePanel v-else :lesson-id="lesson.id" title="聽力練習" :kinds="listeningPractice" id-prefix="listening-practice" />
        </div>
      </div>

      <div v-else id="panel-discussion" class="panel tab-stack" role="tabpanel" aria-labelledby="tab-discussion">
        <div class="card"><DiscussionPanel :lesson-id="lesson.id" /></div>
        <LessonWriting :lesson-id="lesson.id" />
      </div>
    </template>
  </section>
</template>

<style scoped>
.main > section.lesson {
  max-width: 76rem;
}

.back {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 44px;
  margin-bottom: 4px;
  color: var(--primary-ink);
  font-size: 14.5px;
  text-decoration: none;
}

@media (hover: hover) {
  .back:hover {
    text-decoration: underline;
    text-underline-offset: 0.2em;
  }
}

/* 標頭：標籤、日期、字數、標題；右側是難度切換與課文筆記單下載 */
.lesson-head {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: 12px 24px;
  align-items: end;
}

.lesson-meta {
  display: grid;
  gap: 8px;
}

.meta-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 10px;
}

.meta {
  font-size: var(--text-caption);
  color: var(--muted);
}

.lesson-head h1 {
  max-width: 32ch;
  color: var(--text);
  font-size: var(--text-title);
  line-height: 1.3;
  text-wrap: balance;
}

/* 難度切換與課文筆記單下載同一列、等高；只有文字放大到放不下時才換行 */
.level-tools {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
}

.levels {
  display: flex;
  align-items: center;
  gap: 10px;
}

.levels-label {
  font-size: var(--text-caption);
  color: var(--muted);
}

.level-switch {
  display: flex;
  gap: 4px;
  padding: 4px;
  border: 1px solid var(--border);
  border-radius: 12px;
  background: color-mix(in srgb, var(--cream) 70%, var(--surface));
}

.level-switch a {
  display: grid;
  place-items: center;
  min-width: 44px;
  min-height: 40px;
  border: 1px solid transparent;
  border-radius: 9px;
  color: var(--muted);
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  text-decoration: none;
  transition: background-color 150ms ease-out, color 150ms ease-out;
}

@media (hover: hover) {
  .level-switch a:hover {
    color: var(--primary-ink);
  }
}

.level-switch a[aria-current='page'] {
  background: var(--surface);
  border-color: var(--primary);
  color: var(--primary-ink);
}

.level-switch a:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

.note-sheet {
  display: inline-grid;
  place-items: center;
  min-width: 44px;
  min-height: 44px;
  padding: 0 14px;
  border: 1px solid var(--border);
  border-radius: 12px;
  background: var(--surface);
  color: var(--primary-ink);
  font: inherit;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
  touch-action: manipulation;
  transition: background-color 150ms ease-out, border-color 150ms ease-out;
}

/* 「PDF」與「產生中」疊在同一格，按鈕寬度固定，狀態改變時不會推動難度切換 */
.note-sheet-face {
  grid-area: 1 / 1;
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.note-sheet.is-hidden,
.note-sheet-face.is-hidden {
  visibility: hidden;
}

.note-sheet[aria-disabled='true'] {
  background: var(--primary-light);
  color: var(--muted);
  cursor: progress;
}

/* 獨立一列放在難度切換下方，出現時不會推動上面的難度切換 */
.note-sheet-error {
  grid-column: 1 / -1;
  justify-self: end;
  color: var(--danger);
  font-size: var(--text-small);
  font-weight: 600;
}

@media (hover: hover) {
  .note-sheet:not([aria-disabled='true']):hover {
    border-color: var(--primary);
  }
}

.note-sheet:active {
  background: var(--primary-light);
}

.note-sheet:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

/* 分頁：膠囊；捲動時貼在上方 */
.tabs {
  position: sticky;
  top: 0;
  z-index: 3;
  display: flex;
  gap: 6px;
  margin: 18px 0 0;
  padding: 8px 0;
  overflow-x: auto;
  scrollbar-width: none;
  background: var(--cream);
}

.tabs button {
  flex: none;
  min-height: 44px;
  padding: 8px 18px;
  border: 1px solid var(--border);
  border-radius: var(--radius-pill);
  background: var(--surface);
  color: var(--muted);
  font: inherit;
  font-size: 15.5px;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
  transition: background-color 150ms ease-out, color 150ms ease-out, border-color 150ms ease-out;
}

@media (hover: hover) {
  .tabs button:hover {
    color: var(--primary-ink);
    border-color: var(--primary);
  }
}

.tabs button[aria-selected='true'] {
  background: var(--primary-light);
  border-color: var(--primary);
  color: var(--primary-ink);
}

.tabs button:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

.panel {
  padding-top: 12px;
}

.tab-stack {
  display: grid;
  gap: 16px;
}

.card {
  min-width: 0;
  padding: 22px 20px;
  border: 1px solid var(--border);
  border-radius: var(--radius-card);
  background: var(--surface);
  box-shadow: var(--shadow);
}

.practice-kinds {
  display: flex;
  gap: 8px;
  margin-bottom: 18px;
  padding: 2px 0;
  overflow-x: auto;
  scrollbar-width: none;
}

.practice-kinds :deep(.filter-pill) {
  flex: none;
  font-weight: 600;
  white-space: nowrap;
}

/* 閱讀與聽力 */
.read-layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 330px;
  gap: 24px;
  align-items: start;
}

.read-main {
  display: grid;
  gap: 16px;
  min-width: 0;
}

.player-dock {
  position: sticky;
  top: 72px;
  min-width: 0;
}

.paragraph {
  /* 從「繼續上次」跳進來時，段落不要被頂端黏住的分頁蓋住 */
  scroll-margin-top: 90px;
}

@media (max-width: 899px) {
  .paragraph {
    scroll-margin-top: 150px;
  }
}

.reading-card {
  min-width: 0;
  padding: 28px 32px;
  border: 1px solid var(--border);
  border-radius: var(--radius-card);
  background: var(--surface);
  box-shadow: var(--shadow);
}

.hint {
  display: flex;
  gap: 8px;
  align-items: flex-start;
  margin-bottom: 12px;
  font-size: 13.5px;
  line-height: 1.55;
  color: var(--muted);
}

.hint svg {
  flex: none;
  width: 18px;
  height: 18px;
  margin-top: 1px;
  fill: none;
  stroke: var(--warm-accent);
  stroke-width: 1.8;
  stroke-linecap: round;
}

.reading {
  max-width: 66ch;
  color: var(--text);
  font-size: var(--text-reading);
  line-height: var(--line-reading);
  hyphens: manual;
}

.reading p ~ p {
  margin-top: 1em;
}

/* 本課單字：綠色點線底線；是按鈕，所以滑鼠、觸控與鍵盤都能點 */
.word {
  display: inline;
  margin: 0;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: none;
  color: var(--primary-ink);
  font: inherit;
  font-weight: var(--weight-medium);
  line-height: inherit;
  text-align: inherit;
  text-decoration: underline dotted var(--primary);
  text-decoration-thickness: 2px;
  text-underline-offset: 5px;
  cursor: pointer;
  touch-action: manipulation;
}

@media (hover: hover) {
  .word:hover {
    background: var(--primary-light);
  }
}

.word[aria-expanded='true'] {
  background: var(--primary-light);
  text-decoration-style: solid;
}

.word:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 1px;
}

.reading-skeleton i {
  height: 1.5rem;
}

.sentence {
  border-radius: 6px;
  cursor: text;
  transition: color 200ms ease-out, background-color 350ms ease, box-shadow 350ms ease;
  box-decoration-break: clone;
  -webkit-box-decoration-break: clone;
}

.sentence.can-seek { cursor: pointer; }

/* 正在播放的句子：桃色淡底加桃色底線 */
.sentence.is-playing {
  background: var(--warm-accent-light);
  box-shadow: 0 0 0 3px var(--warm-accent-light), inset 0 -2px 0 color-mix(in srgb, var(--warm-accent) 70%, transparent);
}

/* 速讀時：其他句子淡出，只有目前的句子亮起 */
.reading-card.is-speed .sentence {
  color: var(--muted);
  cursor: default;
}

.reading-card.is-speed .sentence.is-current {
  color: var(--text);
  background: var(--primary-light);
  box-shadow: 0 0 0 3px var(--primary-light);
}

/* 速讀：課文下方的一張小卡 */
.speed {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto auto;
  align-items: center;
  gap: 12px 20px;
  padding: 16px 20px;
  border: 1px solid var(--border);
  border-radius: var(--radius-card);
  background: var(--surface);
}

.speed h2 {
  font-size: 15px;
  color: var(--text);
}

.speed-note {
  font-size: var(--text-caption);
  color: var(--muted);
}

.speed-options {
  display: flex;
  gap: 4px;
  margin: 0;
  padding: 4px;
  border: 0;
  border-radius: 12px;
  background: color-mix(in srgb, var(--cream) 70%, var(--surface));
}

.speed-options legend {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip-path: inset(50%);
  white-space: nowrap;
}

.speed-option {
  position: relative;
}

.speed-option input {
  position: absolute;
  inset: 0;
  margin: 0;
  opacity: 0;
  cursor: pointer;
}

.speed-option span {
  display: grid;
  place-items: center;
  min-width: 52px;
  min-height: 40px;
  border: 1px solid transparent;
  border-radius: 9px;
  color: var(--muted);
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}

.speed-option input:checked + span {
  background: var(--surface);
  border-color: var(--primary);
  color: var(--primary-ink);
}

.speed-option input:focus-visible + span {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

.speed-actions {
  display: flex;
  gap: 8px;
}

.speed-progress {
  grid-column: 1 / -1;
  font-size: var(--text-caption);
  color: var(--muted);
  font-variant-numeric: tabular-nums;
}

.notice-failed details {
  width: 100%;
}

.notice-failed summary {
  min-height: 2.75rem;
  display: flex;
  align-items: center;
  gap: 0.375rem;
  cursor: pointer;
  font-weight: 600;
  list-style: none;
}

.notice-failed summary::-webkit-details-marker {
  display: none;
}

/* 自己畫展開箭頭（display:flex 會拿掉瀏覽器內建的三角形） */
.notice-failed summary::before {
  content: '';
  width: 0.5rem;
  height: 0.5rem;
  border-right: 2px solid currentColor;
  border-bottom: 2px solid currentColor;
  transform: rotate(-45deg);
  transition: transform 150ms ease-out;
}

.notice-failed details[open] summary::before {
  transform: rotate(45deg);
}

.notice-failed details .reason + .reason {
  margin-top: 0.5rem;
}

.reason {
  color: var(--muted);
  font-size: var(--text-small);
  overflow-wrap: anywhere;
}

@media (max-width: 1100px) {
  .speed {
    grid-template-columns: minmax(0, 1fr) auto;
  }

  .speed-head {
    grid-column: 1 / -1;
  }
}

/* 手機與窄螢幕：課文一欄；播放器貼在畫面底部（收合時只佔一小塊，捲到最後會回到課文下方，不會擋住任何字） */
@media (max-width: 899px) {
  .lesson-head {
    grid-template-columns: minmax(0, 1fr);
  }

  .note-sheet-error {
    justify-self: start;
  }

  .read-layout {
    grid-template-columns: minmax(0, 1fr);
    gap: 16px;
  }

  .player-dock {
    position: sticky;
    top: auto;
    bottom: 0;
    z-index: 4;
    margin: 0 -8px;
    padding: 10px 0 calc(10px + env(safe-area-inset-bottom));
    background: linear-gradient(to top, var(--cream) 72%, transparent);
  }

  .tabs {
    top: 64px;
    margin: 14px -20px 0;
    padding: 8px 20px;
  }

  .reading-card {
    padding: 22px 20px;
  }

  .card {
    padding: 20px 16px;
  }

  .practice-kinds {
    margin-inline: -20px;
    padding-inline: 20px;
  }
}

@media (max-width: 560px) {
  .lesson-head h1 {
    font-size: 1.625rem;
  }

  .speed {
    padding: 14px 16px;
  }

  /* 390px 寬要一次看到全部 4 個分頁，不靠橫向捲動 */
  .tabs button {
    flex: 1 1 auto;
    padding: 8px 10px;
    font-size: 14.5px;
  }

  /* 練習種類換行顯示，5 種一次看得到 */
  .practice-kinds {
    flex-wrap: wrap;
    overflow-x: visible;
  }
}

/* 最窄的手機：「難度」只留給螢幕閱讀器，讓難度鍵維持 44px 且與 PDF 同列 */
@media (max-width: 379px) {
  .level-tools {
    gap: 6px;
  }

  .levels-label {
    position: absolute;
    width: 1px;
    height: 1px;
    overflow: hidden;
    clip-path: inset(50%);
    white-space: nowrap;
  }

  .note-sheet {
    padding: 0 8px;
  }
}

@media (prefers-reduced-motion: reduce) {
  .sentence,
  .tabs button,
  .level-switch a,
  .note-sheet {
    transition: none;
  }
}
</style>
