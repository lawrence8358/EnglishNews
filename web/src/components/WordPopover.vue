<script setup lang="ts">
// 點課文中的重點單字後的說明：單字、意思（原站英文解釋）、本課例句，並可加入我的單字卡。
// 說明卡直接插在該單字所在段落的下方（不浮在課文上，不遮住任何文字）；
// Esc 或「關閉」收起並把焦點還給被點的單字；點說明以外的地方也會收起。
import { onBeforeUnmount, onMounted, ref } from 'vue'

const props = defineProps<{
  word: string
  definition: string | null
  example: string | null
  /** 已經在我的單字卡裡 */
  added: boolean
  adding: boolean
  error: string | null
  /** 被點的單字（點它本身不算「點說明以外」，由它自己負責切換） */
  anchor: HTMLElement
}>()

/** close 帶 refocus：用 Esc 或關閉鈕收起時把焦點還給被點的單字，點別處收起時不搶焦點。 */
const emit = defineEmits<{ add: []; close: [refocus: boolean] }>()

const root = ref<HTMLElement | null>(null)

function onKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape') return
  event.stopPropagation()
  emit('close', true)
}

function onPointerDown(event: PointerEvent) {
  const target = event.target as Node
  if (root.value?.contains(target) || props.anchor.contains(target)) return
  emit('close', false)
}

onMounted(() => {
  // 把焦點帶進說明（讀屏軟體唸出單字與意思），Tab 就能到「加入單字卡」；
  // 不阻止捲動：說明在畫面下緣時會捲進可視範圍，鍵盤使用者才看得到
  root.value?.focus()
  document.addEventListener('keydown', onKeydown)
  document.addEventListener('pointerdown', onPointerDown)
})

onBeforeUnmount(() => {
  document.removeEventListener('keydown', onKeydown)
  document.removeEventListener('pointerdown', onPointerDown)
})
</script>

<template>
  <div
    ref="root"
    class="word-popover"
    role="dialog"
    aria-labelledby="word-popover-title"
    lang="zh-Hant"
    tabindex="-1"
  >
    <div class="word-head">
      <p id="word-popover-title" class="word-title" lang="en">{{ word }}</p>
      <button class="word-close" type="button" aria-label="關閉單字說明" @click="emit('close', true)">
        <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M5 5l10 10M15 5L5 15" fill="none" stroke="currentColor" stroke-width="2" /></svg>
      </button>
    </div>
    <dl>
      <div>
        <dt>意思</dt>
        <dd v-if="definition" lang="en">{{ definition }}</dd>
        <dd v-else class="muted">尚未取得原站解釋。</dd>
      </div>
      <div v-if="example">
        <dt>本課例句</dt>
        <dd lang="en">{{ example }}</dd>
      </div>
    </dl>
    <p v-if="error" class="word-error" role="alert">{{ error }}</p>
    <div class="word-actions">
      <p v-if="added" class="word-added" role="status">已加入單字卡</p>
      <button v-else class="btn" type="button" :disabled="adding" @click="emit('add')">
        {{ adding ? '加入中…' : '加入單字卡' }}
      </button>
    </div>
  </div>
</template>

<style scoped>
.word-popover {
  display: grid;
  gap: 0.75rem;
  width: min(36rem, 100%);
  margin: 0.75rem 0 0;
  scroll-margin-block: 1rem;
  padding: 16px 18px;
  border: 1px solid var(--border);
  border-radius: var(--radius-card);
  background: var(--surface);
  box-shadow: var(--shadow-popup);
  color: var(--text);
  font-size: 1rem;
  line-height: 1.5;
}

.word-popover:focus {
  outline: none;
}

.word-popover:focus-visible {
  outline: 2px solid var(--primary-ink);
  outline-offset: 2px;
}

.word-head {
  display: flex;
  align-items: start;
  justify-content: space-between;
  gap: 0.5rem;
}

.word-title {
  margin: 0;
  font-size: 1.1875rem;
  font-weight: 700;
  color: var(--primary-ink);
  line-height: 1.3;
  overflow-wrap: anywhere;
}

.word-close {
  flex: none;
  display: grid;
  place-items: center;
  width: 2.75rem;
  height: 2.75rem;
  margin: -0.625rem -0.75rem 0 0;
  border: 0;
  border-radius: var(--radius-control);
  background: none;
  color: var(--text);
  cursor: pointer;
}

.word-close svg {
  width: 1.125rem;
  height: 1.125rem;
}

@media (hover: hover) {
  .word-close:hover {
    background: var(--primary-light);
  }
}

dl {
  display: grid;
  gap: 0.625rem;
  margin: 0;
}

dt {
  color: var(--mute);
  font-size: 0.8125rem;
}

dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.word-added {
  display: flex;
  align-items: center;
  min-height: 2.75rem;
  font-weight: 700;
}

.word-added::before {
  content: '';
  width: 0.75rem;
  height: 0.4rem;
  margin-right: 0.5rem;
  border-left: 3px solid var(--ok);
  border-bottom: 3px solid var(--ok);
  transform: rotate(-45deg) translateY(-0.1rem);
}

.word-error {
  color: var(--danger);
  font-size: 0.9375rem;
}

/* 窄螢幕：播放器貼在畫面底部，捲動到說明時要留出它的高度 */
@media (max-width: 899px) {
  .word-popover {
    scroll-margin-bottom: 14rem;
  }
}
</style>
