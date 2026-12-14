<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { RouterLink, RouterView, useRoute, useRouter } from 'vue-router'
import SyncFoot from './components/SyncFoot.vue'
import AppIcon from './components/AppIcon.vue'
import SearchBar from './components/SearchBar.vue'
import ThemeSelect from './components/ThemeSelect.vue'
import AvatarPicker from './components/AvatarPicker.vue'
import { avatarSrc } from './avatars'
import { adminSession } from './adminSession'
import { session } from './session'

const route = useRoute()
const router = useRouter()
const menuOpen = ref(false)
const memberMenuOpen = ref(false)
const avatarOpen = ref(false)
const avatarSaved = ref('')
const avatarTrigger = ref<HTMLButtonElement>()
const memberControl = ref<HTMLElement>()
function closeMemberMenu() {
  memberMenuOpen.value = false
  avatarTrigger.value?.focus()
}
function dismissMemberMenu(event: PointerEvent) {
  if (!memberControl.value?.contains(event.target as Node)) memberMenuOpen.value = false
}
onMounted(() => document.addEventListener('pointerdown', dismissMemberMenu))
onBeforeUnmount(() => document.removeEventListener('pointerdown', dismissMemberMenu))
async function closeAvatar() { avatarOpen.value = false; await nextTick(); avatarTrigger.value?.focus() }
const searchOpen = ref(false)
const query = ref('')
const lessonTitle = ref('課程')
const inLesson = computed(() => !!route.params.id && route.path.startsWith('/lessons/'))
const navigation = [
  { to: '/lessons', label: '課程清單', short: '課程', icon: 'book' },
  { to: '/review', label: '錯題與單字卡', short: '複習', icon: 'review' },
  { to: '/stats', label: '學習統計', short: '統計', icon: 'stats' },
  { to: '/notes', label: '筆記', short: '筆記', icon: 'notes' },
]
function isCurrent(path: string) { return route.path === path || (path === '/lessons' && inLesson.value) }
function leaveMemberMenu(event: FocusEvent) {
  if (!(event.currentTarget as HTMLElement).contains(event.relatedTarget as Node | null)) memberMenuOpen.value = false
}
function search() {
  searchOpen.value = false
  void router.push({ path: '/lessons', query: query.value.trim() ? { q: query.value.trim() } : {} })
}
watch(() => route.fullPath, () => { menuOpen.value = false; searchOpen.value = false; memberMenuOpen.value = false; avatarOpen.value = false })
// 課名由課程頁載入的 API 資料提供；不額外重複取課程。
const titleObserver = new MutationObserver(() => { lessonTitle.value = document.title.split('｜')[0] || '課程' })
titleObserver.observe(document.querySelector('title')!, { childList: true })
onBeforeUnmount(() => titleObserver.disconnect())
</script>

