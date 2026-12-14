<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { ApiError, createMember, listMembers, signIn, type Member } from '../api'
import FormError from '../components/FormError.vue'
import PinField from '../components/PinField.vue'
import BaseCard from '../components/BaseCard.vue'
import { avatarSrc } from '../avatars'
import { adminSession } from '../adminSession'
import { refreshSession, session, setMember } from '../session'

function focusField(id: string) {
  document.getElementById(id)?.focus()
}

function focusPinCard() {
  // 觸控裝置聚焦標題，避免系統忽略 inputmode="none" 而喚起鍵盤。
  const touchInput = window.matchMedia('(pointer: coarse), (hover: none)').matches
  focusField(touchInput ? 'pin-title' : 'pin-input')
}

const route = useRoute()
const router = useRouter()

const members = ref<Member[] | null>(null)
const loadError = ref('')

// 選成員 → 輸入 PIN
const selectedId = ref<number | null>(null)
const selectedMember = computed(() => members.value?.find(member => member.id === selectedId.value))
const pin = ref('')
const signInError = ref('')
const failures = ref(0)
const signingIn = ref(false)

// 新增成員
const adding = ref(false)
const newName = ref('')
const newPin = ref('')
const newPinAgain = ref('')
const addError = ref('')
const creating = ref(false)

function enterDigit(digit: number) {
  if (!signingIn.value && pin.value.length < 4) pin.value += digit
}

const noMembers = computed(() => members.value !== null && members.value.length === 0)
// 公開部署：只有管理員能新增成員（否則任何人都能自己註冊後看到課程內容）
const canAdd = computed(() => adminSession.username !== null)
const showAddForm = computed(() => canAdd.value && (adding.value || noMembers.value))

async function load() {
  loadError.value = ''
  try {
    members.value = await listMembers()
  } catch (error) {
    loadError.value = error instanceof Error ? error.message : '無法取得成員清單。'
  }
}

onMounted(async () => {
  // 已經通過驗證的人可以來這裡切換成員；先問一次，畫面上才知道目前是誰
  try {
    await refreshSession()
  } catch {
    // 連不上就由下面的成員清單錯誤訊息說明
  }
  await load()
})

function destination() {
  const redirect = route.query.redirect
  // 只接受站內路徑，避免被帶去別的網址
  return typeof redirect === 'string' && redirect.startsWith('/') && !redirect.startsWith('//') ? redirect : '/lessons'
}

async function choose(member: Member) {
  if (selectedId.value === member.id) return
  selectedId.value = member.id
  pin.value = ''
  signInError.value = ''
  failures.value = 0
  adding.value = false
  await nextTick()
  focusPinCard()
}

async function cancelChoose() {
  const previous = selectedId.value
  selectedId.value = null
  pin.value = ''
  signInError.value = ''
  await nextTick()
  if (previous !== null) focusField(`member-choice-${previous}`)
}

async function submitPin() {
  if (selectedId.value === null || signingIn.value) return
  if (pin.value.length !== 4) {
    signInError.value = 'PIN 是 4 位數字，請輸入完整。'
    focusPinCard()
    return
  }
  signingIn.value = true
  signInError.value = ''
  try {
    const member = await signIn(selectedId.value, pin.value)
    setMember(member)
    await router.replace(destination())
  } catch (error) {
    failures.value += 1
    pin.value = ''
    if (error instanceof ApiError && error.status === 404) {
      signInError.value = '這位成員已經不在了，請重新選擇。'
      selectedId.value = null
      await load()
    } else {
      signInError.value = error instanceof Error ? error.message : 'PIN 不正確，請再試一次。'
      await nextTick()
      focusPinCard()
    }
  } finally {
    signingIn.value = false
  }
}

async function startAdding() {
  adding.value = true
  selectedId.value = null
  addError.value = ''
  await nextTick()
  focusField('new-name')
}

