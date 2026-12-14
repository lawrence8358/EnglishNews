<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { fetchLearningStats, type LearningStats } from '../api'
import StatCard from './StatCard.vue'
import BaseCard from './BaseCard.vue'
import AppIcon from './AppIcon.vue'
import StatusBadge from './StatusBadge.vue'

const stats = ref<LearningStats>()
const loading = ref(true)
const error = ref('')
let controller: AbortController | undefined
async function load() {
  controller?.abort()
  const request = new AbortController()
  controller = request
  loading.value = true; error.value = ''
  try { const data = await fetchLearningStats(request.signal); if (!request.signal.aborted) stats.value = data }
  catch (e) { if (!request.signal.aborted) error.value = e instanceof Error ? e.message : '暫時無法取得學習統計。' }
  finally { if (!request.signal.aborted) loading.value = false }
}
const accuracy = (value: number | null) => value === null ? '尚無紀錄' : `${value}%`
const names: Record<string, string> = { 'verb-tense': '動詞時態', articles: '冠詞', prepositions: '介系詞', jumble: '重組句子', 'word-pairs': '二選一', spelling: '聽音拼字', dictation: '聽寫', 'no-letters': '去掉字母還原', 'vocabulary-match': '單字配對', 'synonym-match': '同義字配對', 'phrase-match': '片語配對', 'reading-quiz': '閱讀測驗', 'true-false': '是非題', 'listening-choice': '聽力選擇', 'listening-gap': '聽力填空', 'paragraph-choice-a': '段落選詞（一）', 'paragraph-choice-b': '段落選詞（二）', 'discussion-questions': '重組問句' }
onMounted(load)
onBeforeUnmount(() => controller?.abort())
</script>

<template>
  <section aria-label="我的學習統計" :aria-busy="loading">
    <p v-if="loading" role="status">正在整理學習紀錄…</p>
    <div v-else-if="error" class="notice notice-bad" role="alert"><p>{{ error }}</p><button type="button" class="btn" @click="load">重新載入統計</button></div>
    <template v-else-if="stats">
      <div class="learning-stats">
        <StatCard label="連續學習" :value="`${stats.streakDays} 天`"><template #icon><AppIcon name="review" /></template></StatCard>
        <StatCard label="近 7 天正確率" :value="accuracy(stats.recentAccuracy)"><template #icon><AppIcon name="stats" /></template></StatCard>
        <StatCard label="已完成課程" :value="`${stats.completedLessons} 課`"><template #icon><AppIcon name="book" /></template></StatCard>
        <StatCard label="這週練習活躍分鐘" :value="`${stats.weeklyActiveMinutes} 分鐘`"><template #icon><AppIcon name="stats" /></template></StatCard>
      </div>
      <p v-if="stats.overallAccuracy === null" class="stats-help">還沒有作答紀錄，從一課練習開始累積。</p>
      <div class="stats-grid">
        <BaseCard class="calendar-panel"><h2>每天的學習 <small>最近 12 週</small></h2>
          <div class="calendar" aria-label="最近 84 天的作答與複習次數">
            <span v-for="day in stats.calendar" :key="day.date" class="day" :class="{ today: day.date === stats.today }" :data-level="Math.min(3, day.count)" :title="`${day.date}：${day.count} 次`" tabindex="0" :aria-label="`${day.date}：${day.count} 次`"><span class="day-tip">{{ day.date }}：{{ day.count }} 次</span></span>
          </div>
          <p class="legend">{{ stats.calendar?.[0]?.date }} — {{ stats.today }}<span>少</span><i data-level="0" /><i data-level="1" /><i data-level="2" /><i data-level="3" /><span>多</span></p>
        </BaseCard>
        <BaseCard><h2>各種練習的正確率 <small>這週</small></h2>
          <p v-if="!stats.practices?.length" class="muted">這週還沒有練習紀錄。</p>
          <div v-for="practice in stats.practices" :key="practice.kind" class="practice-row"><span>{{ names[practice.kind] ?? practice.kind }}</span><progress :value="practice.accuracy ?? 0" max="100" :aria-label="names[practice.kind] ?? practice.kind" /><strong>{{ accuracy(practice.accuracy) }}</strong></div>
        </BaseCard>
        <BaseCard class="completed"><h2>這週完成的課 <small>{{ stats.weeklyLessons?.length ?? 0 }} 課</small></h2>
          <p v-if="!stats.weeklyLessons?.length" class="muted">這週還沒有完成的課程。挑一課，慢慢累積。</p>
          <ul v-else><li v-for="lesson in stats.weeklyLessons" :key="lesson.id"><StatusBadge :kind="lesson.difficulty === 'Easier' ? 'easier' : 'harder'">{{ lesson.difficulty }}</StatusBadge><RouterLink :to="`/lessons/${lesson.id}`">{{ lesson.title }}</RouterLink><time>{{ lesson.completedAt }}</time></li></ul>
        </BaseCard>
      </div>
      <details class="stats-help"><summary>統計怎麼計算？</summary><p>每天完成一次作答或複習即計入學習；今天還沒學習時，連續天數保留到昨天。日期依主機時區 {{ stats.timeZone }} 計算。這週從星期一起算。</p><p>活躍分鐘只計有作答或複習紀錄的不同分鐘，不代表實際閱讀或聽力時長。整體正確率 {{ accuracy(stats.overallAccuracy) }}；近 7 天包含今天，只計有答案的題目。一課所有可批改練習都交卷一次，即視為完成。</p></details>
    </template>
  </section>
