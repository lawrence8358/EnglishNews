export type HealthStatus = {
  status: 'ok' | 'degraded'
  database: 'ok' | 'error'
  worker: 'running' | 'stopped'
  version: string
}

export type Member = { id: number; name: string; avatarIndex?: number }

/** API 回傳的錯誤：`code` 給程式判斷，`message` 是可以直接顯示給家人看的繁體中文。 */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
  ) {
    super(message)
    this.name = 'ApiError'
  }
}

/**
 * 個人資料端點（/api/me*）回 401 代表沒有通過 PIN 驗證（沒進站、登入失效、成員被刪除…）。
 * 由應用程式註冊處理方式（清掉目前成員並導向成員選擇），這裡不直接依賴路由。
 */
let onUnauthorized: (() => void) | undefined
export function setUnauthorizedHandler(handler: () => void) {
  onUnauthorized = handler
}

/** 管理端點（/api/admin/*、/api/sync*）回 401：管理員登入失效了，由應用程式導向管理員登入。 */
let onAdminUnauthorized: (() => void) | undefined
export function setAdminUnauthorizedHandler(handler: () => void) {
  onAdminUnauthorized = handler
}
export function notifyAdminUnauthorized() {
  onAdminUnauthorized?.()
}

/**
 * handleUnauthorized：收到 401 時要不要回到登入流程。不指定時只有個人資料與管理端點會；
 * false 由呼叫端自己處理，true 讓其他端點（例如課程內容）也導向成員選擇。
 */
type CallOptions = { body?: unknown; signal?: AbortSignal; handleUnauthorized?: boolean; accept?: string }

