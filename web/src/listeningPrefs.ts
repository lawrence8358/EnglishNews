import { reactive } from 'vue'

// 播放器的偏好：「課文亮句」開關「在同一課內保留」。
// 切換分頁或難度時播放器會重新建立，所以狀態放在這個模組裡，以課程為單位記在記憶體；
// 不寫入瀏覽器儲存空間，重新整理頁面後回到預設（開）。
const highlights = reactive(new Map<number, boolean>())

/** 這一課是否在課文裡標出正在播的句子（逐句模式也依它決定要不要顯示該句文字）；預設開。 */
export const isHighlightOn = (lessonId: number) => highlights.get(lessonId) ?? true

export const setHighlightOn = (lessonId: number, on: boolean) => {
  highlights.set(lessonId, on)
}
