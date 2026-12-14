<script setup lang="ts">
import ExercisePanel from "./ExercisePanel.vue"
defineProps<{ lessonId: number }>()
const kinds = [
  { kind: "word-pairs", label: "二選一", how: "依上下文，從每格的兩個選項選出合適的字。" },
  { kind: "paragraph-choice-a", label: "段落選詞填空（一）", how: "從字庫選出適合這一格的字。" },
  { kind: "paragraph-choice-b", label: "段落選詞填空（二）", how: "從字庫選出適合這一格的字。" },
]
</script>
<template><ExercisePanel :lesson-id="lessonId" category="選詞" :kinds="kinds" /></template>
