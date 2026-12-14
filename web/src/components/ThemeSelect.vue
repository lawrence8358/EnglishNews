<script setup lang="ts">
import { setTheme, themePreference, type ThemePreference } from '../theme'
</script>
<template>
  <label class="theme-select">外觀
    <select :value="themePreference" aria-label="外觀" @change="setTheme(($event.target as HTMLSelectElement).value as ThemePreference)">
      <option value="system">跟隨系統</option>
      <option value="light">淺色</option>
      <option value="dark">深色</option>
    </select>
  </label>
</template>