</template>

<style scoped>
.learning-stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 1rem; margin-bottom: 1.25rem; }
.stats-grid { display: grid; grid-template-columns: 1.2fr 1fr; gap: 1rem; }
.stats-grid > * { min-width: 0; }
h2 { display: flex; justify-content: space-between; align-items: baseline; flex-wrap: wrap; gap: .5rem; font-size: var(--text-section); margin-bottom: 1.25rem; }
h2 small { font-size: var(--text-caption); color: var(--muted); font-weight: 400; }
.calendar { display: grid; grid-auto-flow: column; grid-template-rows: repeat(7, 1fr); grid-template-columns: repeat(12, minmax(0, 1fr)); gap: .4rem; }
.day, .legend i { aspect-ratio: 1; background: var(--border); border-radius: .25rem; }
[data-level="1"] { background: color-mix(in srgb, var(--primary) 35%, var(--surface)); }
[data-level="2"] { background: color-mix(in srgb, var(--primary) 70%, var(--surface)); }
[data-level="3"] { background: var(--primary-button); }
.today { outline: 2px solid var(--primary-ink); outline-offset: 2px; }
.day { position: relative; }
.day-tip { display: none; position: absolute; bottom: 100%; left: 0; z-index: 2; padding: .4rem; white-space: nowrap; background: var(--surface); color: var(--text); border: 1px solid var(--border); border-radius: var(--radius-control); font-size: var(--text-caption); }
.day:focus .day-tip, .day:hover .day-tip { display: block; }
.day:nth-last-child(-n+14) .day-tip { left: auto; right: 0; }
.legend { display: flex; flex-wrap: wrap; align-items: center; justify-content: end; gap: .4rem; margin-top: 1rem; font-size: var(--text-caption); color: var(--muted); }
.legend i { width: .75rem; }
.practice-row { display: grid; grid-template-columns: minmax(0, 1fr) minmax(3rem, 1fr) 3.5rem; gap: .75rem; align-items: center; margin-block: 1rem; font-size: var(--text-small); }
.practice-row strong { text-align: right; }
progress { width: 100%; height: .5rem; accent-color: var(--primary-button); }
progress::-webkit-progress-bar { background: var(--border); border-radius: var(--radius-pill); }
progress::-webkit-progress-value { background: var(--primary-button); border-radius: var(--radius-pill); }
.completed { grid-column: 1 / -1; }
.completed ul { list-style: none; padding: 0; margin: 0; }
.completed li { display: flex; flex-wrap: wrap; align-items: center; gap: 1rem; padding-block: .75rem; border-top: 1px solid var(--border); }
.completed a { flex: 1; min-width: 10rem; }
time { color: var(--muted); font-size: var(--text-small); }
.stats-help { margin-block: 1.25rem; color: var(--muted); font-size: var(--text-small); }
summary { cursor: pointer; padding-block: .75rem; }
@media (max-width: 65rem) { .learning-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); } .stats-grid { grid-template-columns: 1fr; } }
</style>
