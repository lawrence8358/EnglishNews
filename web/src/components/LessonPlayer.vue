<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'
import {
  ApiError,
  fetchLessonLevelAudio,
  type AudioTrack,
  type LessonAudio,
  type ListeningSentence,
} from '../api'
import { isHighlightOn, setHighlightOn } from '../listeningPrefs'
import { completedSentenceAt, sentenceAt, shadowWaitSeconds, timingRatios } from '../sentenceTiming'

/**
 * 閱讀與聽力分頁的播放器（桌機在課文右欄，手機貼在畫面底部、可收合）。
 * - 整課播放：目前難度的音檔，可換語速與口音（依進度比例接續，ADR-0003）、A-B 循環（ADR-0004）、跟讀模式。
 * - 逐句重播：依時間軸播放目前難度課文，一次一句。
 * - 有時間軸時標出正在播的句子，並支援點句播放、課文逐句重播與跟讀（ADR-0007）。
 */
const props = defineProps<{
  lessonId: number
  level: number | null
  /** 目前難度課文的所有句子，順序對應時間軸。 */
  sentences: readonly string[]
}>()
const emit = defineEmits<{
  /** 正在播（或停在）課文的第幾句；沒有在整課播放、或關掉「課文亮句」時為 -1。 */
  current: [index: number]
  /** 正在播放與否（課程頁用來決定要不要自動捲動）。 */
  playing: [playing: boolean]
  timeline: [available: boolean]
}>()

// ── 音檔清單與逐句的句子 ────────────────────────────────
type State =
  | { kind: 'loading' }
  | { kind: 'ready'; audio: LessonAudio }
  | { kind: 'error'; message: string }

const state = ref<State>({ kind: 'loading' })
/** 有時間軸才提供目前課文的逐句模式。 */
const alignedSentences = computed<ListeningSentence[]>(() => hasTiming.value && selected.value
  ? props.sentences.map((text, position) => ({ position, text, audioUrl: selected.value!.url }))
  : [])
let controller: AbortController | undefined

async function load() {
  controller?.abort()
  controller = new AbortController()
  const { signal } = controller
  const previousSpeed = selected.value?.speed
  state.value = { kind: 'loading' }
  resetPlayback()
  try {
    const audio = await fetchLessonLevelAudio(props.lessonId, props.level, signal)
    state.value = { kind: 'ready', audio }
    selectedKind.value = pickTrack(audio.tracks, previousSpeed)?.kind ?? null
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') return
    state.value = { kind: 'error', message: error instanceof ApiError ? error.message : '讀不到音檔。' }
  }
}

/** 換課或換難度時回到起點：整課播放、第一句、沒有 A-B、沒有跟讀等待。 */
function resetPlayback() {
  mode.value = 'lesson'
  sentenceIndex.value = 0
  loopA.value = null
  loopB.value = null
  loopNote.value = null
  cancelShadowWait()
  shadowLast = -1
  duration.value = 0
  position.value = 0
  playing.value = false
  ended.value = false
}

const audio = computed(() => (state.value.kind === 'ready' ? state.value.audio : null))
const tracks = computed(() => audio.value?.tracks ?? [])

// ── 語速與口音 ─────────────────────────────────────────
const labels: Record<AudioTrack['kind'], string> = {
  slowest: '最慢',
  slower: '慢',
  'medium-american': '中速（北美）',
  'medium-british': '中速（英國）',
  medium: '中速',
  faster: '快',
  fastest: '最快',
}

/** 進度條下方的說明，例如「北美・中速」。 */
const descriptions: Record<AudioTrack['kind'], string> = {
  slowest: '最慢',
  slower: '慢速',
  'medium-american': '北美・中速',
  'medium-british': '英國・中速',
  medium: '中速',
  faster: '快速',
  fastest: '最快',
}

/** 換難度時盡量留在同一種語速；沒有就用北美中速，再沒有用中速或第一個。 */
function pickTrack(list: AudioTrack[], previousSpeed: AudioTrack['speed'] | undefined) {
  return (
    list.find((t) => t.speed === previousSpeed && t.kind !== 'medium-british') ??
    list.find((t) => t.kind === 'medium-american') ??
    list.find((t) => t.kind === 'medium') ??
    list[0]
  )
}

const selectedKind = ref<AudioTrack['kind'] | null>(null)
const selected = computed(() => tracks.value.find((t) => t.kind === selectedKind.value) ?? null)

// ── 播放方式：整課播放／逐句重播 ───────────────────────
type Mode = 'lesson' | 'sentence'
const mode = ref<Mode>('lesson')
const modes: { value: Mode; label: string }[] = [
  { value: 'lesson', label: '整課播放' },
  { value: 'sentence', label: '逐句重播' },
]

watch(mode, (value) => {
  // 兩種播放方式各有自己的音檔：換過去時，另一邊停下來
  if (value === 'sentence') {
    cancelShadowWait()
    audioEl.value?.pause()
  } else sentenceEl.value?.pause()
})

// ── 手機：收合／展開 ───────────────────────────────────
// 收合時只留播放方式、播放鍵、進度與逐句控制；語速、口音與開關在展開後才出現（桌機一律展開）。
const expanded = ref(false)

// ── 播放器（整課） ─────────────────────────────────────
const audioEl = ref<HTMLAudioElement>()
const playing = ref(false)
const ended = ref(false)
const duration = ref(0)
const position = ref(0)
const scrubbing = ref(false)
const playError = ref<string | null>(null)

