<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import { ref, watchEffect } from 'vue'
import { useRouter } from 'vue-router'
import { changePin, deleteMe, renameMe } from '../api'
import FormError from '../components/FormError.vue'
import PinField from '../components/PinField.vue'
import { session, setMember } from '../session'

const router = useRouter()

// 名稱
const name = ref('')
const nameError = ref('')
const nameSaved = ref(false)
const savingName = ref(false)
watchEffect(() => {
  if (!name.value && session.member) name.value = session.member.name
})

async function saveName() {
  nameSaved.value = false
  nameError.value = ''
  if (!name.value.trim()) {
    nameError.value = '名稱不能空白。'
    return
  }
  savingName.value = true
  try {
    setMember(await renameMe(name.value.trim()))
    name.value = session.member?.name ?? name.value
    nameSaved.value = true
  } catch (error) {
    nameError.value = error instanceof Error ? error.message : '儲存失敗，請稍後再試。'
  } finally {
    savingName.value = false
  }
}

// 修改 PIN
const oldPin = ref('')
const newPin = ref('')
const newPinAgain = ref('')
const pinError = ref('')
const pinSaved = ref(false)
const savingPin = ref(false)

async function savePin() {
  pinSaved.value = false
  pinError.value = ''
  if (oldPin.value.length !== 4) {
    pinError.value = '請輸入目前的 4 位數 PIN。'
    return
  }
  if (newPin.value.length !== 4) {
    pinError.value = '新的 PIN 必須是 4 位數字。'
    return
  }
  if (newPin.value !== newPinAgain.value) {
    pinError.value = '兩次輸入的新 PIN 不一樣，請再確認。'
    return
  }
  savingPin.value = true
  try {
    await changePin(oldPin.value, newPin.value)
    oldPin.value = newPin.value = newPinAgain.value = ''
    pinSaved.value = true
  } catch (error) {
    pinError.value = error instanceof Error ? error.message : '修改失敗，請稍後再試。'
    oldPin.value = ''
  } finally {
    savingPin.value = false
  }
}

// 刪除成員
const confirming = ref(false)
const deletePin = ref('')
const deleteError = ref('')
const deleting = ref(false)

async function removeMember() {
  deleteError.value = ''
  if (deletePin.value.length !== 4) {
    deleteError.value = '請輸入 4 位數 PIN 確認刪除。'
    return
  }
  deleting.value = true
  try {
    await deleteMe(deletePin.value)
    setMember(null)
    await router.replace({ name: 'members' })
  } catch (error) {
    deleteError.value = error instanceof Error ? error.message : '刪除失敗，請稍後再試。'
    deletePin.value = ''
  } finally {
    deleting.value = false
  }
}
</script>

<template>
  <section class="settings">
    <PageHeader title="成員設定" illustration="/images/a07-header-admin.webp"><p class="lede">這裡改的是{{ session.member?.name }}自己的設定，不會影響其他成員。</p></PageHeader>

    <form class="block" novalidate @submit.prevent="saveName">
      <h2>名稱</h2>
      <div class="field">
        <label for="member-name">顯示的名稱</label>
        <input id="member-name" v-model="name" class="input" type="text" maxlength="20" autocomplete="off" />
      </div>
      <FormError v-if="nameError" :message="nameError" />
      <p v-if="nameSaved" class="saved" role="status">已儲存。</p>
      <div class="form-actions">
        <button class="btn" type="submit" :disabled="savingName">{{ savingName ? '儲存中…' : '儲存名稱' }}</button>
      </div>
    </form>

    <form class="block" novalidate @submit.prevent="savePin">
      <h2>修改 PIN</h2>
      <PinField v-model="oldPin" label="目前的 PIN" />
      <PinField v-model="newPin" label="新的 PIN（4 位數）" />
      <PinField v-model="newPinAgain" label="再輸入一次新的 PIN" />
      <FormError v-if="pinError" :message="pinError" />
      <p v-if="pinSaved" class="saved" role="status">PIN 已更新。其他裝置上的登入會失效，需要用新的 PIN 重新進入。</p>
      <div class="form-actions">
        <button class="btn" type="submit" :disabled="savingPin">{{ savingPin ? '更新中…' : '更新 PIN' }}</button>
      </div>
    </form>

    <form class="block danger" novalidate @submit.prevent="removeMember">
      <h2>刪除成員</h2>
      <p>刪除後，{{ session.member?.name }}的收藏、進度、錯題、單字卡與筆記會一併刪除，無法復原。</p>
      <template v-if="confirming">
        <PinField v-model="deletePin" label="輸入 PIN 確認刪除" />
        <FormError v-if="deleteError" :message="deleteError" />
        <div class="form-actions">
          <button class="btn btn-danger" type="submit" :disabled="deleting">{{ deleting ? '刪除中…' : '確定刪除' }}</button>
          <button class="btn btn-ghost" type="button" @click="confirming = false; deletePin = ''; deleteError = ''">取消</button>
        </div>
      </template>
      <div v-else class="form-actions">
        <button class="btn btn-ghost btn-danger-ghost" type="button" @click="confirming = true">刪除這位成員…</button>
      </div>
    </form>
  </section>
</template>
