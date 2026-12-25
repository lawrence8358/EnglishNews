import { computed, onBeforeUnmount, ref, watch, type Ref } from 'vue'
import { ApiError, fetchLessonNoteSheet } from './api'

/** 觸發下載後保留 blob 網址的時間：手機瀏覽器可能先詢問或開啟預覽才讀取內容，太早釋放會下載失敗。 */
const BLOB_URL_LIFETIME_MS = 60_000

const generatingText = (level: number) => `難度 ${level} 的課文筆記單產生中`

function saveFile(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.hidden = true
  document.body.append(link)
  link.click()
  link.remove()
  // 不綁元件的生命週期：下載後馬上離開課程頁，網址仍要保留到檔案讀完，之後也一定會釋放
  window.setTimeout(() => URL.revokeObjectURL(url), BLOB_URL_LIFETIME_MS)
}

/**
 * 課文筆記單的下載狀態。難度在按下時就固定，產生期間切換難度或分頁不影響這次下載；
 * 換課或離開課程頁則取消，不會在別的畫面突然跳出檔案或導向登入。
 */
export function useNoteSheetDownload(lessonId: Ref<number>, level: Ref<number | null>) {
  /** 正在產生的難度；沒有在產生時為 null。 */
  const generatingLevel = ref<number | null>(null)
  const failed = ref(false)
  /** 給螢幕閱讀器的進度；失敗訊息由畫面上的 alert 讀出。 */
  const announcement = ref('')
  let controller: AbortController | undefined

  function reset() {
    controller?.abort()
    controller = undefined
    generatingLevel.value = null
    failed.value = false
    announcement.value = ''
  }

  async function download() {
    const requested = level.value
    if (requested === null || generatingLevel.value !== null) return
    const request = new AbortController()
    controller = request
    generatingLevel.value = requested
    failed.value = false
    announcement.value = generatingText(requested)
    try {
      const { blob, fileName } = await fetchLessonNoteSheet(lessonId.value, requested, request.signal)
      if (request.signal.aborted) return
      saveFile(blob, fileName)
      announcement.value = `難度 ${requested} 的課文筆記單已開始下載`
    } catch (error) {
      if (request.signal.aborted) return
      announcement.value = ''
      // 401 已由 api.ts 導向登入流程，不必再顯示失敗
      failed.value = !(error instanceof ApiError && error.status === 401)
    } finally {
      // 已取消的請求不可以清掉下一次下載的狀態
      if (controller === request) generatingLevel.value = null
    }
  }

  watch(lessonId, reset)
  // 失敗後換難度：舊訊息說的不是現在這個難度，一併清除（產生期間換難度不受影響，之後失敗仍會顯示）
  watch(level, () => { failed.value = false })
  onBeforeUnmount(reset)

  /** 按鈕的無障礙名稱與滑鼠提示：畫面只有「PDF」「產生中」，這裡說明是哪個難度的課文筆記單。 */
  const label = computed(() =>
    generatingLevel.value !== null ? generatingText(generatingLevel.value) : `下載難度 ${level.value} 的課文筆記單（PDF）`,
  )

  return { generating: computed(() => generatingLevel.value !== null), label, failed, announcement, download }
}