watch(playing, (value) => emit('playing', value))

/**
 * 切換語速／口音、或從某句開始播放而音檔還沒載入時，載入好後要跳到的位置（比例）。
 * 各語速的長度不同，同一個秒數不是課文的同一處，所以都以比例記（ADR-0003）；A、B 點也一樣換算。
 */
let resume: { ratio: number; wasPlaying: boolean; loop: [number, number | null] | null } | null = null

watch(selectedKind, (_, previous) => {
  const el = audioEl.value
  if (previous === null || !el) return
  const ratio = duration.value > 0 ? Math.min(position.value / duration.value, 1) : 0
  const loop: [number, number | null] | null =
    loopA.value !== null && duration.value > 0
      ? [loopA.value / duration.value, loopB.value === null ? null : loopB.value / duration.value]
      : null
  resume = { ratio: ended.value ? 0 : ratio, wasPlaying: playing.value || shadowWait.value !== null, loop }
  cancelShadowWait()
  sentenceEl.value?.pause()
  sentenceIndex.value = 0
  shadowLast = -1
  playError.value = null
  duration.value = 0
  ended.value = false
  // :src 隨選擇改變，瀏覽器自動載入新音檔，載入好後在 onLoadedMetadata 接續
})

function onLoadedMetadata() {
  const el = audioEl.value
  if (!el) return
  duration.value = Number.isFinite(el.duration) ? el.duration : 0
  if (resume) {
    const { ratio, wasPlaying, loop } = resume
    resume = null
    if (loop) {
      loopA.value = loop[0] * duration.value
      loopB.value = loop[1] === null ? null : loop[1] * duration.value
    }
    el.currentTime = ratio * duration.value
    position.value = el.currentTime
    shadowLast = completedSentenceAt(ends.value, el.currentTime, duration.value)
    if (wasPlaying) void play()
  }
}

async function play() {
  const el = audioEl.value
  if (!el) return
  try {
    await el.play()
  } catch (error) {
    // 播放被中斷（例如剛好切換了音檔）不算錯誤
    if (error instanceof DOMException && error.name === 'AbortError') return
    playError.value = '這個音檔播放不了。換一種語速試試，或請管理員重新同步。'
  }
}

function toggle() {
  const el = audioEl.value
  if (!el) return
  if (shadowWait.value) {
    // 跟讀等待中按播放：不等了，直接接著播
    cancelShadowWait()
    if (ended.value) seekTo(0)
    void play()
    return
  }
  if (playing.value) el.pause()
  else {
    if (ended.value) seekTo(0)
    void play()
  }
}

function onTimeUpdate() {
  if (!scrubbing.value && audioEl.value) position.value = audioEl.value.currentTime
}

function onEnded() {
  // B 點就在音檔尾端時，播到底會先觸發 ended：有循環就回到 A 點繼續
  if (looping.value && audioEl.value) {
    seekTo(loopA.value ?? 0)
    void play()
    return
  }
  playing.value = false
  ended.value = true
  position.value = duration.value
  // 最後一句的句尾可能正好是音檔尾端；ended 會早於下一次 40 ms 檢查。
  if (hasTiming.value && shadowOn.value && mode.value === 'lesson') {
    const index = completedSentenceAt(ends.value, duration.value, duration.value)
    if (index >= 0 && index > shadowLast) startShadowWait(index)
  }
}

function seekTo(seconds: number) {
  const el = audioEl.value
  if (!el || duration.value <= 0) return
  const target = Math.min(Math.max(seconds, 0), duration.value)
  el.currentTime = target
  position.value = target
  if (target < duration.value) ended.value = false
  // 跳到別處後，跟讀從新位置那一句的句尾開始停
  shadowLast = completedSentenceAt(ends.value, target, duration.value)
}

function onSeekInput(event: Event) {
  cancelShadowWait()
  seekTo(Number((event.target as HTMLInputElement).value))
}

/** 播放鈕上按 ← → 快退／快進 5 秒（拖曳進度條有自己的方向鍵）。 */
function onPlayKeydown(event: KeyboardEvent) {
  if (event.key === 'ArrowLeft') skip(-5)
  else if (event.key === 'ArrowRight') skip(5)
  else return
  event.preventDefault()
}

function skip(seconds: number) {
  cancelShadowWait()
  seekTo(position.value + seconds)
}

function formatTime(seconds: number) {
  const whole = Math.max(0, Math.floor(seconds))
  return `${Math.floor(whole / 60)}:${String(whole % 60).padStart(2, '0')}`
}

/** A、B 點的時間：標記的是任意位置，所以多顯示 1 位小數（0:12.4）。 */
function formatPoint(seconds: number) {
  const tenths = Math.floor(Math.max(0, seconds) * 10)
  return `${Math.floor(tenths / 600)}:${String(Math.floor(tenths / 10) % 60).padStart(2, '0')}.${tenths % 10}`
}

const toggleLabel = computed(() => (playing.value ? '暫停' : ended.value ? '重播' : '播放'))
const valueText = computed(() => `${formatTime(position.value)}，共 ${formatTime(duration.value)}`)

// ── 課文亮句：有效時間軸 ───────────────────────────────
const highlightOn = computed({
  get: () => isHighlightOn(props.lessonId),
  set: (on) => setHighlightOn(props.lessonId, on),
})

