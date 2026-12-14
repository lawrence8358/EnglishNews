<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { Exercise, QuestionResult } from '../api'

const props = defineProps<{
  exercise: Exercise
  responses: string[]
  checked: boolean
  submitting: boolean
  resultOf: (position: number) => QuestionResult | undefined
  locked: (position: number) => boolean
}>()
const emit = defineEmits<{ answer: [position: number, response: string] }>()
const position = ref(0)
const picks = ref<number[]>([])
const question = computed(() => props.exercise.questions[position.value])
const tokens = computed(() => question.value?.prompt.split(/\s+/).filter(Boolean) ?? [])
const result = computed(() => props.resultOf(position.value))
const locked = computed(() => props.locked(position.value) || props.submitting)

/** 重複字詞各自保留位置；切題、載入上次作答或共用重做流程時還原字詞。 */
function restorePicks() {
  const used: number[] = []
  for (const word of (props.responses[position.value] ?? '').split(/\s+/).filter(Boolean)) {
    const index = tokens.value.findIndex((token, i) => token === word && !used.includes(i))
    if (index >= 0) used.push(index)
  }
  picks.value = used
}
watch([position, () => props.responses], restorePicks, { immediate: true })
watch(() => props.exercise.id, () => { position.value = 0 })

function save() {
  emit('answer', position.value, picks.value.map(i => tokens.value[i]).join(' '))
}
function pick(index: number) {
  picks.value.push(index)
  save()
}
function undo() {
  picks.value.pop()
  save()
}
function restartQuestion() {
  picks.value = []
  save()
}
</script>

<template>
  <div class="discussion">
    <div class="question-nav" role="group" aria-label="討論題題號">
      <button type="button" class="btn btn-ghost" :disabled="position === 0 || submitting" @click="position--">上一題</button>
      <label>題號
        <select v-model="position" :disabled="submitting">
          <option v-for="q in exercise.questions" :key="q.position" :value="q.position">第 {{ q.position + 1 }} 題</option>
        </select>
      </label>
      <button type="button" class="btn btn-ghost" :disabled="position === exercise.questions.length - 1 || submitting" @click="position++">下一題</button>
    </div>
    <h3>第 {{ position + 1 }} / {{ exercise.questions.length }} 題</h3>
    <div class="answer" role="status" aria-label="排好的問句" lang="en">
      <span v-if="picks.length">{{ picks.map(i => tokens[i]).join(' ') }}</span>
      <span v-else class="muted" lang="zh-Hant">{{ checked ? '本題未作答。' : '從下方字詞開始排列。' }}</span>
    </div>
    <div class="pool" role="group" aria-label="可選字詞" lang="en">
      <button v-for="(token, index) in tokens" :key="index" type="button" class="word"
        :disabled="locked || picks.includes(index)" @click="pick(index)">{{ token }}</button>
    </div>
    <div v-if="!checked" class="buttons">
      <button type="button" class="btn btn-ghost" :disabled="!picks.length || locked" @click="undo">撤回最後一個</button>
      <button type="button" class="btn btn-ghost" :disabled="!picks.length || locked" @click="restartQuestion">重來本題</button>
    </div>
    <p v-if="result" class="verdict" :class="{ good: result.correct, wrong: result.correct === false }" role="status">
      {{ result.correct === true ? '答對' : result.correct === false ? '答錯，正確答案：' : '此題沒有答案' }}
      <span v-if="result.correct === false" lang="en">{{ result.answers.join(' / ') }}</span>
    </p>
  </div>
</template>

<style scoped>
.discussion { max-width: 70ch; margin-top: 1.25rem; }
.question-nav, .buttons, .pool { display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem; }
.question-nav { margin-bottom: 1.5rem; }
.question-nav label { display: flex; align-items: center; gap: 0.5rem; }
.question-nav select { min-height: 2.75rem; }
.answer { padding: 1rem; margin: 0.75rem 0; min-height: 5rem; border: 1px dashed var(--border); border-radius: var(--radius-control); background: color-mix(in srgb, var(--cream) 60%, var(--surface)); color: var(--text); font-size: 1.25rem; line-height: 1.7; overflow-wrap: anywhere; }
.pool { margin-bottom: 1rem; }
.word { padding: 0.5rem 0.875rem; min-height: 2.75rem; min-width: 2.75rem; border: 1px solid var(--border); border-radius: var(--radius-control); background: var(--surface); color: var(--text); font: inherit; cursor: pointer; box-shadow: var(--shadow); }
@media (hover: hover) { .word:hover:not(:disabled) { border-color: var(--primary); color: var(--primary-ink); } }
.word:disabled { opacity: 0.4; cursor: default; box-shadow: none; }
.word:focus-visible { outline: 2px solid var(--primary-ink); outline-offset: 2px; }
.verdict { margin-top: 1rem; overflow-wrap: anywhere; }
.wrong { color: var(--danger); }
</style>