/** 送出請求；成功時回傳原始回應，失敗時丟出 ApiError（取消時丟出 AbortError）。 */
async function send(method: string, url: string, options: CallOptions): Promise<Response> {
  let response: Response
  try {
    response = await fetch(url, {
      method,
      signal: options.signal,
      headers: {
        Accept: options.accept ?? 'application/json',
        ...(options.body !== undefined ? { 'Content-Type': 'application/json' } : {}),
      },
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(0, 'network', '連不上網站，請確認網站主機已啟動後再試一次。')
  }

  if (response.ok) return response

  if (response.status === 401 && options.handleUnauthorized !== false) {
    if (url.startsWith('/api/admin/')) onAdminUnauthorized?.()
    else if (options.handleUnauthorized || url.startsWith('/api/me')) onUnauthorized?.()
  }
  let code = 'http'
  let message = `網站回應異常（${response.status}），請稍後再試。`
  try {
    const body = (await response.json()) as Partial<{ code: string; message: string }>
    if (body.code) code = body.code
    if (body.message) message = body.message
  } catch {
    // 沒有 JSON 內容時使用預設訊息
  }
  throw new ApiError(response.status, code, message)
}

export async function call<T>(method: string, url: string, options: CallOptions = {}): Promise<T> {
  const response = await send(method, url, options)
  return (response.status === 204 ? undefined : await response.json()) as T
}

/**
 * 呼叫 GET /api/health。
 * 服務降級時 API 回 503 但仍帶有各元件狀態，這裡照樣回傳給畫面顯示；
 * 只有連不上或回傳格式不對時才丟出錯誤。
 */
export async function fetchHealth(signal?: AbortSignal): Promise<HealthStatus> {
  const response = await fetch('/api/health', { signal, headers: { Accept: 'application/json' } })
  if (response.status !== 200 && response.status !== 503) {
    throw new Error(`API 回應 ${response.status}`)
  }
  const body = (await response.json()) as Partial<HealthStatus>
  if (!body.status || !body.database || !body.worker) {
    throw new Error('API 回傳格式不正確')
  }
  return body as HealthStatus
}

// 家庭成員
export const listMembers = (signal?: AbortSignal) => call<Member[]>('GET', '/api/members', { signal })
export const createMember = (name: string, pin: string) => call<Member>('POST', '/api/members', { body: { name, pin } })
export const signIn = (memberId: number, pin: string) => call<Member>('POST', '/api/session', { body: { memberId, pin } })
export const signOut = () => call<void>('DELETE', '/api/session')

/** 目前通過 PIN 驗證的成員；沒有就回 null（不觸發自動導向，由呼叫端決定）。 */
export async function fetchMe(signal?: AbortSignal): Promise<Member | null> {
  try {
    return await call<Member>('GET', '/api/me', { signal, handleUnauthorized: false })
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return null
    throw error
  }
}

export const renameMe = (name: string) => call<Member>('PUT', '/api/me', { body: { name } })
export const changePin = (oldPin: string, newPin: string) => call<void>('POST', '/api/me/pin', { body: { oldPin, newPin } })
export const deleteMe = (pin: string) => call<void>('DELETE', '/api/me', { body: { pin } })

export type LessonSummary = {
  id: number; date: string; slug: string; title: string; summary: string
  difficulty: 'Easier' | 'Harder'; isFavorite: boolean; progress: number
  imageUrl?: string | null
}
export const listLessons = (query: URLSearchParams, signal?: AbortSignal) =>
  call<LessonSummary[]>('GET', `/api/me/lessons?${query}`, { signal })
export const setLessonFavorite = (id: number, favorite: boolean) =>
  call<void>(favorite ? 'PUT' : 'DELETE', `/api/me/lessons/${id}/favorite`)

/** 課程頁標頭與難度切換需要的資訊。contentStatus 為 Failed 時 contentError 是失敗原因。 */
export type LessonDetail = {
  id: number
  date: string
  slug: string
  title: string
  summary: string
  difficulty: 'Easier' | 'Harder'
  levels: number[]
  defaultLevel: number
  contentStatus: 'Ready' | 'Pending' | 'Failed'
  contentError: string | null
}

/** 課文中標出的本課單字：start（含）到 end（不含）是句子內的字元位置，word 是單字表的條目。 */
export type VocabularyMark = { start: number; end: number; word: string }

/** 某個難度的課文：段落、每段切好的句子，以及每句標出的本課單字（marks[i] 對應 sentences[i]）。 */
export type LessonLevel = {
  level: number
  wordCount: number
  paragraphs: { sentences: string[]; marks: VocabularyMark[][] }[]
}

export const fetchLesson = (id: number, signal?: AbortSignal) => call<LessonDetail>('GET', `/api/lessons/${id}`, { signal })
export const fetchLessonLevel = (id: number, level: number, signal?: AbortSignal) =>
  call<LessonLevel>('GET', `/api/lessons/${id}/levels/${level}`, { signal })

/** 從 Content-Disposition 取出附件檔名：優先用 filename*（UTF-8 編碼），再用 filename；讀不到回 null。 */
function attachmentFileName(header: string | null): string | null {
  const encoded = header?.match(/filename\*=UTF-8''([^;]+)/i)?.[1]
  if (encoded) {
    try {
      return decodeURIComponent(encoded.trim())
    } catch {
      // 編碼不正確時改用 filename
    }
  }
  return header?.match(/filename="?([^";]+)"?/i)?.[1].trim() ?? null
}

/**
 * 產生並取得課文筆記單（PDF）；檔名由伺服器決定。
 * 成員或管理員都能取得，所以 401 代表兩種身分都沒有：導向成員選擇（那裡也有管理員登入的入口）。
 */
export async function fetchLessonNoteSheet(id: number, level: number, signal?: AbortSignal) {
  const response = await send('GET', `/api/lessons/${id}/levels/${level}/note-sheet`, {
    signal,
    accept: 'application/pdf',
    handleUnauthorized: true,
  })
  const fileName = attachmentFileName(response.headers.get('Content-Disposition')) ?? `note-sheet-${id}-level-${level}.pdf`
  return { blob: await response.blob(), fileName }
}

export type LessonVocabulary = {
  status: 'Pending' | 'Ready' | 'Missing' | 'Failed'
  error: string | null
  entries: { word: string; definition: string | null; example: string | null }[]
}
export const fetchLessonVocabulary = (id: number, signal?: AbortSignal) =>
  call<LessonVocabulary>('GET', `/api/lessons/${id}/vocabulary`, { signal })

/** 我的單字卡：加入當下單字表的快照（意思是原站提供的英文解釋）。 */
export type Flashcard = {
  id: number
  lessonId: number
  word: string
  definition: string | null
  example: string | null
  createdAt: string
  /** 下次複習時間（ISO 時間）；新加入的卡馬上到期。 */
  dueAt: string
  /** 目前的複習間隔（天）；0 表示還沒記得過，或剛忘記、今天要再複習。 */
  intervalDays: number
  repetitions: number
  lapses: number
  lastReviewedAt: string | null
}
export const listLessonFlashcards = (lessonId: number, signal?: AbortSignal) =>
  call<Flashcard[]>('GET', `/api/me/flashcards?lessonId=${lessonId}`, { signal })
/** 加入單字卡；重複加入是冪等的（回傳既有的卡）。 */
export const addFlashcard = (lessonId: number, word: string) =>
  call<Flashcard>('POST', `/api/me/lessons/${lessonId}/flashcards`, { body: { word } })

/** 今天的單字卡複習：cards 是今天到期的卡；沒有到期的卡時 nextDueAt 是最近一張的下次到期時間（沒有任何單字卡為 null）。 */
export type FlashcardReview = { dueCount: number; totalCount: number; nextDueAt: string | null; cards: Flashcard[]; intervals: Record<number, Record<string, number>> }
export const fetchFlashcardReview = (signal?: AbortSignal) => call<FlashcardReview>('GET', '/api/me/flashcards/review', { signal })
/** 作答：記得會延長間隔，不記得會縮短並今天再到期。dueToday 表示這張卡今天還會再出現。 */
export const reviewFlashcard = (id: number, rating: string) =>
  call<{ card: Flashcard; dueToday: boolean }>('POST', `/api/me/flashcards/${id}/review`, { body: { rating } })

/**
 * 一題的題目（不含答案）。填空題的 prompt 是這一格之前的課文，段落換行以 \n 表示；hint 是要變化的原形動詞。
 */
export type ExerciseQuestion = {
  position: number
  prompt: string
  hint: string | null
  /** 選項：選詞的候選字，或選擇題、是非題這一題的選項（作答時送出選中的選項文字）；自由填空時為空。 */
  options: string[]
  /** 空格之後的文字（聽音拼字），沒有時為空字串。 */
  after: string
  /** 這一題的單句音檔（聽寫）；本站提供的位址，沒有或還沒下載時為 null。 */
  audioUrl: string | null
  /** 固定接在作答後面的文字（重組句子的句尾標點）。重組句子的 options 是要排列的字詞（打亂的順序）。 */
  suffix: string
}

/** 主課程頁上的練習（答案取自 PDF 或由課文推出）。 */
export type MainPageExerciseKind =
  | 'vocabulary-match'
  | 'synonym-match'
  | 'phrase-match'
  | 'true-false'
  | 'reading-quiz'
  | 'listening-choice'
  | 'listening-gap'

/** 一種練習的題目（不含答案）。hasAnswers 為 false 時整個練習「此題沒有答案」，不能對答案。 */
export type Exercise = {
  id: number
  kind: 'verb-tense' | 'dictation' | 'spelling' | 'no-letters' | 'discussion-questions' | MainPageExerciseKind
  hasAnswers: boolean
  /** 字庫；配對題是右欄的選項（依原站 a、b、c… 順序），作答時送出選中的選項文字。 */
  wordBank: string[]
  questions: ExerciseQuestion[]
  ending: string
  /** 整個練習共用的音檔（聽音拼字）；沒有或還沒下載時為 null。 */
  audioUrl: string | null
  /** 有題目對應不到答案時的原因；全部都有答案時為 null。 */
  answerProblem: string | null
}

export type LessonExercises = { status: 'Pending' | 'Ready' | 'Failed'; error: string | null; exercises: Exercise[] }

/** 整句作答的逐字標示：對、拼錯（expected 是該有的字）、漏寫（text 為空）、多寫。 */
export type WordMark = { status: 'correct' | 'wrong' | 'missing' | 'extra'; text: string; expected: string | null }

/** 一題的批改結果；correct 為 null 表示此題沒有答案。聽寫與去掉字母還原另有逐字標示 marks，其他題型為 null。 */
export type QuestionResult = {
  position: number
  response: string
  correct: boolean | null
  answers: string[]
  marks: WordMark[] | null
}

/** 一次作答的批改結果。 */
export type Attempt = {
  exerciseId: number
  submittedAt: string
  correctCount: number
  questionCount: number
  results: QuestionResult[]
}

export const fetchLessonExercises = (id: number, signal?: AbortSignal) =>
  call<LessonExercises>('GET', `/api/lessons/${id}/exercises`, { signal })
/** 目前成員在這一課各練習最近一次的作答（離開再回來看得到上次結果）。 */
export const fetchMyLessonAttempts = (id: number, signal?: AbortSignal) =>
  call<{ attempts: Attempt[] }>('GET', `/api/me/lessons/${id}/exercises`, { signal })
/** 提交作答，回傳每題對錯與正確答案；答錯的題目由伺服器自動加入目前成員的錯題。 */
export const submitAttempt = (exerciseId: number, responses: string[]) =>
  call<Attempt>('POST', `/api/me/exercises/${exerciseId}/attempts`, { body: { responses } })

export type Mistake = {
  questionId: number; lessonId: number; lessonTitle: string; exerciseId: number; kind: string
  position: number; prompt: string; hint: string | null; lastResponse: string; answers: string[]
  wrongCount: number; lastWrongAt: string; consecutiveCorrect: number
}
export type MistakePracticeResult = { result: QuestionResult; consecutiveCorrect: number; requiredCorrect: number; removed: boolean; reviewToken: string }
export const completeMistakeReview = (reviewTokens: string[]) => call<void>('POST', '/api/me/mistakes/reviews', { body: { reviewTokens } })
export const listMistakes = (params = new URLSearchParams(), signal?: AbortSignal) =>
  call<Mistake[]>('GET', `/api/me/mistakes?${params}`, { signal })
export const fetchMistakeSettings = () => call<{ requiredCorrect: number }>('GET', '/api/me/mistakes/settings')
export const saveMistakeSettings = (requiredCorrect: number) =>
  call<{ requiredCorrect: number }>('PUT', '/api/me/mistakes/settings', { body: { requiredCorrect } })
export const fetchMistakePractice = (id: number) => call<Exercise>('GET', `/api/me/mistakes/${id}/practice`)
export const submitMistakePractice = (id: number, response: string) =>
  call<MistakePracticeResult>('POST', `/api/me/mistakes/${id}/practice`, { body: { response } })

/** 提示：第 level 級（共 maxLevel 級），每個字露出前 level 個字母。 */
export type Hint = { level: number; maxLevel: number; text: string }
export const fetchHint = (exerciseId: number, position: number, level: number, signal?: AbortSignal) =>
  call<Hint>('GET', `/api/exercises/${exerciseId}/questions/${position}/hint?level=${level}`, { signal })

/** 一個可播放的音檔：位址是本站提供的（音檔都在本機，不連原站）。 */
export type AudioTrack = {
  timing?: { sentenceStarts: number[]; sentenceEnds: number[] | null; durationSeconds: number }
  kind: 'slowest' | 'slower' | 'medium-american' | 'medium-british' | 'medium' | 'faster' | 'fastest'
  speed: 'slowest' | 'slower' | 'medium' | 'faster' | 'fastest'
  accent: 'american' | 'british' | null
  url: string
  sizeBytes: number
}

/**
 * 閱讀與聽力分頁需要的資訊。level 是這些音檔所屬的難度（沒指定時是主課程頁的 Level 3／6），tracks 只列這個難度的音檔
 * （原站沒有那個難度的音檔時為空）。status 為 Failed 時 error 是失敗原因，失敗前已下載的音檔仍在 tracks。
 */
export type LessonAudio = {
  status: 'Ready' | 'Pending' | 'Failed'
  error: string | null
  level: number
  tracks: AudioTrack[]
  imageUrl: string | null
}

/** 這一課主課程頁（Level 3／6）的音檔。 */
export const fetchLessonAudio = (id: number, signal?: AbortSignal) =>
  call<LessonAudio>('GET', `/api/lessons/${id}/audio`, { signal })

/** 這一課某個難度的音檔（閱讀與聽力分頁依目前的難度播放）；level 為 null 時同 fetchLessonAudio。 */
export const fetchLessonLevelAudio = (id: number, level: number | null, signal?: AbortSignal) =>
  call<LessonAudio>('GET', `/api/lessons/${id}/audio${level === null ? '' : `?level=${level}`}`, { signal })

/** 逐句重播的一句：文字與本站的單句音檔位址（沿用聽寫的 10 段單句音檔；沒有音檔的句子不會列出）。 */
export type ListeningSentence = { position: number; text: string; audioUrl: string }

export const fetchLessonSentences = (id: number, signal?: AbortSignal) =>
  call<{ sentences: ListeningSentence[] }>('GET', `/api/lessons/${id}/sentences`, { signal })

export type LearningStats = { streakDays: number; overallAccuracy: number | null; recentAccuracy: number | null; completedLessons: number; timeZone: string; today: string; weeklyActiveMinutes: number; calendar: { date: string; count: number }[]; practices: { kind: string; accuracy: number | null }[]; weeklyLessons: { id: number; title: string; difficulty: string; completedAt: string }[] }
export const fetchLearningStats = (signal?: AbortSignal) => call<LearningStats>('GET', '/api/me/stats', { signal })
