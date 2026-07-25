<script setup lang="ts">
import { RouterLink, RouterView } from 'vue-router';

const navigation = [
  { to: '/expand', label: '内存扩容' },
  { to: '/monitor', label: '内存监控' },
  { to: '/history', label: '操作记录' },
  { to: '/help', label: '帮助中心' }
];
</script>

<template>
  <a class="skip-link" href="#main-content">跳至主要内容</a>
  <main class="app-shell">
    <nav class="top-nav" aria-label="主导航">
      <RouterLink class="brand" to="/expand">内存扩容</RouterLink>
      <div class="nav-tabs" role="navigation">
        <RouterLink v-for="item in navigation" :key="item.to" :to="item.to" class="nav-tab">{{ item.label }}</RouterLink>
      </div>
    </nav>
    <section id="main-content" tabindex="-1"><RouterView /></section>
  </main>
</template>
