<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { NButton, NModal, NSpin } from 'naive-ui';
import { desktopApi, type MemorySnapshot } from '../lib/desktop-api';

const snapshot = ref<MemorySnapshot | null>(null);
const showConfirm = ref(false);
const state = ref<'idle' | 'applying' | 'restart' | 'awaitingUac' | 'failed'>('idle');
const errorMessage = ref('');
const additionalGiB = computed(() => snapshot.value ? Math.max(0, Math.round((snapshot.value.targetMaximumMiB - snapshot.value.pagefileAllocatedMiB) / 1024)) : 0);
const targetDescription = computed(() => snapshot.value ? `${snapshot.value.targetDrive} 盘 · ${Math.round(snapshot.value.targetMaximumMiB / 1024)} GB` : '正在检测');
const currentDrive = computed(() => snapshot.value?.currentConfiguredPath.slice(0, 1) ?? 'C');
const preflightSummary = computed(() => {
  if (!snapshot.value) return '';
  if (!snapshot.value.targetSupported) return snapshot.value.targetReason ?? '目标盘当前不可用于本次配置。';
  if (snapshot.value.targetSharesSystemDisk) return `${snapshot.value.targetDrive} 盘与 C 盘位于同一物理磁盘：可释放 C 盘空间，但不会带来独立磁盘 I/O。`;
  return `${snapshot.value.targetDrive} 盘容量充足，可用于本次配置。`;
});

onMounted(async () => { snapshot.value = await desktopApi.probe(); });

function openConfirm() {
  if (!snapshot.value?.targetSupported) return;
  showConfirm.value = true;
}

async function waitForConfigurationResult(transactionId: string) {
  for (let attempt = 0; attempt < 60; attempt += 1) {
    const result = await desktopApi.readConfigurationResult(transactionId);
    if (result) return result;
    await new Promise((resolve) => window.setTimeout(resolve, 1000));
  }
  return null;
}

async function apply() {
  if (!snapshot.value) return;
  state.value = 'applying';
  try {
    const request = await desktopApi.apply({
      driveLetter: snapshot.value.targetDrive,
      pagefilePath: `${snapshot.value.targetDrive}:\\pagefile.sys`,
      initialSizeMiB: snapshot.value.targetMaximumMiB,
      maximumSizeMiB: snapshot.value.targetMaximumMiB
    });
    state.value = 'awaitingUac';
    errorMessage.value = '正在等待管理员帮助程序完成配置；当前设置尚未标记为成功。';
    showConfirm.value = false;
    const result = await waitForConfigurationResult(request.transactionId);
    if (!result) return;
    state.value = result.state === 'RestartRequired' && result.windowsConfigurationApplied ? 'restart' : 'failed';
    errorMessage.value = result.message;
  } catch {
    state.value = 'failed';
    errorMessage.value = '配置未完成，当前设置未被标记为成功。';
  } finally {
    showConfirm.value = false;
  }
}
</script>

<template>
  <div v-if="!snapshot" class="page-loading"><NSpin size="small" /> 正在检测本机状态</div>
  <section v-else class="page-enter">
    <header class="page-heading"><h1>内存扩容</h1></header>
    <div class="two-column-grid">
      <article class="card primary-card">
        <p class="eyebrow">本次方案预计增加</p>
        <p class="big-number">+{{ additionalGiB }} <span>GB</span></p>
        <p class="large-description">可用扩容空间</p>
        <div class="fact-grid">
          <div><p class="label">当前设置</p><p class="value">{{ currentDrive }} 盘 · {{ Math.round(snapshot.pagefileAllocatedMiB / 1024) }} GB</p><p class="small">正在使用</p></div>
          <div><p class="label">扩容方案</p><p class="value success-text">{{ targetDescription }}</p><p class="small">重启后生效</p></div>
        </div>
        <div class="card-actions">
          <NButton type="primary" size="large" :loading="state === 'applying'" :disabled="!snapshot.targetSupported || state === 'restart'" @click="openConfirm">一键扩容</NButton>
          <p class="action-note">请求管理员授权<br />配置完成后重启验证</p>
        </div>
        <p v-if="state === 'restart'" class="inline-status success-text">已写入配置，等待重启后验证。</p>
        <p v-if="state === 'awaitingUac' || state === 'failed'" class="inline-status error-text">{{ errorMessage }}</p>
      </article>
      <aside class="card side-card">
        <h2>这次会处理什么？</h2>
        <div class="detail-row"><div><b>设置扩容空间</b><p>将页面文件配置为 {{ targetDescription }}</p></div><span class="status-tag">待配置</span></div>
        <div class="detail-row"><div><b>保存当前设置</b><p>创建恢复记录，保留回退入口</p></div><span class="status-tag">自动备份</span></div>
        <div class="detail-row"><div><b>重启后验证</b><p>核对实际页面文件路径与大小</p></div><span class="status-tag">自动检查</span></div>
        <div class="help-block"><div class="help-header"><b>遇到问题？</b><RouterLink to="/help">常见问题</RouterLink></div><RouterLink to="/help">未获得管理员权限 <span>查看原因</span></RouterLink><RouterLink to="/help">{{ snapshot.targetDrive }} 盘空间不足或不可用 <span>更换位置</span></RouterLink><RouterLink to="/help">重启后未生效 <span>查看解决方法</span></RouterLink></div>
      </aside>
    </div>
    <footer class="info-strip"><span><b>已检查：</b>{{ preflightSummary }}</span><span class="strip-links"><RouterLink to="/help">配置详情</RouterLink><RouterLink to="/history">恢复设置</RouterLink><RouterLink to="/history">操作记录</RouterLink></span></footer>
    <NModal v-model:show="showConfirm" preset="card" title="需要管理员权限" class="permission-modal" :mask-closable="state !== 'applying'">
      <p>Windows 会显示系统授权窗口。授权后才会开始保存设置与写入扩容方案。</p>
      <template #footer><div class="modal-actions"><NButton :disabled="state === 'applying'" @click="showConfirm = false">取消</NButton><NButton type="primary" :loading="state === 'applying'" @click="apply">继续授权</NButton></div></template>
    </NModal>
  </section>
</template>
