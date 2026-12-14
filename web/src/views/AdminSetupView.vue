<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { setupAdmin } from '../adminApi'
import { setAdmin } from '../adminSession'
import FormError from '../components/FormError.vue'
import PasswordField from '../components/PasswordField.vue'

const router = useRouter()

const username = ref('')
const password = ref('')
const passwordAgain = ref('')
const error = ref('')
const saving = ref(false)

async function submit() {
  if (saving.value) return
  error.value = ''
  const name = username.value.trim()
  if (!name) {
    error.value = '請輸入管理員帳號。'
    document.getElementById('setup-username')?.focus()
    return
  }
  if (password.value.length < 8) {
    error.value = '密碼至少要 8 個字元。'
    document.getElementById('setup-password')?.focus()
    return
  }
  if (password.value !== passwordAgain.value) {
    error.value = '兩次輸入的密碼不一樣，請再確認。'
    document.getElementById('setup-password-again')?.focus()
    return
  }
  saving.value = true
  try {
    const status = await setupAdmin(name, password.value)
    setAdmin(status.username)
    await router.replace({ name: 'members' })
  } catch (e) {
    error.value = e instanceof Error ? e.message : '設定失敗，請稍後再試。'
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="gate">
    <header class="gate-head">
      <div class="logo">News <b>English</b> 複習</div>
    </header>

    <main id="main" class="gate-main" tabindex="-1">
      <h1>首次設定</h1>
      <p class="lede">
        先為這個網站設定一組管理員帳號和密碼。管理員不是家庭成員，沒有學習紀錄，
        負責協助家人重設忘記的 PIN，以及管理同步排程。設定完成後，這一頁就不能再使用。
      </p>

      <form class="stack" novalidate @submit.prevent="submit">
        <div class="field">
          <label for="setup-username">管理員帳號</label>
          <input
            id="setup-username"
            v-model="username"
            class="input wide"
            type="text"
            maxlength="30"
            autocomplete="username"
            autocapitalize="none"
            spellcheck="false"
            aria-describedby="setup-username-hint"
          />
          <p id="setup-username-hint" class="hint">英文、數字、點、底線或連字號，最多 30 個字。</p>
        </div>
        <PasswordField v-model="password" input-id="setup-password" label="密碼" hint="至少 8 個字元。忘記時要在主機上用指令重設，請記好。" autocomplete="new-password" />
        <PasswordField v-model="passwordAgain" input-id="setup-password-again" label="再輸入一次密碼" autocomplete="new-password" />
        <FormError v-if="error" :message="error" />
        <div class="form-actions">
          <button class="btn" type="submit" :disabled="saving">{{ saving ? '建立中…' : '建立管理員' }}</button>
        </div>
      </form>
    </main>
  </div>
</template>