const starts = computed(() => timingRatios(selected.value?.timing, props.sentences.length))
const hasTiming = computed(() => starts.value.length > 1)
watch(hasTiming, available => emit('timeline', available), { immediate: true })
const ends = computed(() => {
  const timing = selected.value?.timing
  return timing?.sentenceEnds?.map(s => s / timing.durationSeconds) ?? starts.value.slice(1)
})
watch(hasTiming, available => { cancelShadowWait(); shadowOn.value = false; sentenceIndex.value = 0; if (!available) mode.value = 'lesson' })
/** 依時間軸對應的句子；片頭與有明確句尾的空白不亮句。 */
const estimated = computed(() => {
  if (!hasTiming.value || mode.value !== 'lesson' || duration.value <= 0 || props.sentences.length === 0) return -1
  if (!playing.value && !shadowWait.value && (position.value <= 0 || ended.value)) return -1
  const index = sentenceAt(starts.value, position.value / duration.value)
  return index >= 0 && position.value / duration.value < ends.value[index] ? index : -1
})


/** 從課文的第 index 句開始播放（點課文的句子時由課程頁呼叫）。 */
function playFromSentence(index: number) {
  if (!hasTiming.value || index < 0 || index >= props.sentences.length || !selected.value) return
  mode.value = 'lesson'
  cancelShadowWait()
  const ratio = starts.value[index]
  void nextTick(() => {
    const el = audioEl.value
    if (!el) return
    if (duration.value > 0) {
      seekTo(ratio * duration.value)
      void play()
    } else {
      // 音檔還沒載入（例如剛換語速）：載入好後從這句開始播
      resume = { ratio, wasPlaying: true, loop: null }
    }
  })
}

defineExpose({ playFromSentence })

// ── A-B 循環 ───────────────────────────────────────────
// 原站沒有逐句時間軸，A、B 點由使用者在播放器上自己標記（單位：秒，記在目前音檔上）。
const loopA = ref<number | null>(null)
const loopB = ref<number | null>(null)
const loopNote = ref<string | null>(null)
/** A、B 都標記好了才會循環；只有 A 點時只是記號。 */
const looping = computed(() => loopA.value !== null && loopB.value !== null)
/** B 點至少要在 A 點之後這麼久，太短的區段沒辦法聽。 */
const MIN_LOOP_SECONDS = 0.5

function markA() {
  const el = audioEl.value
  if (!el || duration.value <= 0) return
  const at = el.currentTime
  // 新的 A 點不在原本的 B 點之前：舊的 B 點作廢，重新標記
  if (loopB.value !== null && at > loopB.value - MIN_LOOP_SECONDS) loopB.value = null
  loopA.value = at
  loopNote.value = null
}

function markB() {
  const el = audioEl.value
  if (!el || duration.value <= 0) return
  if (loopA.value === null) {
    loopNote.value = '先標記 A 點，再標記 B 點。'
    return
  }
  const at = el.currentTime
  if (at < loopA.value + MIN_LOOP_SECONDS) {
    loopNote.value = 'B 點要在 A 點之後，至少相隔半秒。'
    return
  }
  loopB.value = at
  loopNote.value = null
  cancelShadowWait()
  // 標記好就從 A 點開始循環（播放中接著播，暫停中停在 A 點等著按播放）
  seekTo(loopA.value)
}

function clearLoop() {
  loopA.value = null
  loopB.value = null
  loopNote.value = null
}

const percent = (seconds: number) => (duration.value > 0 ? `${Math.min(Math.max(seconds / duration.value, 0), 1) * 100}%` : '0%')

const loopText = computed(() => {
  if (loopA.value === null) return 'A-B 循環：播到想練的段落開頭按「A 點」，到結尾按「B 點」，這一段就會重複播放。'
  if (loopB.value === null) return `A 點 ${formatPoint(loopA.value)}。播到段落結尾，再按「B 點」。`
  return `循環中：A ${formatPoint(loopA.value)} → B ${formatPoint(loopB.value)}`
})

// ── 跟讀模式 ───────────────────────────────────────────
// 依時間軸的句尾暫停，留下句長加 1 秒的時間跟讀，再接著播。
const shadowOn = ref(false)
/** 正在等使用者跟讀的句子與剩下的時間。 */
const shadowWait = ref<{ index: number; seconds: number } | null>(null)
let shadowTimer: number | undefined
let shadowTick: number | undefined
/** 已經停過的句子：同一句不重複停（倒退重聽後會再停一次）。 */
let shadowLast = -1

function cancelShadowWait() {
  if (shadowTimer !== undefined) window.clearTimeout(shadowTimer)
  if (shadowTick !== undefined) window.clearInterval(shadowTick)
  shadowTimer = undefined
  shadowTick = undefined
  shadowWait.value = null
}

function startShadowWait(index: number) {
  const el = audioEl.value
  if (!el) return
  const seconds = shadowWaitSeconds(starts.value[index], ends.value[index], duration.value)
  shadowLast = index
  el.pause()
  shadowWait.value = { index, seconds: Math.ceil(seconds) }
  shadowTick = window.setInterval(() => {
    if (shadowWait.value && shadowWait.value.seconds > 1) shadowWait.value = { ...shadowWait.value, seconds: shadowWait.value.seconds - 1 }
  }, 1000)
  shadowTimer = window.setTimeout(() => {
    cancelShadowWait()
    if (!ended.value) void play()
  }, seconds * 1000)
}

