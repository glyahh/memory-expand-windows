<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { NButton } from 'naive-ui';
import { desktopApi, type TransactionSummary } from '../lib/desktop-api';
const events = ref<TransactionSummary[]>([]);
onMounted(async () => { events.value = await desktopApi.history(); });
const label = (state: TransactionSummary['state']) => state === 'Completed' || state === 'Restored' ? '完成' : state === 'RestartRequired' ? '待重启' : state === 'RecoveryRequired' ? '可恢复' : '待确认';
const recoveryMessage = ref('');
async function recover(event: TransactionSummary) {
  try {
    await desktopApi.requestRecovery(event.id);
    recoveryMessage.value = '恢复计划已提交，正在等待管理员权限。';
    event.state = 'AwaitingUac';
  } catch {
    recoveryMessage.value = '无法启动恢复，请查看该记录的详细原因。';
  }
}
</script>
<template><section class="page-enter narrow-page"><header class="page-heading"><h1>操作记录</h1></header><article class="card history-card"><p v-if="recoveryMessage" class="small">{{ recoveryMessage }}</p><div v-for="event in events" :key="event.id" class="history-event"><time>{{ event.occurredAt }}</time><div><b>{{ event.title }}</b><span class="status-tag" :class="{ waiting: event.state === 'AwaitingUac' || event.state === 'RestartRequired' }">{{ label(event.state) }}</span><p>{{ event.detail }}</p><NButton v-if="event.state === 'RecoveryRequired'" size="small" @click="recover(event)">恢复设置</NButton></div></div></article></section></template>
