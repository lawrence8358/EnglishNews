<script setup lang="ts">
import AppIcon from './AppIcon.vue'
withDefaults(defineProps<{ label?: string; placeholder?: string }>(), { label: '搜尋課程', placeholder: '搜尋新聞、單字…' })
const model = defineModel<string>({ default: '' })
defineEmits<{ search: [] }>()
</script>
<template><form class="search-bar" role="search" :aria-label="label" @submit.prevent="$emit('search')"><input v-model="model" type="search" :aria-label="label" :placeholder="placeholder" /><button class="btn" type="submit" :aria-label="label"><AppIcon name="search" /></button></form></template>