watch(shadowOn, (on) => {
  shadowLast = completedSentenceAt(ends.value, audioEl.value?.currentTime ?? position.value, duration.value)
  if (!on) cancelShadowWait()
})

const shadowText = computed(() => {
  if (!shadowOn.value || !hasTiming.value) return ''
  if (shadowWait.value) return `換你唸第 ${shadowWait.value.index + 1} 句，${shadowWait.value.seconds} 秒後接著播。`
  return '每播完一句會停一下，讓你跟著唸。'
})

// 課文亮句：跟讀等待時仍標著剛播完、要跟著唸的那一句（要放在 shadowWait 宣告之後）
watch(
  () => (highlightOn.value ? (mode.value === 'sentence' && hasTiming.value && sentencePlaying.value ? sentenceIndex.value : shadowWait.value?.index ?? estimated.value) : -1),
  (index) => emit('current', index),
  { immediate: true },
)

// ── 播放中每 40 ms 檢查：A-B 循環與跟讀 ─────────────────
// 不用 timeupdate：它約每 250 ms 才觸發一次，B 點或句尾會被越過一小段。
let watchTimer: number | undefined
function stopWatch() {
  if (watchTimer !== undefined) window.clearInterval(watchTimer)
  watchTimer = undefined
}

watch([playing, looping, shadowOn], ([isPlaying, isLooping, isShadow]) => {
  stopWatch()
  if (!isPlaying || (!isLooping && !isShadow)) return
  watchTimer = window.setInterval(() => {
    const el = audioEl.value
    if (!el) return
    if (loopA.value !== null && loopB.value !== null && el.currentTime >= loopB.value) {
      el.currentTime = loopA.value
      position.value = loopA.value
      shadowLast = completedSentenceAt(ends.value, loopA.value, duration.value)
      return
    }
    if (hasTiming.value && shadowOn.value && mode.value === 'lesson' && duration.value > 0) {
      const index = completedSentenceAt(ends.value, el.currentTime, duration.value)
      if (index >= 0 && index > shadowLast) {
        position.value = el.currentTime
        startShadowWait(index)
      }
    }
  }, 40)
})

// ── 逐句重播 ───────────────────────────────────────────
const sentenceEl = ref<HTMLAudioElement>()
const replayButton = ref<HTMLButtonElement>()
const sentenceIndex = ref(0)
const sentencePlaying = ref(false)
watch(sentencePlaying, value => emit('playing', value || playing.value))
const sentenceEnded = ref(false)
const sentenceError = ref<string | null>(null)

const sentence = computed(() => alignedSentences.value[sentenceIndex.value] ?? null)
const sentenceLabel = computed(() => (sentencePlaying.value ? '暫停' : sentenceEnded.value ? '重播這一句' : '播放這一句'))

async function playSentence() {
  const el = sentenceEl.value
  if (!el) return
  try {
    if (hasTiming.value) {
      if (el.readyState < 1) await new Promise<void>(resolve => el.addEventListener('loadedmetadata', () => resolve(), { once: true }))
      const start = starts.value[sentenceIndex.value] * el.duration
      const end = ends.value[sentenceIndex.value] * el.duration
      if (el.currentTime < start || el.currentTime >= end) el.currentTime = start
    }
    await el.play()
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') return
    sentenceError.value = '這一句的音檔播放不了。請管理員在排程管理頁再同步一次。'
  }
}

function toggleSentence() {
  const el = sentenceEl.value
  if (!el) return
  if (sentencePlaying.value) el.pause()
  else {
    if (sentenceEnded.value) el.currentTime = 0
    void playSentence()
  }
}

/** 重播目前這一句：回到句首重新播。 */
function replaySentence() {
  const el = sentenceEl.value
  if (!el) return
  el.currentTime = 0
  void playSentence()
}

function onSentenceTimeUpdate() {
  const el = sentenceEl.value
  if (hasTiming.value && el && completedSentenceAt(ends.value, el.currentTime, el.duration) >= sentenceIndex.value) {
    el.pause()
    sentenceEnded.value = true
  }
}

/** 跳到另一句並直接播放；到了頭尾，原本的按鈕會變成停用，焦點交給「重播這一句」，鍵盤操作不會掉到頁面最上面。 */
async function goToSentence(index: number) {
  if (index < 0 || index >= alignedSentences.value.length) return
  sentenceIndex.value = index
  sentenceEnded.value = false
  sentenceError.value = null
  await nextTick()
  if (document.activeElement === document.body || (document.activeElement as HTMLButtonElement | null)?.disabled) {
    replayButton.value?.focus()
  }
  void playSentence()
}

// 換課、或換難度（各難度有自己的音檔）都重新載入音檔清單；要放在 selected 宣告之後，立即執行時才讀得到它
watch([() => props.lessonId, () => props.level], load, { immediate: true })

onBeforeUnmount(() => {
  controller?.abort()
  stopWatch()
  cancelShadowWait()
  audioEl.value?.pause()
  sentenceEl.value?.pause()
})
</script>

