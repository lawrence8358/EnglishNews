<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import { computed, onMounted, onBeforeUnmount, ref } from 'vue'
import { fetchHealth, type HealthStatus } from '../api'

type State =
  | { kind: 'loading' }
  | { kind: 'ready'; health: HealthStatus }
  | { kind: 'error'; message: string }

const state = ref<State>({ kind: 'loading' })
let controller: AbortController | undefined

async function load() {
  controller?.abort()
  controller = new AbortController()
  state.value = { kind: 'loading' }
  try {
    const health = await fetchHealth(controller.signal)
    state.value = { kind: 'ready', health }
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') return
    state.value = { kind: 'error', message: error instanceof Error ? error.message : '未知的錯誤' }
  }
}

onMounted(load)
onBeforeUnmount(() => controller?.abort())

const rows = computed(() => {
  if (state.value.kind !== 'ready') return []
  const { health } = state.value
  return [
    { label: 'API 服務', ok: true, text: '正常' },
    { label: '資料庫', ok: health.database === 'ok', text: health.database === 'ok' ? '正常' : '異常' },
    { label: '排程', ok: health.worker === 'running', text: health.worker === 'running' ? '運作中' : '已停止' },
  ]
})
</script>

<template>
  <section>
    <PageHeader title="系統狀態" illustration="/images/a07-header-admin.webp"><p class="lede">確認網站的 API、資料庫與排程都在運作。</p></PageHeader>

    <div class="status" aria-live="polite">
      <div v-if="state.kind === 'loading'" class="skeleton" role="status">
        <span class="visually-hidden">正在檢查系統狀態…</span>
        <i></i><i></i><i></i>
      </div>

      <div v-else-if="state.kind === 'error'" class="notice notice-bad" role="alert">
        <h2>無法連線到 API</h2>
        <p>{{ state.message }}。請確認網站主機已啟動，再重新檢查。</p>
        <button class="btn" type="button" @click="load">重新檢查</button>
      </div>

      <template v-else>
        <p class="summary" :class="state.health.status === 'ok' ? 'good' : 'bad'">
          <svg v-if="state.health.status === 'ok'" class="icon" viewBox="0 0 20 20" aria-hidden="true">
            <path d="M4 10.5l4 4 8-9" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="square" />
          </svg>
          <svg v-else class="icon" viewBox="0 0 20 20" aria-hidden="true">
            <path d="M5 5l10 10M15 5L5 15" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="square" />
          </svg>
          {{ state.health.status === 'ok' ? '所有服務運作正常' : '部分服務異常' }}
        </p>
        <dl class="status-list">
          <div v-for="row in rows" :key="row.label" class="status-row">
            <dt>{{ row.label }}</dt>
            <dd :class="row.ok ? 'good' : 'bad'">{{ row.text }}</dd>
          </div>
        </dl>
        <p class="muted">網站版本 {{ state.health.version }}</p>
        <button class="btn btn-ghost" type="button" @click="load">重新檢查</button>
      </template>
    </div>
  </section>
</template>
