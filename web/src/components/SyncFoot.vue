<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted } from 'vue'
import { formatWhen } from '../format'
import { useSyncStatus } from '../syncStatus'

// 側邊欄底部：上次同步的時間與新增課數（雛型的 .foot）
const { status, start, stop } = useSyncStatus()
onMounted(start)
onBeforeUnmount(stop)

const last = computed(() => status.value?.lastRun ?? null)
const lastTime = computed(() => (last.value ? (last.value.finishedAt ?? last.value.startedAt) : null))
</script>

<template>
  <div v-if="status" class="side-foot" data-testid="sync-foot" aria-live="polite">
    <template v-if="status.running">
      <p class="foot-running">同步中…</p>
    </template>
    <template v-else-if="last && lastTime">
      <p>
        上次同步：<time :datetime="lastTime">{{ formatWhen(lastTime) }}</time>
      </p>
      <p>新增 {{ last.newLessonCount }} 課</p>
      <p v-if="last.failures.length > 0" class="foot-bad">{{ last.failures.length }} 項失敗</p>
    </template>
    <p v-else>尚未同步過</p>
  </div>
</template>

<style>
.side-foot {
  padding: 0.75rem 1rem;
  font-size: 0.8125rem;
  line-height: 1.5;
  color: var(--mute);
}

.side-foot .foot-bad {
  color: var(--danger);
  font-weight: 700;
}

.side-foot .foot-running {
  color: var(--ink);
  font-weight: 700;
}

@media (max-width: 860px) {
  .side-foot {
    display: none;
  }
}
</style>