<template>
  <section class="player" :class="{ 'is-expanded': expanded, 'is-playing': playing || sentencePlaying }" aria-labelledby="player-title">
    <button
      class="dock-handle"
      type="button"
      :aria-expanded="expanded"
      aria-controls="player-more"
      @click="expanded = !expanded"
    >
      <i aria-hidden="true"></i>
      <span class="visually-hidden">{{ expanded ? '收合播放器' : '展開播放器' }}</span>
    </button>

    <h2 id="player-title" class="player-title">
      <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 14v-2a8 8 0 0 1 16 0v2M4 14h3v6H5a1 1 0 0 1-1-1v-5Zm16 0h-3v6h2a1 1 0 0 0 1-1v-5Z" /></svg>
      聽這一課
      <span v-if="audio" class="level-note">難度 {{ audio.level }}</span>
    </h2>

    <div v-if="state.kind === 'loading'" class="skeleton" role="status">
      <span class="visually-hidden">正在載入音檔…</span>
      <i></i>
    </div>

    <div v-else-if="state.kind === 'error'" class="player-note" role="alert">
      <p>{{ state.message }}</p>
      <button class="btn btn-ghost" type="button" @click="load">重新載入</button>
    </div>

    <template v-else-if="audio">
      <p v-if="audio.status === 'Pending'" class="player-note">音檔還沒有下載，下次同步時會下載到本機。</p>

      <p v-else-if="tracks.length === 0 && audio.status === 'Ready'" class="player-note">
        原站沒有提供難度 {{ audio.level }} 的音檔。換一個難度試試。
      </p>

      <div v-else-if="tracks.length === 0" class="player-note">
        <p>音檔沒有下載成功，暫時不能聽。請管理員在排程管理頁再同步一次。</p>
        <details v-if="audio.error">
          <summary>失敗原因（給維護者）</summary>
          <p class="reason">{{ audio.error }}</p>
        </details>
      </div>

      <template v-else>
        <fieldset v-if="alignedSentences.length > 0" class="seg">
          <legend class="visually-hidden">播放方式</legend>
          <label v-for="m in modes" :key="m.value">
            <input v-model="mode" type="radio" name="play-mode" :value="m.value" />
            <span>{{ m.label }}</span>
          </label>
        </fieldset>

        <!-- 整課播放 -->
        <template v-if="mode === 'lesson'">
          <div class="player-top">
            <button class="play" type="button" :aria-label="toggleLabel" @click="toggle" @keydown="onPlayKeydown">
              <svg v-if="playing" viewBox="0 0 24 24" aria-hidden="true"><path d="M7 5h3.5v14H7zM13.5 5H17v14h-3.5z" /></svg>
              <svg v-else-if="ended" viewBox="0 0 24 24" aria-hidden="true">
                <path d="M5 12a7 7 0 1 0 2.3-5.2M5 4.5V9h4.5" fill="none" stroke="currentColor" stroke-width="2.25" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
              <svg v-else viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5.5v13l11-6.5z" /></svg>
            </button>

            <div class="scrub">
              <div class="seek-wrap">
                <span
                  v-if="loopA !== null"
                  class="loop-band"
                  :class="{ 'is-open': loopB === null }"
                  :style="{ '--a': percent(loopA), '--b': loopB === null ? percent(loopA) : percent(loopB) }"
                  aria-hidden="true"
                ></span>
                <input
                  class="seek"
                  type="range"
                  min="0"
                  :max="duration || 0"
                  step="1"
                  :value="position"
                  :disabled="duration <= 0"
                  aria-label="播放進度"
                  :aria-valuetext="valueText"
                  :style="{ '--filled': duration > 0 ? `${Math.min(position / duration, 1) * 100}%` : '0%' }"
                  @input="onSeekInput"
                  @pointerdown="scrubbing = true"
                  @pointerup="scrubbing = false"
                  @pointercancel="scrubbing = false"
                />
              </div>
              <p class="times">
                <span aria-hidden="true">{{ formatTime(position) }}</span>
                <span v-if="selected">{{ descriptions[selected.kind] }}</span>
                <span aria-hidden="true">{{ formatTime(duration) }}</span>
              </p>
            </div>
          </div>

          <p v-if="playError" class="player-note play-error" role="alert">{{ playError }}</p>
          <p v-if="shadowText" class="shadow-status" :class="{ 'is-waiting': shadowWait }" role="status">{{ shadowText }}</p>

          <div class="ab" :class="{ 'has-loop': loopA !== null }" role="group" aria-label="A-B 循環">
            <button class="icon-btn" type="button" aria-label="倒退 5 秒" :disabled="duration <= 0" @click="skip(-5)">
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 12a8 8 0 1 0 2.6-5.9M4 4v4.5h4.5" /><text x="12" y="15.5" text-anchor="middle">5</text></svg>
            </button>
            <button class="icon-btn" type="button" aria-label="快轉 5 秒" :disabled="duration <= 0" @click="skip(5)">
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 12a8 8 0 1 1-2.6-5.9M20 4v4.5h-4.5" /><text x="12" y="15.5" text-anchor="middle">5</text></svg>
            </button>
            <div class="ab-actions">
              <button class="ab-btn" :class="{ 'is-set': loopA !== null }" type="button" aria-label="標記 A 點" :disabled="duration <= 0" @click="markA">A 點</button>
              <button class="ab-btn" :class="{ 'is-set': loopB !== null }" type="button" aria-label="標記 B 點" :disabled="duration <= 0" @click="markB">B 點</button>
              <button class="text-btn" type="button" aria-label="清除 A-B" :disabled="loopA === null" @click="clearLoop">清除</button>
            </div>
            <p class="ab-status" :class="{ 'is-looping': looping, 'is-idle': loopA === null && !loopNote }" role="status">{{ loopNote ?? loopText }}</p>
          </div>
        </template>

        <!-- 逐句重播：依時間軸切分目前課文 -->
        <template v-else-if="sentence">
          <div class="player-top">
            <button class="play" type="button" :aria-label="sentenceLabel" @click="toggleSentence">
              <svg v-if="sentencePlaying" viewBox="0 0 24 24" aria-hidden="true"><path d="M7 5h3.5v14H7zM13.5 5H17v14h-3.5z" /></svg>
              <svg v-else-if="sentenceEnded" viewBox="0 0 24 24" aria-hidden="true">
                <path d="M5 12a7 7 0 1 0 2.3-5.2M5 4.5V9h4.5" fill="none" stroke="currentColor" stroke-width="2.25" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
              <svg v-else viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5.5v13l11-6.5z" /></svg>
            </button>
            <p v-if="highlightOn" class="sentence-text" lang="en">{{ sentence.text }}</p>
            <p v-else class="sentence-text is-off">「課文亮句」已關閉：只聽不看。</p>
          </div>

          <p v-if="sentenceError" class="player-note play-error" role="alert">{{ sentenceError }}</p>

          <div class="sentence-bar" role="group" aria-label="逐句控制">
            <button class="icon-btn" type="button" aria-label="上一句" :disabled="sentenceIndex === 0" @click="goToSentence(sentenceIndex - 1)">
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 5v14M18 5l-8 7 8 7z" /></svg>
            </button>
            <p class="count" role="status">第 <b>{{ sentenceIndex + 1 }}</b> / {{ alignedSentences.length }} 句</p>
            <button ref="replayButton" class="icon-btn replay" type="button" aria-label="重播這一句" title="重播這一句" @click="replaySentence">
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M17 2l3 3-3 3M4 11V9a4 4 0 0 1 4-4h12M7 22l-3-3 3-3M20 13v2a4 4 0 0 1-4 4H4" /></svg>
            </button>
            <button class="icon-btn" type="button" aria-label="下一句" :disabled="sentenceIndex >= alignedSentences.length - 1" @click="goToSentence(sentenceIndex + 1)">
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M17 5v14M6 5l8 7-8 7z" /></svg>
            </button>
          </div>
          <p class="hint more-only">依時間軸重播目前課文，一次一句。</p>
        </template>

        <div id="player-more" class="more">
          <fieldset v-if="mode === 'lesson'" class="speeds">
            <legend>語速與口音</legend>
            <div class="speed-grid">
              <label v-for="t in tracks" :key="t.kind" class="speed-option">
                <input v-model="selectedKind" type="radio" name="audio-kind" :value="t.kind" />
                <span>{{ labels[t.kind] }}</span>
              </label>
            </div>
          </fieldset>

          <div v-if="hasTiming" class="switches">
            <button class="switch" type="button" role="switch" :disabled="mode === 'lesson' && !hasTiming" :aria-checked="highlightOn && (mode === 'sentence' || hasTiming)" @click="highlightOn = !highlightOn">
              <span>課文亮句</span><i aria-hidden="true"></i>
            </button>
            <button v-if="mode === 'lesson'" class="switch" type="button" role="switch" :disabled="!hasTiming" :aria-checked="shadowOn && hasTiming" @click="shadowOn = !shadowOn">
              <span>跟讀模式</span><i aria-hidden="true"></i>
            </button>
          </div>

          <p v-if="mode === 'lesson'" class="hint">
            換語速會從同一個進度接著播，A、B 點也照比例換算。{{ hasTiming ? '已對齊時間軸：點課文可從該句播放，也可以開啟跟讀。' : '這個口音尚未對齊，暫不提供亮句、點句播放、逐句重播與跟讀。' }}
          </p>
          <p v-if="audio.status === 'Failed'" class="hint">有部分音檔沒有下載成功，只列出已下載的；請管理員在排程管理頁再同步一次。</p>
        </div>
      </template>

      <audio
        v-if="selected"
        ref="audioEl"
        class="visually-hidden"
        :src="selected.url"
        preload="metadata"
        @loadedmetadata="onLoadedMetadata"
        @durationchange="duration = Number.isFinite(audioEl?.duration) ? (audioEl?.duration ?? 0) : 0"
        @timeupdate="onTimeUpdate"
        @play="playing = true; ended = false; playError = null"
        @pause="playing = false"
        @ended="onEnded"
        @error="playError = '這個音檔播放不了。換一種語速試試，或請管理員重新同步。'"
      ></audio>
      <audio
        v-if="mode === 'sentence' && sentence"
        ref="sentenceEl"
        class="visually-hidden"
        :src="sentence.audioUrl"
        preload="auto"
        @play="sentencePlaying = true; sentenceEnded = false; sentenceError = null"
        @pause="sentencePlaying = false"
        @timeupdate="onSentenceTimeUpdate"
        @ended="sentencePlaying = false; sentenceEnded = true"
        @error="sentenceError = '這一句的音檔播放不了。請管理員在排程管理頁再同步一次。'"
      ></audio>
    </template>
  </section>
