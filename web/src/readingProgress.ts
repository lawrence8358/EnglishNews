import { computed, nextTick, onBeforeUnmount, ref, watch, type ComputedRef } from 'vue'
import { useRoute } from 'vue-router'
import { saveReadingPosition } from './lessonDashboardApi'

/** 閱讀位置與畫面樣式分離；段落編號從 1 開始。 */
export function useReadingProgress(id: ComputedRef<number>, level: ComputedRef<number | null>,
  paragraphs: ComputedRef<{ sentences: string[] }[]>, active: ComputedRef<boolean>) {
  const route = useRoute()
  const paragraphEls = ref<HTMLElement[]>([])
  const positionError = ref('')
  let timer: ReturnType<typeof setTimeout> | undefined
  let pending: { id: number; level: number; paragraph: number } | undefined
  let last = ''
  let serial = Promise.resolve()
  let frame = 0
  let disposed = false
  const visited = new Map<string, number>()

  function flush() {
    clearTimeout(timer)
    const value = pending
    pending = undefined
    if (!value) return serial
    serial = serial.then(async () => {
      try { await saveReadingPosition(value.id, value.level, value.paragraph); positionError.value = '' }
      catch (e) { last = ''; positionError.value = e instanceof Error ? e.message : '閱讀位置儲存失敗。' }
    })
    return serial
  }
  function record(paragraph: number) {
    if (level.value === null || paragraph < 1 || paragraph > paragraphs.value.length) return
    const key = `${id.value}:${level.value}:${paragraph}`
    visited.set(`${id.value}:${level.value}`, paragraph)
    if (key === last) return
    last = key
    pending = { id: id.value, level: level.value, paragraph }
    clearTimeout(timer)
    timer = setTimeout(flush, 250)
  }
  function onScroll() {
    if (!active.value || frame) return
    frame = requestAnimationFrame(() => {
      frame = 0
      const inZone = paragraphEls.value.map(el => {
        const box = el.getBoundingClientRect()
        return box.bottom > 100 && box.top < window.innerHeight * .65
      })
      // 捲到頁底時最後幾段已經上不去了：取進入閱讀區的最後一段，否則取第一段
      const atBottom = window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - 2
      const index = atBottom ? inZone.lastIndexOf(true) : inZone.indexOf(true)
      if (index >= 0) record(index + 1)
    })
  }
  const signature = computed(() => `${id.value}:${level.value}:${paragraphs.value.length}:${active.value}`)
  watch(signature, async () => {
    flush()
    paragraphEls.value = []
    const current = signature.value
    await nextTick()
    if (disposed || signature.value !== current || !active.value || !paragraphs.value.length) return
    const match = /^#paragraph-(\d+)$/.exec(route.hash)
    const previous = visited.get(`${id.value}:${level.value}`)
    const target = Math.min(Math.max(previous ?? Number(match?.[1] ?? 1), 1), paragraphs.value.length)
    if (match || previous !== undefined) paragraphEls.value[target - 1]?.scrollIntoView({ block: 'start' })
    record(target)
  }, { flush: 'pre', immediate: true })
  window.addEventListener('scroll', onScroll, { passive: true })
  window.addEventListener('pagehide', flush)
  onBeforeUnmount(() => {
    disposed = true
    flush()
    cancelAnimationFrame(frame)
    window.removeEventListener('scroll', onScroll)
    window.removeEventListener('pagehide', flush)
  })
  return { paragraphEls, recordParagraph: record, positionError, flushReadingPosition: flush }
}
