<script setup lang="ts">
import ExercisePanel from "./ExercisePanel.vue"
defineProps<{ lessonId: number }>()
const kinds = [
  { kind: "verb-tense", label: "動詞時態填空", how: "依括號裡的動詞，填入正確的時態。" },
  { kind: "articles", label: "冠詞 a / an / the", how: "從下拉選單選出每個空格該放的冠詞。" },
  { kind: "prepositions", label: "介系詞", how: "從下拉選單選出每個空格該放的介系詞。" },
  { kind: "jumble", label: "重組句子", how: "依序點字詞，排出正確的句子；點已排好的字詞可以撤回。", layout: "jumble" as const },
]
</script>
<template><ExercisePanel :lesson-id="lessonId" category="文法" :kinds="kinds" /></template>