</template>

<style scoped>
.player {
  display: grid;
  gap: 14px;
  min-width: 0;
  padding: 18px;
  border-radius: var(--radius-card);
  background: var(--surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow);
}

.player > * {
  min-width: 0;
}

.dock-handle {
  display: none;
}

.player-title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 15px;
  font-weight: 600;
  color: var(--text);
}

.player-title svg {
  width: 20px;
  height: 20px;
  fill: none;
  stroke: var(--primary);
  stroke-width: 1.8;
  stroke-linejoin: round;
}

.level-note {
  margin-left: auto;
  font-size: var(--text-caption);
  font-weight: 400;
  color: var(--muted);
}

.player-note {
  display: grid;
  gap: 8px;
  justify-items: start;
  font-size: var(--text-small);
  color: var(--muted);
}

.reason {
  font-size: var(--text-caption);
  overflow-wrap: anywhere;
}

/* 播放方式：分段選擇（膠囊底，選中的那段是白底綠框） */
.seg {
  display: flex;
  gap: 4px;
  margin: 0;
  padding: 4px;
  border: 0;
  border-radius: 12px;
  background: color-mix(in srgb, var(--cream) 70%, var(--surface));
}

.seg label {
  position: relative;
  flex: 1;
}

.seg input {
  position: absolute;
  inset: 0;
  margin: 0;
  opacity: 0;
  cursor: pointer;
}

