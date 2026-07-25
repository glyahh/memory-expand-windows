<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { NButton } from 'naive-ui';
import VChart from 'vue-echarts';
import { CanvasRenderer } from 'echarts/renderers';
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components';
import { LineChart } from 'echarts/charts';
import { use } from 'echarts/core';
import { buildMemoryTrendOption } from '../lib/charts';
import { desktopApi, type MemorySnapshot } from '../lib/desktop-api';
import { MemoryTelemetryBuffer } from '../lib/telemetry';

use([CanvasRenderer, LineChart, GridComponent, TooltipComponent, LegendComponent]);
const snapshot = ref<MemorySnapshot | null>(null);
const paused = ref(false);
const range = ref<'60s' | '10m'>('60s');
const buffer = new MemoryTelemetryBuffer();
const tick = ref(0);
let timer: number | undefined;
const samples = computed(() => { tick.value; const all = buffer.samples(); return range.value === '60s' ? all.filter((item) => item.capturedAtMs >= Date.now() - 60_000) : all; });
const chartOption = computed(() => ({ ...buildMemoryTrendOption(samples.value), tooltip: { trigger: 'axis' }, legend: { bottom: 0 }, grid: { left: 18, right: 16, top: 26, bottom: 46 }, xAxis: { ...buildMemoryTrendOption(samples.value).xAxis, axisLine: { lineStyle: { color: '#e4e4e1' } }, axisLabel: { color: '#6f7074' } }, yAxis: { ...buildMemoryTrendOption(samples.value).yAxis, splitLine: { lineStyle: { color: '#ececea' } }, axisLabel: { color: '#6f7074', formatter: (value: number) => `${Math.round(value / 1024)} GB` } } }));
const usedPercent = computed(() => snapshot.value ? (1 - snapshot.value.availableMiB / snapshot.value.installedMiB) * 100 : 0);
const commitPercent = computed(() => snapshot.value ? snapshot.value.committedMiB / snapshot.value.commitLimitMiB * 100 : 0);
const pagefilePercent = computed(() => snapshot.value ? snapshot.value.pagefileUsedMiB / snapshot.value.pagefileAllocatedMiB * 100 : 0);
const gb = (mib: number) => (mib / 1024).toFixed(1);
async function refresh() { if (paused.value) return; snapshot.value = await desktopApi.sample(); buffer.push({ capturedAtMs: Date.now(), usedPhysicalMiB: snapshot.value.installedMiB - snapshot.value.availableMiB, committedMiB: snapshot.value.committedMiB }); tick.value++; }
function schedule() { window.clearInterval(timer); timer = window.setInterval(refresh, document.hidden ? 10_000 : 2_000); }
function visibilityChanged() { schedule(); }
onMounted(async () => { await refresh(); schedule(); document.addEventListener('visibilitychange', visibilityChanged); });
onBeforeUnmount(() => { window.clearInterval(timer); document.removeEventListener('visibilitychange', visibilityChanged); });
</script>

<template>
  <div v-if="!snapshot" class="page-loading">正在读取内存数据</div>
  <section v-else class="page-enter">
    <header class="page-heading monitor-heading"><h1>内存监控</h1><span class="live-indicator"><i />实时更新 · 每 2 秒</span></header>
    <div class="two-column-grid">
      <div class="monitor-left">
        <article class="card monitor-card"><div class="card-header"><div><p class="eyebrow">物理内存</p><p class="big-number">{{ gb(snapshot.installedMiB - snapshot.availableMiB) }} <span>GB</span></p><p class="large-description">已用 · 共 {{ gb(snapshot.installedMiB) }} GB</p></div><NButton quaternary @click="paused = !paused; paused ? undefined : refresh()">{{ paused ? '继续刷新' : '暂停刷新' }}</NButton></div><div class="memory-bar"><span class="used" :style="{ width: `${usedPercent}%` }" /><span class="free" /></div><div class="legend-row"><span><i class="dot dark" />已用 <b>{{ gb(snapshot.installedMiB - snapshot.availableMiB) }} GB</b></span><span><i class="dot green" />可用 <b>{{ gb(snapshot.availableMiB) }} GB</b></span><span>已安装 <b>{{ gb(snapshot.installedMiB) }} GB</b></span></div></article>
        <article class="card monitor-card trend-card"><div class="card-header"><h2>使用趋势</h2><div class="range-switch"><button :class="{ active: range === '60s' }" @click="range = '60s'">60 秒</button><button :class="{ active: range === '10m' }" @click="range = '10m'">10 分钟</button></div></div><VChart class="trend-chart" :option="chartOption" autoresize /><div class="legend-row"><span><i class="dot green" />已用物理内存 <b>{{ gb(snapshot.installedMiB - snapshot.availableMiB) }} GB</b></span><span><i class="dot dark" />已提交内存 <b>{{ gb(snapshot.committedMiB) }} GB</b></span></div></article>
      </div>
      <aside class="card side-card"><h2>当前分布</h2><div class="distribution"><div class="distribution-top"><b>提交空间</b><strong>{{ gb(snapshot.committedMiB) }} / {{ gb(snapshot.commitLimitMiB) }} GB</strong></div><p>{{ commitPercent.toFixed(1) }}% 已使用</p><div class="mini-bar"><span :style="{ width: `${commitPercent}%` }" /></div></div><div class="distribution"><div class="distribution-top"><b>页面文件</b><strong>{{ pagefilePercent.toFixed(1) }}%</strong></div><p>当前使用率</p><div class="mini-bar green-fill"><span :style="{ width: `${pagefilePercent}%` }" /></div></div><div class="distribution"><div class="distribution-top"><b>可用物理内存</b><strong>{{ gb(snapshot.availableMiB) }} GB</strong></div><p>当前可直接使用</p><div class="mini-bar green-fill"><span :style="{ width: `${100 - usedPercent}%` }" /></div></div><div class="help-block"><RouterLink to="/help">了解提交空间</RouterLink><RouterLink to="/help">页面文件正在做什么？</RouterLink><button class="text-link" @click="refresh">刷新当前数据</button></div></aside>
    </div>
    <footer class="info-strip"><span><b>采样状态：</b>数据来自本机 Windows 性能计数器</span><span>仅保留本次会话最近 10 分钟</span></footer>
  </section>
</template>
