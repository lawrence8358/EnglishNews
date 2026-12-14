<script setup lang="ts">
defineProps<{ kind: 'easier' | 'harder' | 'success' | 'failure' }>()
</script>
<template><span class="status-badge" :class="`status-badge--${kind}`"><slot /></span></template>
