<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { adminSignOut, changeAdminPassword } from '../adminApi'
import { adminSession, setAdmin } from '../adminSession'
import FormError from '../components/FormError.vue'
import PasswordField from '../components/PasswordField.vue'
import AlignerAdmin from '../components/AlignerAdmin.vue'

const router = useRouter()

const oldPassword = ref('')
const newPassword = ref('')
const newPasswordAgain = ref('')
const error = ref('')
const saved = ref(false)
const saving = ref(false)

async function savePassword() {
  if (saving.value) return
  saved.value = false
  error.value = ''
  if (!oldPassword.value) {
    error.value = '請輸入目前的密碼。'
    return
  }
  if (newPassword.value.length < 8) {
    error.value = '新的密碼至少要 8 個字元。'
    return
  }
  if (newPassword.value !== newPasswordAgain.value) {
    error.value = '兩次輸入的新密碼不一樣，請再確認。'
    return
  }
  saving.value = true
  try {
    await changeAdminPassword(oldPassword.value, newPassword.value)
    oldPassword.value = newPassword.value = newPasswordAgain.value = ''
    saved.value = true
  } catch (e) {
    error.value = e instanceof Error ? e.message : '修改失敗，請稍後再試。'
    oldPassword.value = ''
  } finally {
    saving.value = false
  }
}

async function signOut() {
  try {
    await adminSignOut()
  } finally {
    setAdmin(null)
    await router.replace({ name: 'members' })
  }
}
</script>

<template>
  <section class="settings admin-account">
    <PageHeader title="管理員帳號" illustration="/images/a07-header-admin.webp"><p class="lede">目前以管理員「{{ adminSession.username }}」登入。</p></PageHeader>

    <form class="block" novalidate @submit.prevent="savePassword">
      <h2>修改密碼</h2>
      <PasswordField v-model="oldPassword" label="目前的密碼" autocomplete="current-password" />
      <PasswordField v-model="newPassword" label="新的密碼" hint="至少 8 個字元。" autocomplete="new-password" />
      <PasswordField v-model="newPasswordAgain" label="再輸入一次新的密碼" autocomplete="new-password" />
      <FormError v-if="error" :message="error" />
      <p v-if="saved" class="saved" role="status">密碼已更新。其他裝置上的管理員登入會失效，需要用新的密碼重新登入。</p>
      <div class="form-actions">
        <button class="btn" type="submit" :disabled="saving">{{ saving ? '更新中…' : '更新密碼' }}</button>
      </div>
    </form>

    <AlignerAdmin />
    <div class="block">
      <h2>登出</h2>
      <p>登出後，這個瀏覽器就不能使用管理功能，家人的身分不受影響。</p>
      <div class="form-actions">
        <button class="btn btn-ghost" type="button" @click="signOut">登出管理員</button>
      </div>
    </div>
  </section>
</template>

<style scoped>
.admin-account .block { background: var(--surface); padding: 24px; border: 0; border-radius: var(--radius-card); box-shadow: var(--shadow); }
.admin-account :deep(.input) { width: min(100%, 360px); }
.admin-account h2 { font-size: var(--text-section); }
@media(max-width: 600px) { .admin-account .block { padding: 20px; } }
</style>
