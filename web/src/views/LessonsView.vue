<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { listLessons, setLessonFavorite, type LessonSummary } from '../api'
import FormError from '../components/FormError.vue'
import BaseCard from '../components/BaseCard.vue'
import FilterPill from '../components/FilterPill.vue'
import StatusBadge from '../components/StatusBadge.vue'
import { session } from '../session'
import { fetchLessonDashboard, type LessonDashboard } from '../lessonDashboardApi'

const route = useRoute()
const router = useRouter()
const q = ref(typeof route.query.q === 'string' ? route.query.q : '')
const filters = [
  { key: 'all', label: '全部' }, { key: 'Easier', label: 'Easier' },
  { key: 'Harder', label: 'Harder' }, { key: 'unfinished', label: '還沒做完' },
  { key: 'favorites', label: '已收藏' },
]
const filter = ref(filters.some(f => f.key === route.query.filter) ? String(route.query.filter) : 'all')
const lessons = ref<LessonSummary[]>([])
const loading = ref(true)
const error = ref('')
const favoriteError = ref('')
const saving = ref(new Set<number>())
const activeSearch = computed(() => q.value.trim() !== '' || filter.value !== 'all')
const dashboard = ref<LessonDashboard>()
const dashboardError = ref('')
const dashboardController = new AbortController()
const failedImages = ref(new Set<number>())
const greeting = computed(() => {
  const hour = new Date().getHours()
  return `${hour < 12 ? '早安' : hour < 18 ? '午安' : '晚安'}，${session.member?.name ?? ''}。`
})
async function loadDashboard() {
  dashboardError.value = ''
  try { dashboard.value = await fetchLessonDashboard(dashboardController.signal) }
  catch (e) { if (!dashboardController.signal.aborted) dashboardError.value = e instanceof Error ? e.message : '學習摘要載入失敗。' }
}
void loadDashboard()
let controller: AbortController | undefined
let timer: ReturnType<typeof setTimeout> | undefined

async function load() {
  controller?.abort()
  const current = new AbortController()
  controller = current
  loading.value = true
  error.value = ''
  const params = new URLSearchParams()
  if (q.value.trim()) params.set('q', q.value.trim())
  if (filter.value === 'Easier' || filter.value === 'Harder') params.set('difficulty', filter.value)
  if (filter.value === 'unfinished' || filter.value === 'favorites') params.set(filter.value, 'true')
  try {
    const result = await listLessons(params, current.signal)
    if (!current.signal.aborted) lessons.value = result
  } catch (e) {
    if (!current.signal.aborted) error.value = e instanceof Error ? e.message : '課程載入失敗，請再試一次。'
  } finally {
    if (!current.signal.aborted) loading.value = false
  }
}

watch([q, filter], () => {
  controller?.abort()
  loading.value = true
  clearTimeout(timer)
  void router.replace({ query: { ...(q.value ? { q: q.value } : {}), ...(filter.value !== 'all' ? { filter: filter.value } : {}) } })
  timer = setTimeout(() => void load(), 180)
})
watch(() => route.query.q, value => { q.value = typeof value === 'string' ? value : '' })
watch(() => route.query.filter, value => { filter.value = filters.some(f => f.key === value) ? String(value) : 'all' })
void load()
onBeforeUnmount(() => { controller?.abort(); dashboardController.abort(); clearTimeout(timer) })

async function toggleFavorite(lesson: LessonSummary) {
  saving.value.add(lesson.id)
  favoriteError.value = ''
  try {
    await setLessonFavorite(lesson.id, !lesson.isFavorite)
    lesson.isFavorite = !lesson.isFavorite
    if (filter.value === 'favorites' && !lesson.isFavorite) lessons.value = lessons.value.filter(l => l.id !== lesson.id)
  } catch (e) {
    favoriteError.value = e instanceof Error ? e.message : '收藏失敗，請再試一次。'
  } finally { saving.value.delete(lesson.id) }
}

function reset() { q.value = ''; filter.value = 'all' }
</script>

