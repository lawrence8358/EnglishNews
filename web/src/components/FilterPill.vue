<script setup lang="ts">
defineProps<{ selected: boolean }>()
</script>
<template><button type="button" class="filter-pill" :aria-pressed="selected"><slot /></button></template>
