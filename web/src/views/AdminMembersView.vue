<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import AvatarPicker from '../components/AvatarPicker.vue'
import { avatarSrc } from '../avatars'
import type { Member } from '../api'
import { nextTick, onMounted, ref } from 'vue'
import { ApiError } from '../api'
import { deleteMemberAsAdmin, listAdminMembers, resetMemberPin, type AdminMember } from '../adminApi'
import FormError from '../components/FormError.vue'
import PinField from '../components/PinField.vue'
import { RouterLink } from 'vue-router'

const members = ref<AdminMember[] | null>(null)
const loadError = ref('')
const avatarMember = ref<AdminMember | null>(null)
function avatarChanged(member: Member) {
  const row = members.value?.find(m => m.id === member.id)
  if (row) row.avatarIndex = member.avatarIndex ?? 0
  done.value = `已更新${member.name}的頭像。`
}

type Panel = { id: number; kind: 'reset' | 'delete' }
const panel = ref<Panel | null>(null)
const newPin = ref('')
const newPinAgain = ref('')
const panelError = ref('')
const working = ref(false)
/** 剛完成的操作結果（role=status 唸給讀屏軟體聽）。 */
const done = ref('')

async function load() {
  loadError.value = ''
  try {
    members.value = await listAdminMembers()
  } catch (e) {
    loadError.value = e instanceof Error ? e.message : '無法取得成員清單。'
  }
}
onMounted(load)

async function open(member: AdminMember, kind: Panel['kind']) {
  panel.value = { id: member.id, kind }
  newPin.value = newPinAgain.value = panelError.value = done.value = ''
  if (kind === 'reset') {
    await nextTick()
    document.getElementById(`reset-pin-${member.id}`)?.focus()
  }
}

function close() {
  panel.value = null
  newPin.value = newPinAgain.value = panelError.value = ''
}

async function submitReset(member: AdminMember) {
  if (working.value) return
  panelError.value = ''
  if (newPin.value.length !== 4) {
    panelError.value = '新的 PIN 必須是 4 位數字。'
    return
  }
  if (newPin.value !== newPinAgain.value) {
    panelError.value = '兩次輸入的 PIN 不一樣，請再確認。'
    return
  }
  working.value = true
  try {
    await resetMemberPin(member.id, newPin.value)
    close()
    done.value = `已為${member.name}設定新的 PIN。請把新的 PIN 告訴他；他其他裝置上的舊登入已失效，學習資料都還在。`
  } catch (e) {
    panelError.value = e instanceof Error ? e.message : '設定失敗，請稍後再試。'
  } finally {
    working.value = false
  }
}

async function submitDelete(member: AdminMember) {
  if (working.value) return
  working.value = true
  panelError.value = ''
  try {
    await deleteMemberAsAdmin(member.id)
    close()
    done.value = `已刪除${member.name}，他的學習資料也一併刪除。`
    await load()
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      close()
      await load()
    } else {
      panelError.value = e instanceof Error ? e.message : '刪除失敗，請稍後再試。'
    }
  } finally {
    working.value = false
  }
}
</script>

<template>
  <section class="admin-members">
    <PageHeader title="成員管理" illustration="/images/a07-header-admin.webp"><p class="lede">
      家人忘記 PIN 時，在這裡幫他設定新的 PIN；他的收藏、進度、錯題與單字卡都會保留。新增成員請到
      <RouterLink :to="{ name: 'members' }">成員選擇頁</RouterLink>。
    </p></PageHeader>

    <p class="saved" role="status">{{ done }}</p>

    <div v-if="loadError" class="notice notice-bad" role="alert">
      <h2>無法取得成員清單</h2>
      <p>{{ loadError }}</p>
      <button class="btn" type="button" @click="load">重試</button>
    </div>

    <div v-else-if="members === null" class="skeleton" role="status">
      <span class="visually-hidden">正在載入成員…</span>
      <i></i><i></i>
    </div>

    <div v-else-if="members.length === 0" class="empty">
      <h2>還沒有任何成員</h2>
      <p>管理員登入後，到成員選擇頁替每位家人新增名字和 PIN。</p>
    </div>

    <ul v-else class="roster" aria-label="成員">
      <li v-for="member in members" :key="member.id" :data-member="member.name">
        <div class="roster-row">
          <span class="roster-identity"><img :src="avatarSrc(member.avatarIndex)" alt="" width="56" height="56" /><span class="roster-name">{{ member.name }}</span></span>
          <span class="roster-actions">
            <button class="btn btn-ghost" type="button" @click="avatarMember = member">換頭像<span class="visually-hidden">：{{ member.name }}</span></button>
            <button
              class="btn btn-ghost"
              type="button"
              :aria-expanded="panel?.id === member.id && panel.kind === 'reset'"
              @click="open(member, 'reset')"
            >
              重設 PIN<span class="visually-hidden">：{{ member.name }}</span>
            </button>
            <button
              class="btn btn-ghost btn-danger-ghost"
              type="button"
              :aria-expanded="panel?.id === member.id && panel.kind === 'delete'"
              @click="open(member, 'delete')"
            >
              刪除<span class="visually-hidden">：{{ member.name }}</span>
            </button>
          </span>
        </div>

        <form
          v-if="panel?.id === member.id && panel.kind === 'reset'"
          class="roster-panel"
          novalidate
          @submit.prevent="submitReset(member)"
        >
          <PinField v-model="newPin" :input-id="`reset-pin-${member.id}`" :label="`${member.name}的新 PIN（4 位數）`" />
          <PinField v-model="newPinAgain" :label="`再輸入一次${member.name}的新 PIN`" />
          <FormError v-if="panelError" :message="panelError" />
          <div class="form-actions">
            <button class="btn" type="submit" :disabled="working">{{ working ? '設定中…' : '設定新的 PIN' }}</button>
            <button class="btn btn-ghost" type="button" @click="close">取消</button>
          </div>
        </form>

        <form
          v-else-if="panel?.id === member.id && panel.kind === 'delete'"
          class="roster-panel"
          novalidate
          @submit.prevent="submitDelete(member)"
        >
          <p>刪除後，{{ member.name }}的收藏、進度、錯題、單字卡與筆記會一併刪除，無法復原。</p>
          <FormError v-if="panelError" :message="panelError" />
          <div class="form-actions">
            <button class="btn btn-danger" type="submit" :disabled="working">{{ working ? '刪除中…' : `確定刪除${member.name}` }}</button>
            <button class="btn btn-ghost" type="button" @click="close">取消</button>
          </div>
        </form>
      </li>
    </ul>
    <AvatarPicker v-if="avatarMember" :member="avatarMember" admin @close="avatarMember = null" @saved="avatarChanged" />
  </section>
</template>

<style scoped>
.roster { border: 0; display: grid; gap: 16px; }
.roster > li { background: var(--surface); padding: 20px; border: 0; border-radius: var(--radius-card); box-shadow: var(--shadow); }
.roster-name { font-size: var(--text-section); }
.roster-panel { margin-top: 16px; border-top: 1px solid var(--border); padding-top: 20px; }
.roster-row { padding: 0; }
.roster-identity { display: flex; align-items: center; gap: var(--space-3); min-width: 0; }
.roster-identity img { border-radius: var(--radius-pill); flex: none; }
</style>
