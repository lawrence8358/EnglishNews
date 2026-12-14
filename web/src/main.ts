import { createApp } from 'vue'
import App from './App.vue'
import { setAdminUnauthorizedHandler, setUnauthorizedHandler } from './api'
import { setAdmin } from './adminSession'
import { router } from './router'
import { setMember } from './session'
import '@fontsource-variable/noto-sans-tc'
import './tokens.css'
import './styles.css'
import './shell.css'
import './theme'

// 個人資料端點回 401：登入失效了，清掉目前成員並導向成員選擇（登入後回到原本的頁面）
setUnauthorizedHandler(() => {
  setMember(null)
  const current = router.currentRoute.value
  if (current.name !== 'members') {
    void router.replace({ name: 'members', query: { redirect: current.fullPath } })
  }
})

// 管理端點回 401：管理員登入失效了，導向管理員登入（登入後回到原本的頁面）
setAdminUnauthorizedHandler(() => {
  setAdmin(null)
  const current = router.currentRoute.value
  if (current.name !== 'admin-login') {
    void router.replace({ name: 'admin-login', query: { redirect: current.fullPath } })
  }
})

createApp(App).use(router).mount('#app')
