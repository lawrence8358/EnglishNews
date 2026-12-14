<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { avatarGroups } from '../avatars'
import { call, type Member } from '../api'
import { session, setMember } from '../session'
import BaseCard from './BaseCard.vue'
import FormError from './FormError.vue'

const props = defineProps<{ member: Member; admin?: boolean }>()
const emit = defineEmits<{ close: []; saved: [member: Member] }>()
const dialog = ref<HTMLDialogElement>()
const working = ref(false)
const error = ref('')
onMounted(() => dialog.value?.showModal())

async function choose(avatarIndex: number) {
  if (working.value) return
  working.value = true
  error.value = ''
  try {
    const member = await call<Member>('PUT', props.admin ? `/api/admin/members/${props.member.id}/avatar` : '/api/me/avatar', { body: { avatarIndex } })
    if (session.member?.id === member.id) setMember(member)
    emit('saved', member)
    emit('close')
  } catch (e) {
    error.value = e instanceof Error ? e.message : '頭像未儲存，請再選一次。'
  } finally { working.value = false }
}
</script>

<template>
  <dialog ref="dialog" class="avatar-dialog" aria-labelledby="avatar-title" @close="emit('close')" @click="e => { if (e.target === dialog) dialog?.close() }">
    <BaseCard>
      <div class="avatar-heading"><h2 id="avatar-title">{{ member.name }}的頭像</h2><button class="btn btn-ghost" type="button" aria-label="關閉換頭像" autofocus @click="dialog?.close()">關閉</button></div>
      <p class="avatar-hint" role="status">{{ working ? '正在儲存頭像…' : '選一張喜歡的，點選就會儲存。' }}</p>
      <FormError v-if="error" :message="error" />
      <div class="avatar-choices" role="group" aria-label="選擇頭像" :aria-busy="working">
        <section v-for="group in avatarGroups" :key="group.label" :aria-label="group.label">
          <h3>{{ group.label }}</h3>
          <div class="avatar-grid">
            <button v-for="avatar in group.choices" :key="avatar.src" class="avatar-option" type="button" :aria-label="avatar.label" :aria-pressed="(member.avatarIndex ?? 0) === avatar.index" :disabled="working" @click="choose(avatar.index)">
              <img :src="avatar.src" alt="" width="80" height="80" /><span>{{ avatar.label }}</span><small v-if="(member.avatarIndex ?? 0) === avatar.index">目前頭像</small>
            </button>
          </div>
        </section>
      </div>
    </BaseCard>
  </dialog>
</template>

<style scoped>
.avatar-dialog { padding: 0; border: 0; background: transparent; color: var(--text); width: min(600px, calc(100% - 24px)); max-height: calc(100dvh - 32px); border-radius: var(--radius-card); }
.avatar-dialog::backdrop { background: rgb(0 0 0 / 45%); }
.avatar-dialog :deep(.base-card) { padding: var(--space-5); display: flex; flex-direction: column; max-height: calc(100dvh - 32px); box-sizing: border-box; }
.avatar-heading { display: flex; align-items: center; justify-content: space-between; gap: var(--space-3); }
.avatar-heading h2 { margin: 0; font-size: var(--text-section); overflow-wrap: anywhere; }
.avatar-hint { color: var(--muted); margin: var(--space-3) 0 var(--space-5); }
.avatar-choices { overflow-y: auto; min-height: 0; overscroll-behavior: contain; scrollbar-gutter: stable; }
.avatar-choices section + section { margin-top: var(--space-5); }
.avatar-choices h3 { margin: 0 0 var(--space-3); font-size: var(--text-body); }
.avatar-grid { display: grid; grid-template-columns: repeat(5, minmax(0, 1fr)); gap: var(--space-3); }
.avatar-option { display: flex; flex-direction: column; align-items: center; gap: 4px; padding: 6px; border: 2px solid transparent; border-radius: var(--radius-control); background: transparent; color: inherit; font: inherit; cursor: pointer; }
.avatar-option img { width: 100%; height: auto; border-radius: var(--radius-pill); }
.avatar-option span { font-size: var(--text-small); }
.avatar-option small { color: var(--primary-ink); font-size: var(--text-small); }
.avatar-option[aria-pressed="true"], .avatar-option:hover { border-color: var(--primary); background: var(--primary-light); }
.avatar-option:disabled { cursor: wait; opacity: .6; }
@media (max-width: 520px) { .avatar-grid { grid-template-columns: repeat(3, minmax(0, 1fr)); } }
</style>
