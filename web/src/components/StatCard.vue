<script setup lang="ts">
defineProps<{ label: string; value: string | number }>()
</script>
<template><div class="base-card stat-card"><span class="stat-card-icon" aria-hidden="true"><slot name="icon" /></span><div><p class="muted">{{ label }}</p><strong>{{ value }}</strong></div></div></template>