<template>
  <section class="lesson-list">
    <div class="list-layout">
      <div class="list-primary">
        <PageHeader title="課程清單" illustration="/images/a03-header-lessons.webp">
          <p class="lede">{{ greeting }}<template v-if="dashboard">今天有 {{ dashboard.newLessonCount }} 課新課程。</template><template v-else>挑一則新聞，繼續今天的英文複習。</template></p>
        </PageHeader>
        <BaseCard v-if="dashboard?.continueLesson" class="continue-card" role="region" aria-label="繼續上次">
          <img class="continue-cover" :src="dashboard.continueLesson.imageUrl && !failedImages.has(dashboard.continueLesson.id) ? dashboard.continueLesson.imageUrl : '/images/a03-header-lessons.webp'" alt="" @error="failedImages.add(dashboard.continueLesson.id)" />
          <div class="continue-copy">
            <h2>繼續上次・讀到第 {{ dashboard.continueLesson.paragraph }} 段</h2>
            <p class="continue-title" lang="en">{{ dashboard.continueLesson.title }}</p>
            <div class="continue-progress"><progress :value="dashboard.continueLesson.progress" max="100" aria-label="上次課程的練習進度"></progress><span>練習 {{ dashboard.continueLesson.progress }}%</span></div>
          </div>
          <RouterLink class="btn" :to="{ name: 'lesson-level', params: { id: dashboard.continueLesson.id, level: dashboard.continueLesson.level }, hash: `#paragraph-${dashboard.continueLesson.paragraph}` }">繼續閱讀</RouterLink>
        </BaseCard>
        <div class="lesson-search">
          <label for="lesson-query">搜尋課程</label>
          <input id="lesson-query" v-model="q" class="input" type="search" placeholder="輸入標題或單字" />
        </div>
        <div class="lesson-filters" role="group" aria-label="篩選課程">
          <FilterPill v-for="f in filters" :key="f.key" :selected="filter === f.key" @click="filter = f.key">{{ f.label }}</FilterPill>
        </div>
        <FormError v-if="favoriteError" :message="favoriteError" />
        <div v-if="error" class="notice" role="alert">
          <p>{{ error }}</p><button class="btn btn-ghost" @click="load">重新載入</button>
        </div>
        <p v-else-if="loading" class="list-status" role="status">正在載入課程…</p>
        <template v-else>
          <div class="list-heading"><h2>{{ filters.find(f => f.key === filter)?.label }}課程</h2><p class="muted" role="status">共 {{ lessons.length }} 課・依日期新到舊</p></div>
          <ul v-if="lessons.length" class="lesson-rows">
            <li v-for="lesson in lessons" :key="lesson.id" class="lesson-row">
              <img class="lesson-cover" :src="lesson.imageUrl && !failedImages.has(lesson.id) ? lesson.imageUrl : '/images/a03-header-lessons.webp'" alt="" loading="lazy" width="78" height="104" @error="failedImages.add(lesson.id)" />
              <div class="lesson-copy">
                <div class="lesson-tags"><StatusBadge :kind="lesson.difficulty === 'Easier' ? 'easier' : 'harder'">{{ lesson.difficulty }}</StatusBadge><time :datetime="lesson.date">{{ lesson.date.replaceAll('-', '/') }}</time><span v-if="lesson.date === dashboard?.today" class="new-badge">新課程</span></div>
                <h3><RouterLink :to="`/lessons/${lesson.id}`" lang="en">{{ lesson.title }}</RouterLink></h3>
                <p lang="en">{{ lesson.summary }}</p>
                <div class="lesson-progress"><progress :value="lesson.progress" max="100" :aria-label="`${lesson.title}的進度`">{{ lesson.progress }}%</progress><span :class="{ good: lesson.progress === 100 }">{{ lesson.progress === 100 ? '練習全部完成' : lesson.progress ? `練習 ${lesson.progress}%` : '還沒開始' }}</span></div>
              </div>
              <button class="favorite-btn" :disabled="saving.has(lesson.id)" :aria-pressed="lesson.isFavorite" :aria-label="`${lesson.isFavorite ? '取消收藏' : '收藏'}：${lesson.title}`" @click="toggleFavorite(lesson)">
                <svg viewBox="0 0 24 24" aria-hidden="true" :class="{ filled: lesson.isFavorite }"><path d="m12 3 2.8 5.7 6.2.9-4.5 4.4 1.1 6.2-5.6-3-5.6 3 1.1-6.2L3 9.6l6.2-.9Z" /></svg>
                <span class="visually-hidden">{{ saving.has(lesson.id) ? '儲存中…' : lesson.isFavorite ? '已收藏' : '收藏' }}</span>
              </button>
            </li>
          </ul>
          <div v-else class="empty">
            <h2>{{ activeSearch ? '找不到符合的課程' : '目前還沒有課程' }}</h2>
            <p>{{ activeSearch ? '試試其他關鍵字，或回到全部課程。' : '課程由排程每天自動同步，同步完成後就會出現在這裡。' }}</p>
            <button v-if="activeSearch" class="btn btn-ghost" @click="reset">清除搜尋與篩選</button>
          </div>
          <p class="progress-help muted">練習進度依可對答案的練習計算，每種交出一次作答就算完成。</p>
        </template>
      </div>
      <aside class="side-stack" aria-label="個人學習摘要">
        <div v-if="dashboardError" class="notice" role="alert"><p>{{ dashboardError }}</p><button class="btn btn-ghost" @click="loadDashboard">重試學習摘要</button></div>
        <template v-else-if="dashboard">
          <BaseCard class="review-card">
            <img src="/images/a08-today-review.webp" alt="" width="200" height="120" />
            <h2>今天的複習</h2>
            <p class="muted">把到期的卡片和錯題再練一次。</p>
            <dl class="due-list"><div><dt>單字卡到期</dt><dd>{{ dashboard.dueFlashcards }} 張</dd></div><div><dt>錯題待重練</dt><dd>{{ dashboard.mistakes }} 題</dd></div></dl>
            <RouterLink class="btn" to="/review">開始複習</RouterLink>
          </BaseCard>
          <BaseCard class="week-card"><h2>這週</h2><p>閱讀 {{ dashboard.weeklyReadLessons }} 課，練習 {{ dashboard.weeklyQuestions }} 題。</p><p class="muted">練習 {{ dashboard.weeklyStudyDays }} 天<template v-if="dashboard.weeklyAccuracy !== null">，正確率 {{ dashboard.weeklyAccuracy }}%</template>。</p><RouterLink to="/stats">看學習統計</RouterLink></BaseCard>
        </template>
        <p v-else role="status" class="muted">正在載入學習摘要…</p>
      </aside>
    </div>
  </section>
