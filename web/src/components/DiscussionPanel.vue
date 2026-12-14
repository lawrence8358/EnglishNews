<script setup lang="ts">
import ExercisePanel from './ExercisePanel.vue'
import DiscussionQuestions from './DiscussionQuestions.vue'

defineProps<{ lessonId: number }>()
const kinds = [{
  kind: 'discussion-questions',
  label: '重組問句',
  how: '依序點選字詞排出問句；選錯時可撤回最後一個字詞，或重來本題。',
}]
</script>

<template>
  <ExercisePanel :lesson-id="lessonId" category="討論題" unit="題" score-id="discussion-score" :kinds="kinds">
    <template #questions="{ exercise, responses, checked, submitting, resultOf, locked, updateResponse }">
      <DiscussionQuestions :exercise="exercise" :responses="responses" :checked="checked"
        :submitting="submitting" :result-of="resultOf" :locked="locked" @answer="updateResponse" />
    </template>
  </ExercisePanel>
</template>
