<script setup lang="ts">
import PageHeader from '../components/PageHeader.vue'
import LearningStats from '../components/LearningStats.vue'
</script>

<template>
  <section>
    <PageHeader title="學習統計" illustration="/images/a05-header-stats.webp"><p class="lede">看看自己的學習累積，再接著練習。</p></PageHeader>
    <LearningStats />
    <RouterLink class="btn" to="/lessons">前往課程清單</RouterLink>
  </section>
</template>
