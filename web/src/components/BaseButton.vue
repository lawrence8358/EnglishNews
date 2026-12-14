<script setup lang="ts">
withDefaults(defineProps<{ variant?: 'primary' | 'secondary'; type?: 'button' | 'submit' | 'reset' }>(), { variant: 'primary', type: 'button' })
</script>
<template><button :type="type" class="btn" :class="{ 'btn-ghost': variant === 'secondary' }"><slot /></button></template>
