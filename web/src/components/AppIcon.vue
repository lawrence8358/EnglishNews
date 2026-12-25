<script setup lang="ts">
withDefaults(defineProps<{ name: string; size?: number }>(), { size: 22 })
const paths: Record<string, string> = {
  book: 'M4 4h6l2 2 2-2h6v15h-6l-2 2-2-2H4V4Zm8 2v15',
  review: 'M4 9a8 8 0 1 1 0 7M4 4v5h5M12 8v5l3 2',
  stats: 'M4 20V10h4v10m3 0V4h4v16m3 0v-7h4v7',
  notes: 'M5 3h11l3 3v15H5V3Zm4 6h6m-6 4h6m-6 4h4',
  menu: 'M4 6h16M4 12h16M4 18h16',
  search: 'M21 21l-5-5M18 10a8 8 0 1 1-16 0 8 8 0 0 1 16 0',
  download: 'M12 4v11m-5-5 5 5 5-5M5 20h14',
  back: 'm14 5-7 7 7 7M7 12h14',
  settings: 'M4 7h16M4 17h16M8 4v6m8 4v6',
  avatar: 'M16 8a4 4 0 1 1-8 0 4 4 0 0 1 8 0ZM4 21v-2a6 6 0 0 1 6-6h4a6 6 0 0 1 6 6v2M9 8h.01M15 8h.01',
  members: 'M14 7a3 3 0 1 1-6 0 3 3 0 0 1 6 0ZM4 20v-2a5 5 0 0 1 5-5h4M17 11h5m-2-2 2 2-2 2M22 18h-5m2-2-2 2 2 2',
}
</script>
<template><svg :width="size" :height="size" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path :d="paths[name] || paths.settings" /></svg></template>
