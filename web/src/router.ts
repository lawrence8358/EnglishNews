import { createRouter, createWebHistory } from 'vue-router'
import { adminSession, refreshAdmin } from './adminSession'
import { refreshSession } from './session'

declare module 'vue-router' {
  interface RouteMeta {
    title?: string
    /** 需要通過 PIN 驗證的成員身分；沒有就導向成員選擇。 */
    requiresMember?: boolean
    /** 需要管理員身分；沒有就導向管理員登入。 */
    requiresAdmin?: boolean
    /** 成員或管理員任一種身分就可以；都沒有就導向成員選擇。 */
    requiresSignIn?: boolean
    /** 進站畫面：不顯示左側選單。 */
    gate?: boolean
  }
}

// 使用 history 模式：ASP.NET Core 對前端路由回傳 index.html（SPA fallback），
// 所以直接開 /lessons 或重新整理都不會 404。
export const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', redirect: { name: 'lessons' } },
    { path: '/members', name: 'members', component: () => import('./views/MembersView.vue'), meta: { title: '選擇成員', gate: true } },
    { path: '/lessons', name: 'lessons', component: () => import('./views/LessonsView.vue'), meta: { title: '課程清單', requiresMember: true } },
    // 課程頁：網址反映課程與難度（/lessons/12/level-3）；沒指定難度時由頁面換成該課的預設難度
    { path: '/lessons/:id(\\d+)', name: 'lesson', component: () => import('./views/LessonView.vue'), meta: { title: '課程', requiresMember: true } },
    { path: '/lessons/:id(\\d+)/level-:level(\\d)', name: 'lesson-level', component: () => import('./views/LessonView.vue'), meta: { title: '課程', requiresMember: true } },
    { path: '/stats', name: 'stats', component: () => import('./views/StatsView.vue'), meta: { title: '學習統計', requiresMember: true } },
    { path: '/notes', name: 'notes', component: () => import('./views/NotesView.vue'), meta: { title: '筆記', requiresMember: true } },
    // 錯題與單字卡：複習我自己的單字卡（間隔重複）
    { path: '/review', name: 'review', component: () => import('./views/ReviewView.vue'), meta: { title: '錯題與單字卡', requiresMember: true } },
    { path: '/settings', name: 'settings', component: () => import('./views/SettingsView.vue'), meta: { title: '成員設定', requiresMember: true } },
    // 首次進站：系統還沒有管理員時，所有頁面都先導到這裡
    { path: '/setup', name: 'setup', component: () => import('./views/AdminSetupView.vue'), meta: { title: '首次設定', gate: true } },
    { path: '/admin/login', name: 'admin-login', component: () => import('./views/AdminLoginView.vue'), meta: { title: '管理員登入', gate: true } },
    // 管理功能只給管理員
    { path: '/admin/sync', name: 'admin-sync', component: () => import('./views/SyncAdminView.vue'), meta: { title: '排程管理', requiresAdmin: true } },
    { path: '/admin/members', name: 'admin-members', component: () => import('./views/AdminMembersView.vue'), meta: { title: '成員管理', requiresAdmin: true } },
    { path: '/admin/account', name: 'admin-account', component: () => import('./views/AdminAccountView.vue'), meta: { title: '管理員帳號', requiresAdmin: true } },
    // 系統狀態要登入（成員或管理員）才看得到：未登入只能看到首次設定、成員選擇與管理員登入
    { path: '/status', name: 'status', component: () => import('./views/HomeView.vue'), meta: { title: '系統狀態', requiresSignIn: true } },
    { path: '/:pathMatch(.*)*', name: 'not-found', component: () => import('./views/NotFoundView.vue'), meta: { title: '找不到頁面' } },
  ],
})

// 進入需要成員身分的頁面前，每次都向伺服器確認身分：
// 沒有通過 PIN 驗證（沒進站、登入失效、成員已被刪除）就導向成員選擇，登入後再回到原本要去的頁面。
router.beforeEach(async (to, from) => {
  // 同一頁只換查詢參數（例如課程頁切換分頁 ?tab=practice）：身分沒有變，不必再問伺服器
  if (from.matched.length > 0 && to.path === from.path) return true
  // 先確認管理員狀態（每次換頁都問，側邊欄才知道目前是不是管理員）：
  // 系統還沒有管理員時，任何頁面都導到首次設定；管理頁沒有管理員身分就導向管理員登入
  try {
    await refreshAdmin()
  } catch {
    // 連不上伺服器時先放行，頁面自己的 API 呼叫會顯示錯誤
    return true
  }
  if (adminSession.setupRequired) return to.name === 'setup' ? true : { name: 'setup' }
  if (to.name === 'setup') return { name: 'members' }
  if (to.meta.requiresAdmin && !adminSession.username) {
    return { name: 'admin-login', query: { redirect: to.fullPath } }
  }

  if (to.meta.requiresAdmin || (to.meta.requiresSignIn && adminSession.username)) {
    // 管理員也可能同時選了自己的成員；重新整理管理頁仍顯示該成員的頭像。
    try { await refreshSession() } catch { /* 頁面各自提供連線失敗提示。 */ }
    return true
  }
  if (!to.meta.requiresMember && !to.meta.requiresSignIn) return true
  try {
    if (await refreshSession()) return true
  } catch {
    // 連不上伺服器時先放行，頁面自己的 API 呼叫會顯示錯誤；導去選成員只會讓人更困惑
    return true
  }
  return { name: 'members', query: { redirect: to.fullPath } }
})

router.afterEach((to) => {
  const title = typeof to.meta.title === 'string' ? to.meta.title : ''
  document.title = title ? `${title}｜News English 複習` : 'News English 複習'
})