async function submitNewMember() {
  if (creating.value) return
  addError.value = ''
  if (!newName.value.trim()) {
    addError.value = '請輸入名稱。'
    focusField('new-name')
    return
  }
  if (newPin.value.length !== 4) {
    addError.value = 'PIN 必須是 4 位數字。'
    return
  }
  if (newPin.value !== newPinAgain.value) {
    addError.value = '兩次輸入的 PIN 不一樣，請再確認。'
    return
  }
  creating.value = true
  try {
    const created = await createMember(newName.value.trim(), newPin.value)
    // 剛設好 PIN，直接以這位成員進入，不必再輸入一次
    const member = await signIn(created.id, newPin.value)
    setMember(member)
    await router.replace(destination())
  } catch (error) {
    addError.value = error instanceof Error ? error.message : '新增失敗，請稍後再試。'
  } finally {
    creating.value = false
  }
}
</script>

<template>
  <div class="gate member-gate">
    <header class="gate-head">
      <div class="logo">News <b>English</b> 複習</div>
    </header>

    <main id="main" class="gate-main" tabindex="-1">
      <img class="gate-illustration" src="/images/a02-gate-family.webp" alt="" width="360" height="220" />
      <h1 v-if="noMembers && canAdd">歡迎，先建立第一位成員</h1>
      <h1 v-else-if="noMembers">還沒有成員</h1>
      <h1 v-else>誰要複習？</h1>
      <p v-if="noMembers && canAdd" class="lede">
        每位家人有自己的名字和 4 位數 PIN。單字卡、錯題、進度和筆記只屬於自己，課程內容則全家共用。
      </p>
      <p v-else-if="noMembers" class="lede">成員由管理員建立。請管理員先登入，替每位家人建立名字和 4 位數 PIN。</p>
      <p v-else class="lede">選你的名字，輸入 PIN 後進入。</p>

      <div v-if="loadError" class="notice notice-bad" role="alert">
        <h2>無法取得成員清單</h2>
        <p>{{ loadError }}</p>
        <button class="btn" type="button" @click="load">重試</button>
      </div>

      <div v-else-if="members === null" class="skeleton" role="status">
        <span class="visually-hidden">正在載入成員…</span>
        <i></i><i></i>
      </div>

      <template v-else>
        <ul v-if="members.length" class="members" aria-label="成員">
          <li v-for="member in members" :key="member.id" :class="{ open: selectedId === member.id }">
            <button
              class="member-btn"
              :id="`member-choice-${member.id}`"
              type="button"
              :disabled="signingIn"
              :aria-expanded="selectedId === member.id"
              :aria-controls="`pin-${member.id}`"
              @click="choose(member)"
            >
              <img class="member-avatar" :src="avatarSrc(member.avatarIndex)" alt="" width="72" height="72" />
              <span class="member-name">{{ member.name }}</span>
              <span v-if="session.member?.id === member.id" class="member-tag">目前使用中</span>
              <span v-else class="member-go" aria-hidden="true">輸入 PIN</span>
            </button>


          </li>
        </ul>

        <BaseCard v-if="selectedMember" class="pin-card">
          <form
            :id="`pin-${selectedMember.id}`"
            class="pin-form"
            novalidate
            @submit.prevent="submitPin"
          >
            <PinField v-model="pin" input-id="pin-input" virtual-keypad :label="`${selectedMember.name}的 PIN（4 位數）`">
              <template #label="{ id, label }">
                <h2 id="pin-title" tabindex="-1"><label :for="id">{{ label }}</label></h2>
              </template>
            </PinField>
            <div class="pin-keypad" role="group" aria-label="PIN 數字鍵盤">
              <button v-for="digit in [1,2,3,4,5,6,7,8,9]" :key="digit" type="button" :disabled="signingIn" @click="enterDigit(digit)">{{ digit }}</button>
              <button type="button" :disabled="signingIn" @click="pin = ''">清除</button>
              <button type="button" :disabled="signingIn" @click="enterDigit(0)">0</button>
              <button type="button" :disabled="signingIn" @click="pin = pin.slice(0, -1)">刪除</button>
            </div>
            <FormError v-if="signInError" :message="signInError" />
            <p v-if="failures >= 3 && !signingIn" class="hint">輸錯多次時，系統會讓你稍等幾秒再驗證。</p>
            <div class="form-actions">
              <button class="btn" type="submit" :disabled="signingIn">{{ signingIn ? '驗證中…' : '進入' }}</button>
              <button class="btn btn-ghost" type="button" :disabled="signingIn" @click="cancelChoose">取消</button>
            </div>
          </form>
        </BaseCard>

        <section v-if="showAddForm" class="add" aria-labelledby="add-title">
          <h2 id="add-title">{{ noMembers ? '新增成員' : '新增一位成員' }}</h2>
          <form class="stack" novalidate @submit.prevent="submitNewMember">
            <div class="field">
              <label for="new-name">名稱</label>
              <input
                id="new-name"
                v-model="newName"
                class="input"
                type="text"
                maxlength="20"
                autocomplete="off"
              />
            </div>
            <PinField v-model="newPin" label="PIN（4 位數）" hint="之後進入都要輸入，請記起來。" />
            <PinField v-model="newPinAgain" label="再輸入一次 PIN" />
            <FormError v-if="addError" :message="addError" />
            <div class="form-actions">
              <button class="btn" type="submit" :disabled="creating">{{ creating ? '建立中…' : '建立並進入' }}</button>
              <button v-if="!noMembers" class="btn btn-ghost" type="button" @click="adding = false">取消</button>
            </div>
          </form>
        </section>
        <button v-else-if="canAdd" class="btn btn-ghost add-btn" type="button" @click="startAdding">＋ 新增成員</button>
        <p v-else-if="!noMembers" class="hint">新增成員需要管理員登入。</p>
      </template>

      <p v-if="session.member" class="back">
        <RouterLink :to="destination()">回到{{ session.member.name }}的畫面</RouterLink>
      </p>

      <p class="back admin-entry">
        <RouterLink v-if="adminSession.username" :to="{ name: 'admin-members' }">前往管理（{{ adminSession.username }}）</RouterLink>
        <RouterLink v-else :to="{ name: 'admin-login', query: { redirect: '/members' } }">管理員登入</RouterLink>
      </p>
    </main>
  </div>