</template>

<style scoped>
.list-layout { display: grid; grid-template-columns: minmax(0, 1fr) 268px; gap: 28px; align-items: start; }
.list-primary { min-width: 0; }
.list-primary :deep(.lede) { font-size: var(--text-small); }
.continue-card { display: grid; grid-template-columns: 78px minmax(0, 1fr); gap: 16px; align-items: center; margin-top: 24px; background: var(--warm-accent-light); }
.continue-cover { width: 78px; height: 78px; border-radius: var(--radius-control); object-fit: cover; }
.continue-copy h2 { font-size: var(--text-caption); color: var(--warm-ink); font-weight: var(--weight-heading); }
.continue-title { font-size: 19px; font-weight: var(--weight-heading); line-height: 1.45; margin-block: 4px 8px; overflow-wrap: anywhere; }
.continue-progress { display: flex; align-items: center; flex-wrap: wrap; gap: 10px; font-size: var(--text-caption); }
.continue-progress progress { width: 110px; }
.continue-card > .btn { grid-column: 1 / -1; }
.lesson-search { display: grid; gap: 6px; margin-top: 24px; }
.lesson-search label { font-size: var(--text-small); font-weight: var(--weight-heading); }
.lesson-search .input { max-width: none; border-color: var(--border); }
.lesson-filters { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 16px; }
.lesson-filters :deep(.filter-pill) { padding-inline: 14px; }
.list-heading { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px; margin-block: 24px 14px; }
.list-heading h2 { font-size: var(--text-section); }
.list-heading p, .list-status, .progress-help { font-size: var(--text-caption); }
.list-status { margin-block: 24px; }
.lesson-rows { list-style: none; display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px; padding: 0; margin: 0; }
.lesson-row { position: relative; display: grid; grid-template-columns: 78px minmax(0, 1fr); gap: 16px; padding: 20px; border-radius: var(--radius-card); background: var(--surface); box-shadow: var(--shadow); transition: box-shadow 160ms ease-out; }
.lesson-row:hover { box-shadow: var(--shadow-hover); }
.lesson-cover { width: 78px; height: 104px; object-fit: cover; border-radius: var(--radius-control); background: var(--primary-light); }
.lesson-copy { min-width: 0; }
.lesson-tags { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; padding-right: 28px; font-size: 12px; color: var(--muted); }
.new-badge { border-radius: var(--radius-pill); padding: 2px 8px; background: var(--warm-accent-light); color: var(--warm-ink); }
.lesson-copy h3 { margin-block: 6px 4px; font-size: 17px; line-height: 1.45; font-weight: var(--weight-heading); overflow-wrap: anywhere; }
.lesson-copy h3 a { text-decoration: none; }
.lesson-copy h3 a:hover { text-decoration: underline; }
.lesson-copy p { display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; color: var(--muted); font-size: var(--text-small); overflow-wrap: anywhere; }
.lesson-progress { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin-top: 10px; font-size: var(--text-caption); color: var(--muted); }
.lesson-progress progress { width: 110px; }
.favorite-btn { position: absolute; top: 8px; right: 8px; display: grid; place-items: center; width: 44px; height: 44px; padding: 12px; border: 0; border-radius: var(--radius-control); background: transparent; color: var(--muted); cursor: pointer; }
.favorite-btn:hover { background: var(--warm-accent-light); }
.favorite-btn[aria-pressed=true] { color: var(--warm-ink); }
.favorite-btn:disabled { opacity: .6; cursor: wait; }
.favorite-btn svg { width: 20px; height: 20px; fill: none; stroke: currentColor; stroke-width: 1.7; }
.favorite-btn svg.filled { fill: currentColor; }
progress { height: 6px; border: 0; border-radius: var(--radius-pill); overflow: hidden; background: var(--primary-light); accent-color: var(--primary); }
progress::-webkit-progress-bar { background: var(--primary-light); }
progress::-webkit-progress-value { background: var(--primary); border-radius: var(--radius-pill); }
progress::-moz-progress-bar { background: var(--primary); }
.progress-help { margin-top: 16px; }
.side-stack { display: grid; gap: 20px; padding-top: 18px; min-width: 0; }
.side-stack h2 { font-size: var(--text-section); margin-bottom: 8px; }
.review-card > img { display: block; width: 100%; height: 132px; object-fit: contain; margin-bottom: 16px; }
.review-card > p, .week-card p { font-size: var(--text-small); }
.due-list { margin-block: 18px; }
.due-list > div { display: flex; justify-content: space-between; gap: 8px; padding-block: 10px; border-bottom: 1px solid var(--border); font-size: var(--text-small); }
.due-list dd { margin: 0; font-weight: var(--weight-heading); color: var(--primary-ink); font-variant-numeric: tabular-nums; }
.review-card > .btn { width: 100%; }
.week-card > a { display: inline-flex; align-items: center; min-height: 44px; margin-top: 8px; color: var(--primary-ink); font-size: var(--text-small); }
@media (min-width: 1240px) { .continue-card { grid-template-columns: 78px minmax(0, 1fr) auto; } .continue-card > .btn { grid-column: auto; } }
@media (min-width: 861px) and (max-width: 1239px) { .lesson-rows { grid-template-columns: minmax(0, 1fr); } }
@media (max-width: 1120px) { .list-layout { grid-template-columns: minmax(0, 1fr); } .side-stack { grid-template-columns: repeat(2, minmax(0, 1fr)); padding-top: 0; } }
@media (max-width: 580px) { .lesson-rows, .side-stack { grid-template-columns: minmax(0, 1fr); } .lesson-row { padding: 16px; gap: 12px; } .lesson-copy h3 { font-size: 16px; } .lesson-tags { gap: 6px; } .lesson-filters :deep(.filter-pill) { padding-inline: 13px; } }
@media (prefers-reduced-motion: reduce) { .lesson-row { transition: none; } }
</style>