<template>
  <a class="skip-link" href="#main">跳到主要內容</a>
  <div v-if="route.meta.gate" class="gate-theme"><ThemeSelect /></div>
  <RouterView v-if="route.meta.gate" />
  <div v-else class="shell" :class="{ 'shell--lesson': inLesson }" @keydown.esc="menuOpen = false; searchOpen = false">
    <header class="topbar" :class="{ 'topbar--lesson': inLesson }">
      <RouterLink v-if="inLesson" class="mobile-only lesson-back" to="/lessons" aria-label="返回課程清單"><AppIcon name="back" /></RouterLink>
      <button v-else class="icon-button mobile-only" aria-label="主選單" :aria-expanded="menuOpen" aria-controls="app-sidebar" @click="menuOpen = !menuOpen"><AppIcon name="menu" /></button>
      <span v-if="inLesson" class="mobile-only mobile-lesson-title">{{ lessonTitle }}</span>
      <RouterLink v-else class="logo mobile-only" to="/lessons"><AppIcon name="book" /><b>EnglishNews</b></RouterLink>
      <SearchBar v-model="query" class="desktop-search" label="全站搜尋" @search="search" />
      <div class="topbar-actions">
        <button class="icon-button mobile-only" aria-label="開啟搜尋" :aria-expanded="searchOpen" @click="searchOpen = !searchOpen"><AppIcon name="search" /></button>
        <ThemeSelect class="desktop-only" />
        <div v-if="session.member" ref="memberControl" class="member-control" @keydown.esc="closeMemberMenu" @focusout="leaveMemberMenu">
          <button ref="avatarTrigger" class="member-avatar" type="button" :aria-label="`${session.member.name}的頭像選單`" :aria-expanded="memberMenuOpen" aria-controls="member-menu" @click="memberMenuOpen = !memberMenuOpen"><img :src="avatarSrc(session.member.avatarIndex)" alt="" width="44" height="44" /></button>
          <div v-if="memberMenuOpen" id="member-menu" class="member-menu" role="group" aria-label="成員操作">
            <button class="member-menu-item" type="button" @click="avatarOpen = true; memberMenuOpen = false"><AppIcon name="avatar" :size="20" /><span>換頭像</span></button>
            <RouterLink class="member-menu-item" to="/members"><AppIcon name="members" :size="20" /><span>切換成員</span></RouterLink>
          </div>
        </div>
        <RouterLink v-else class="member-avatar" to="/members" aria-label="選擇成員"><span>{{ (adminSession.username || '家').slice(0, 1) }}</span></RouterLink>
        <div class="member-summary desktop-only"><b>{{ session.member?.name || adminSession.username }}</b><RouterLink to="/members">切換成員</RouterLink></div>
      </div>
    </header>
    <div v-if="searchOpen" class="mobile-search"><SearchBar v-model="query" label="全站搜尋" @search="search" /></div>
    <button v-if="menuOpen" class="nav-backdrop" aria-label="關閉主選單" @click="menuOpen = false" />
    <aside id="app-sidebar" class="side" :class="{ 'side--open': menuOpen }">
      <RouterLink class="logo" to="/lessons"><AppIcon name="book" :size="30" /><b>EnglishNews</b></RouterLink>
      <p class="side-caption">每天一點，讓英文走進生活</p>
      <nav class="side-nav" aria-label="主選單">
        <RouterLink v-for="item in navigation" :key="item.to" :to="item.to" :class="{ 'is-current': isCurrent(item.to) }" :aria-current="isCurrent(item.to) ? 'page' : undefined"><AppIcon :name="item.icon" />{{ item.label }}</RouterLink>
        <div class="nav-secondary">
          <template v-if="adminSession.username">
            <RouterLink to="/admin/sync" active-class="is-current"><AppIcon name="settings" />排程管理</RouterLink>
            <RouterLink to="/admin/members" active-class="is-current"><AppIcon name="settings" />成員管理</RouterLink>
            <RouterLink to="/admin/account" active-class="is-current"><AppIcon name="settings" />管理員帳號</RouterLink>
          </template>
          <RouterLink to="/status" active-class="is-current"><AppIcon name="settings" />系統狀態</RouterLink>
          <RouterLink v-if="session.member" to="/settings" active-class="is-current"><AppIcon name="settings" />成員設定</RouterLink>
        </div>
      </nav>
      <ThemeSelect class="mobile-only" />
      <img class="sidebar-illustration" src="/images/a01-sidebar-reader.webp" width="208" height="208" alt="" />
      <SyncFoot v-if="adminSession.username" />
    </aside>
    <main id="main" class="main" tabindex="-1"><RouterView /></main>
    <span class="visually-hidden" role="status">{{ avatarSaved }}</span>
    <AvatarPicker v-if="avatarOpen && session.member" :member="session.member" @close="closeAvatar" @saved="avatarSaved = '頭像已更新。'" />
    <nav class="bottom-tabs" aria-label="手機分頁">
      <RouterLink v-for="item in navigation" :key="item.to" :to="item.to" :class="{ 'is-current': isCurrent(item.to) }" :aria-current="isCurrent(item.to) ? 'page' : undefined"><span><AppIcon :name="item.icon" /></span>{{ item.short }}</RouterLink>
    </nav>
  </div>
</template>

<style scoped>
.member-control { position: relative; }
.member-avatar { padding: 0; border: 0; cursor: pointer; }
.member-avatar img { border-radius: var(--radius-pill); }
.member-menu { position: absolute; top: calc(100% + var(--space-2)); right: 0; display: grid; gap: var(--space-2); padding: var(--space-2); min-width: 176px; background: var(--surface); border-radius: var(--radius-card); box-shadow: var(--shadow); z-index: 50; }
.member-menu-item { display: flex; align-items: center; justify-content: center; gap: var(--space-2); min-height: 44px; padding: var(--space-2) var(--space-3); border: 0; border-radius: var(--radius-control); background: transparent; color: var(--primary-ink); font: inherit; font-weight: var(--weight-heading); line-height: var(--line-body); text-align: center; text-decoration: none; white-space: nowrap; cursor: pointer; }
.member-menu-item svg { flex: none; }
@media (hover: hover) { .member-menu-item:hover { background: var(--primary-light); } }
.member-menu-item:focus-visible { background: var(--primary-light); outline: 2px solid var(--primary-ink); outline-offset: 2px; }
.member-menu-item:active { background: var(--primary-button); color: var(--primary-button-text); }
</style>
