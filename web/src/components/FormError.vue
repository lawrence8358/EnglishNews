<script setup lang="ts">
// 表單錯誤：圖示＋文字（不只靠顏色），role=alert 讓讀屏軟體立即唸出
defineProps<{ message: string }>()
</script>

<template>
  <p class="form-error" role="alert">
    <svg class="icon" viewBox="0 0 20 20" aria-hidden="true">
      <path d="M5 5l10 10M15 5L5 15" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="square" />
    </svg>
    <span>{{ message }}</span>
  </p>
</template>