</template>

<style scoped>
.member-gate { border: 0; }
.gate-head { max-width: 760px; margin: auto; text-align: center; padding-top: 48px; }
.gate-head .logo { justify-content: center; }
.gate-main { max-width: 760px; margin: auto; text-align: center; justify-items: center; padding-top: 20px; }
.gate-illustration { width: min(360px, 100%); height: 220px; object-fit: contain; border-radius: var(--radius-card); }
.lede { max-width: 54ch; }
.members { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 16px; width: 100%; border: 0; }
.members li, .members li.open { border: 0; }
.member-btn { flex-direction: column; justify-content: center; padding: 20px 12px; gap: 8px; border: 2px solid transparent; text-align: center; }
.member-btn[aria-expanded=true] { border-color: var(--primary); background: var(--primary-light); }
.member-avatar { width: 72px; height: 72px; object-fit: cover; border-radius: var(--radius-pill); }
.member-name { font-size: 1rem; }
.member-go, .member-tag { font-size: var(--text-caption); }
.pin-card { width: min(340px, 100%); justify-self: center; }
.pin-form { padding: 0; justify-items: stretch; text-align: left; }
.pin-form h2 { margin: 0; font: inherit; }
.pin-form :deep(.pin) { width: 100%; max-width: none; text-align: center; letter-spacing: 0.6em; }
.pin-keypad { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; }
.pin-keypad button { min-height: 48px; border: 1px solid var(--border); border-radius: var(--radius-control); background: var(--cream); color: var(--text); font: inherit; cursor: pointer; }
.pin-keypad button:hover { background: var(--primary-light); }
.add { width: min(420px, 100%); text-align: left; background: var(--surface); padding: 20px; border: 0; border-radius: var(--radius-card); box-shadow: var(--shadow); }
.add-btn { justify-self: center; }
@media(max-width: 600px) {
  .gate-head { padding-top: 16px; }
  .gate-main { padding-top: 8px; }
  .gate-illustration { height: 160px; width: 260px; }
  .members { gap: 8px; }
  .member-btn { padding: 12px 4px; }
  .member-avatar { width: 60px; height: 60px; }
}
</style>