.seg span {
  display: grid;
  place-items: center;
  min-height: 40px;
  border: 1px solid transparent;
  border-radius: 9px;
  font-size: 15px;
  font-weight: 600;
  color: var(--muted);
  transition: background-color 150ms ease-out, color 150ms ease-out;
}

.seg input:checked + span {
  background: var(--surface);
  border-color: var(--primary);
  color: var(--primary-ink);
}

.seg input:focus-visible + span {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

/* 播放鍵與進度 */
.player-top {
  display: flex;
  align-items: center;
  gap: 14px;
}

.play {
  display: grid;
  flex: none;
  place-items: center;
  width: 56px;
  height: 56px;
  border: 0;
  border-radius: 50%;
  background: var(--primary-button);
  color: var(--primary-button-text);
  box-shadow: var(--shadow-hover);
  cursor: pointer;
  transition: transform 150ms cubic-bezier(0.22, 1, 0.36, 1);
}

.play svg {
  width: 24px;
  height: 24px;
  fill: currentColor;
}

.play:active {
  transform: scale(0.96);
}

.play:focus-visible {
  outline: 3px solid var(--primary);
  outline-offset: 3px;
}

.scrub {
  flex: 1;
  min-width: 0;
}

.seek-wrap {
  position: relative;
}

.loop-band {
  position: absolute;
  left: var(--a);
  width: calc(var(--b) - var(--a));
  top: 50%;
  height: 12px;
  margin-top: -6px;
  border-radius: 6px;
  background: var(--warm-accent);
  opacity: 0.6;
  pointer-events: none;
}

.loop-band.is-open {
  width: 4px;
  margin-left: -2px;
}

.seek {
  position: relative;
  appearance: none;
  width: 100%;
  height: 32px;
  margin: 0;
  background: transparent;
  cursor: pointer;
}

.seek:disabled {
  cursor: not-allowed;
  opacity: 0.5;
}

.seek::-webkit-slider-runnable-track {
  height: 6px;
  border-radius: 6px;
  background: linear-gradient(to right, var(--primary) var(--filled), var(--primary-light) var(--filled));
}

.seek::-moz-range-track {
  height: 6px;
  border-radius: 6px;
  background: var(--primary-light);
}

.seek::-moz-range-progress {
  height: 6px;
  border-radius: 6px;
  background: var(--primary);
}

.seek::-webkit-slider-thumb {
  appearance: none;
  width: 18px;
  height: 18px;
  margin-top: -6px;
  border: 3px solid var(--primary-button);
  border-radius: 50%;
  background: var(--surface);
  box-shadow: var(--shadow);
}

.seek::-moz-range-thumb {
  width: 12px;
  height: 12px;
  border: 3px solid var(--primary-button);
  border-radius: 50%;
  background: var(--surface);
}

.seek:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
  border-radius: 6px;
}

.times {
  display: flex;
  justify-content: space-between;
  gap: 8px;
  font-size: 12.5px;
  color: var(--muted);
  font-variant-numeric: tabular-nums;
}

.play-error {
  color: var(--danger);
}

.shadow-status {
  padding: 8px 12px;
  border-radius: var(--radius-control);
  background: var(--primary-light);
  color: var(--primary-ink);
  font-size: var(--text-small);
}

.shadow-status.is-waiting {
  background: var(--warm-accent-light);
  color: var(--warm-ink);
  font-weight: 600;
}

/* A-B 循環列 */
.ab {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}

.ab-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.icon-btn {
  display: grid;
  place-items: center;
  width: 44px;
  height: 44px;
  border: 0;
  border-radius: var(--radius-control);
  background: transparent;
  color: var(--primary-ink);
  cursor: pointer;
}

