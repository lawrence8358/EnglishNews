<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { adminSignIn } from '../adminApi'
import { adminSession, setAdmin } from '../adminSession'
import FormError from '../components/FormError.vue'
import PasswordField from '../components/PasswordField.vue'

const route = useRoute()
const router = useRouter()

const username = ref('')
const password = ref('')
const error = ref('')
const signingIn = ref(false)

function destination() {
  const redirect = route.query.redirect
  // 只接受站內的管理頁（或回到成員選擇頁新增成員），避免被帶去別的網址
  return typeof redirect === 'string' && (redirect.startsWith('/admin/') || redirect === '/members') ? redirect : '/admin/members'
}

onMounted(() => {
  // 已經是管理員就不必再登入
  if (adminSession.username) void router.replace(destination())
})

async function submit() {
  if (signingIn.value) return
  error.value = ''
  if (!username.value.trim() || !password.value) {
    error.value = '請輸入管理員帳號和密碼。'
    return
  }
  signingIn.value = true
  try {
    const status = await adminSignIn(username.value.trim(), password.value)
    setAdmin(status.username)
    await router.replace(destination())
  } catch (e) {
    password.value = ''
    error.value = e instanceof Error ? e.message : '登入失敗，請稍後再試。'
    document.getElementById('login-password')?.focus()
  } finally {
    signingIn.value = false
  }
}
</script>

<template>
  <div class="gate admin-login-gate">
    <header class="gate-head">
      <div class="logo">News <b>English</b> 複習</div>
    </header>

    <main id="main" class="gate-main" tabindex="-1">
      <h1>管理員登入</h1>
      <p class="lede">管理員可以幫家人重設忘記的 PIN、管理同步排程。家人請回到成員選擇，用自己的 PIN 進入。</p>

      <form class="stack" novalidate @submit.prevent="submit">
        <div class="field">
          <label for="login-username">管理員帳號</label>
          <input
            id="login-username"
            v-model="username"
            class="input wide"
            type="text"
            maxlength="30"
            autocomplete="username"
            autocapitalize="none"
            spellcheck="false"
          />
        </div>
        <PasswordField v-model="password" input-id="login-password" label="密碼" autocomplete="current-password" />
        <FormError v-if="error" :message="error" />
        <p v-if="error" class="hint">輸錯多次時，系統會讓你稍等幾秒再驗證。</p>
        <div class="form-actions">
          <button class="btn" type="submit" :disabled="signingIn">{{ signingIn ? '驗證中…' : '登入' }}</button>
        </div>
      </form>

      <p class="back"><RouterLink :to="{ name: 'members' }">回到成員選擇</RouterLink></p>
    </main>
  </div>
</template>

<style scoped>
.admin-login-gate { border: 0; }
.gate-head, .gate-main { max-width: 560px; margin: auto; }
.gate-head { padding-top: 48px; color: var(--primary-ink); }
.stack { background: var(--surface); padding: 24px; border-radius: var(--radius-card); box-shadow: var(--shadow); }
</style>
