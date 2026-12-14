<script setup lang="ts">
import { onMounted, ref, computed } from 'vue'
import { call } from '../api'
import FormError from './FormError.vue'

type Token = { id: number; createdAt: string; disabledAt: string | null; lastSeenAt: string | null }
type Status = { aligned: number; pending: number; lastSeenAt: string | null; tokens: Token[] }
const status = ref<Status | null>(null)
const error = ref('')
const busy = ref(false)
const secret = ref('')
const stale = computed(() => status.value && (!status.value.lastSeenAt || Date.now() - Date.parse(status.value.lastSeenAt) > 3 * 86400000))
const date = (s: string | null) => s ? new Date(s).toLocaleString('zh-TW') : '尚未回報'
async function load() { status.value = await call<Status>('GET', '/api/admin/aligner/status') }
async function refresh() {
  busy.value = true
  error.value = ''
  try { await load() }
  catch (e) { error.value = e instanceof Error ? e.message : '讀取失敗，請重試。' }
  finally { busy.value = false }
}
onMounted(() => { void refresh() })
async function change(action: 'create' | 'disable' | 'regenerate', id?: number) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  secret.value = ''
  try {
    const result = await call<{ token: string } | undefined>(action === 'disable' ? 'DELETE' : 'POST',
      `/api/admin/aligner/tokens${id === undefined ? '' : `/${id}`}${action === 'regenerate' ? '/regenerate' : ''}`)
    secret.value = result?.token ?? ''
    await load()
  } catch (e) { error.value = e instanceof Error ? e.message : '更新失敗，請稍後再試。' }
  finally { busy.value = false }
}
</script>

<template>
  <section class="block aligner" aria-labelledby="aligner-title" :aria-busy="busy">
    <h2 id="aligner-title">逐句時間軸</h2>
    <p v-if="!status && !error" role="status">讀取對齊狀態…</p>
    <template v-if="status">
      <p>已對齊 {{ status.aligned }} 份 · 待對齊 {{ status.pending }} 份</p>
      <p>工具最後回報：{{ date(status.lastSeenAt) }}</p>
      <p v-if="stale" class="warning" role="status">家裡的對齊工具可能沒有執行。請確認家用電腦與排程。</p>
      <p>權杖只允許對齊工具取得待辦、下載音檔與上傳結果。</p>
      <p>重新產生會立即停用舊權杖，請同步更新家裡的工具設定。</p>
      <div class="form-actions"><button class="btn" type="button" :disabled="busy" @click="change('create')">建立對齊工具權杖</button></div>
      <div v-if="secret" class="secret" role="status">
        <p>請立即複製並存到家裡的對齊工具；關閉後無法再次查看。</p>
        <label for="aligner-secret">新權杖（只顯示這一次）</label>
        <input id="aligner-secret" class="input" readonly :value="secret" @focus="($event.target as HTMLInputElement).select()" />
        <button class="btn btn-ghost" type="button" @click="secret = ''">已複製，隱藏權杖</button>
      </div>
      <ul class="tokens" aria-label="對齊工具權杖">
        <li v-for="token in status.tokens" :key="token.id">
          <p>權杖 #{{ token.id }} · {{ token.disabledAt ? '已停用' : '使用中' }}<br />建立於 {{ date(token.createdAt) }}<br />最後回報 {{ date(token.lastSeenAt) }}</p>
          <div v-if="!token.disabledAt" class="form-actions">
            <button class="btn btn-ghost" type="button" :disabled="busy" :aria-label="`重新產生權杖 ${token.id}`" @click="change('regenerate', token.id)">重新產生</button>
            <button class="btn btn-ghost" type="button" :disabled="busy" :aria-label="`停用權杖 ${token.id}`" @click="change('disable', token.id)">停用</button>
          </div>
        </li>
      </ul>
    </template>
    <FormError v-if="error" :message="error" />
    <div class="form-actions"><button class="btn btn-ghost" type="button" :disabled="busy" @click="refresh">{{ busy ? '更新中…' : '重新整理狀態' }}</button></div>
  </section>
</template>

<style scoped>
.aligner { display: grid; gap: 16px; }
.aligner h2 { font-size: var(--text-section); }
.warning { color: var(--warm-ink); background: var(--warm-accent-light); padding: 12px; border-radius: var(--radius-control); }
.secret { display: grid; gap: 12px; }
.secret .input { width: 100%; }
.tokens { list-style: none; padding: 0; display: grid; gap: 20px; }
.tokens li { display: flex; flex-wrap: wrap; gap: 12px; justify-content: space-between; align-items: center; }
.tokens p { overflow-wrap: anywhere; }
</style>