.icon-btn svg {
  width: 22px;
  height: 22px;
  fill: none;
  stroke: currentColor;
  stroke-width: 1.8;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.icon-btn text {
  fill: currentColor;
  stroke: none;
  font-size: 8px;
  font-weight: 700;
}

.icon-btn:disabled,
.ab-btn:disabled,
.text-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

@media (hover: hover) {
  .icon-btn:not(:disabled):hover {
    background: var(--primary-light);
  }
}

.ab-btn {
  min-height: 44px;
  padding: 0 14px;
  border: 1px solid var(--border);
  border-radius: var(--radius-control);
  background: var(--surface);
  color: var(--text);
  font: inherit;
  font-size: 14.5px;
  font-weight: 600;
  cursor: pointer;
}

.ab-btn.is-set {
  background: var(--warm-accent-light);
  border-color: var(--warm-accent);
  color: var(--warm-ink);
}

.text-btn {
  min-height: 44px;
  padding: 0 10px;
  border: 0;
  background: none;
  color: var(--primary-ink);
  font: inherit;
  font-size: 14.5px;
  font-weight: 600;
  cursor: pointer;
}

.ab-status {
  width: 100%;
  font-size: var(--text-caption);
  color: var(--muted);
  line-height: 1.5;
}

.ab-status.is-looping {
  color: var(--warm-ink);
  font-weight: 600;
}

/* 逐句重播 */
.sentence-text {
  flex: 1;
  min-width: 0;
  font-size: 15px;
  line-height: 1.6;
  color: var(--text);
}

.sentence-text.is-off {
  color: var(--muted);
  font-size: var(--text-small);
}

.sentence-bar {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 6px;
  border: 0;
  border-radius: 14px;
  background: color-mix(in srgb, var(--cream) 70%, var(--surface));
}

.sentence-bar .count {
  flex: 1;
  text-align: center;
  font-size: var(--text-small);
  color: var(--muted);
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.sentence-bar .count b {
  color: var(--text);
}

.icon-btn.replay svg {
  fill: none;
  stroke: currentColor;
  stroke-width: 1.8;
  stroke-linecap: round;
  stroke-linejoin: round;
}

/* 展開區：語速與口音、開關、說明 */
.more {
  display: grid;
  gap: 14px;
}

.speeds {
  margin: 0;
  padding: 0;
  border: 0;
}

.speeds legend {
  margin-bottom: 8px;
  padding: 0;
  font-size: var(--text-caption);
  color: var(--muted);
}

.speed-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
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
  min-height: 44px;
  padding: 4px 6px;
  border: 1px solid var(--border);
  border-radius: var(--radius-pill);
  background: var(--surface);
  font-size: 13.5px;
  font-weight: 600;
  text-align: center;
  line-height: 1.3;
  transition: background-color 150ms ease-out, color 150ms ease-out, border-color 150ms ease-out;
}

@media (hover: hover) {
  .speed-option input:hover + span {
    border-color: var(--primary);
  }
}

.speed-option input:checked + span {
  background: var(--primary-light);
  border-color: var(--primary);
  color: var(--primary-ink);
}

.speed-option input:focus-visible + span {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

.switches {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 20px;
}

.switch {
  display: inline-flex;
  align-items: center;
  gap: 10px;
  min-height: 44px;
  padding: 0;
  border: 0;
  background: none;
  color: var(--text);
  font: inherit;
  font-size: 14.5px;
  font-weight: 600;
  cursor: pointer;
}

.switch i {
  position: relative;
  width: 42px;
  height: 24px;
  border-radius: 12px;
  background: var(--border);
  transition: background-color 150ms ease-out;
}

.switch i::after {
  content: '';
  position: absolute;
  top: 3px;
  left: 3px;
  width: 18px;
  height: 18px;
  border-radius: 50%;
  background: var(--surface);
  box-shadow: 0 1px 2px #0003;
  transition: transform 150ms ease-out;
}

.switch[aria-checked='true'] i {
  background: var(--primary-button);
}

.switch[aria-checked='true'] i::after {
  transform: translateX(18px);
}

.switch:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
  border-radius: 6px;
}

.hint {
  font-size: var(--text-caption);
  line-height: 1.55;
  color: var(--muted);
}

/* 手機：貼在畫面底部，預設收合；把手展開後才看到語速、開關與說明 */
@media (max-width: 899px) {
  .player {
    gap: 10px;
    padding: 6px 14px 14px;
    box-shadow: var(--shadow-popup);
  }

  .dock-handle {
    display: grid;
    place-items: center;
    justify-self: center;
    width: 64px;
    height: 24px;
    padding: 0;
    border: 0;
    background: none;
    cursor: pointer;
  }

  .dock-handle i {
    width: 36px;
    height: 4px;
    border-radius: 4px;
    background: var(--border);
  }

  .dock-handle:focus-visible {
    outline: 2px solid var(--primary-ink);
    border-radius: 6px;
  }

  .player-title {
    display: none;
  }

  .play {
    width: 48px;
    height: 48px;
  }

  /* 收合：A-B 列也收起來（已標記 A 點時才留著，循環中隨時可以清除） */
  .player:not(.is-expanded) .more,
  .player:not(.is-expanded) .more-only,
  .player:not(.is-expanded) .ab:not(.has-loop),
  .player:not(.is-expanded) .ab-status.is-idle {
    display: none;
  }

  .player.is-expanded {
    max-height: min(70dvh, 560px);
    overflow-y: auto;
  }
}

@media (prefers-reduced-motion: reduce) {
  .seg span,
  .switch i,
  .switch i::after,
  .speed-option span,
  .play {
    transition: none;
  }
}
</style>
