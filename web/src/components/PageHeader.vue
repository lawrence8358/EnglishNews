<script setup lang="ts">
defineProps<{ title: string; description?: string; illustration?: string }>()
</script>
<template><header class="page-header"><div><h1>{{ title }}</h1><p v-if="description" class="lede">{{ description }}</p><slot /></div><img v-if="illustration" :src="illustration" alt="" width="132" height="100" /></header></template>
