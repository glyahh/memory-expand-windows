import type { PagefileTarget, TransactionState } from '@memory-expand/contracts';

export interface MemorySnapshot {
  installedMiB: number;
  availableMiB: number;
  committedMiB: number;
  commitLimitMiB: number;
  pagefileUsedMiB: number;
  pagefileAllocatedMiB: number;
  activePagefilePath: string;
  currentConfiguredPath: string;
  targetDrive: string;
  targetMaximumMiB: number;
  targetFreeMiB: number;
  targetSupported: boolean;
  targetReason: string | null;
  targetSharesSystemDisk: boolean;
  targetVhdxPath: string | null;
  targetVhdxSizeMiB: number | null;
  targetVhdxHostFreeMiB: number | null;
}

export interface TransactionSummary {
  id: string;
  occurredAt: string;
  title: string;
  detail: string;
  state: TransactionState;
}

export interface ConfigurationRequest {
  transactionId: string;
  state: TransactionState;
}

export interface TransactionExecutionResult {
  transactionId: string;
  state: TransactionState;
  outcome: string;
  message: string;
  completedAtUtc: string;
  succeeded: boolean;
  executionMode: 'DryRunOnly' | 'Applied';
  windowsConfigurationApplied: boolean;
  errorCode?: string;
}

const demoSnapshot: MemorySnapshot = {
  installedMiB: 32 * 1024, availableMiB: Math.round(9.9 * 1024), committedMiB: Math.round(37.8 * 1024),
  commitLimitMiB: Math.round(46.8 * 1024), pagefileUsedMiB: Math.round(3.0 * 1024), pagefileAllocatedMiB: 10 * 1024,
  activePagefilePath: 'C:\\pagefile.sys', currentConfiguredPath: 'C:\\pagefile.sys', targetDrive: 'G',
  targetMaximumMiB: 24 * 1024, targetFreeMiB: 80 * 1024, targetSupported: true, targetReason: null,
  targetSharesSystemDisk: false, targetVhdxPath: null, targetVhdxSizeMiB: null, targetVhdxHostFreeMiB: null
};

const demoHistory: TransactionSummary[] = [
  { id: 'demo-1', occurredAt: '今天 · 14:32', title: '内存数据已刷新', detail: '已采集当前内存、提交空间和页面文件状态。', state: 'Completed' },
  { id: 'demo-2', occurredAt: '今天 · 14:10', title: '扩容方案已生成', detail: '目标：G 盘 24 GB；执行前将再次检查空间与管理员权限。', state: 'AwaitingUac' },
  { id: 'demo-3', occurredAt: '昨天 · 21:48', title: '当前设置已保存', detail: '可在执行任何系统变更前恢复此版本。', state: 'Restored' }
];

async function tauriInvoke<T>(command: string, args?: Record<string, unknown>): Promise<T | null> {
  if (!('__TAURI_INTERNALS__' in window)) return null;
  const { invoke } = await import('@tauri-apps/api/core');
  return invoke<T>(command, args);
}

async function requireTauriInvoke<T>(command: string, args?: Record<string, unknown>): Promise<T> {
  const result = await tauriInvoke<T>(command, args);
  if (result === null) {
    throw new Error('此操作只能在 MemoryExpand Windows 客户端中执行。');
  }
  return result;
}

export const desktopApi = {
  async probe(): Promise<MemorySnapshot> {
    return (await tauriInvoke<MemorySnapshot>('probe_system')) ?? demoSnapshot;
  },
  async sample(): Promise<MemorySnapshot> {
    return (await tauriInvoke<MemorySnapshot>('sample_memory')) ?? { ...demoSnapshot, availableMiB: demoSnapshot.availableMiB + Math.round((Math.random() - 0.5) * 150) };
  },
  async history(): Promise<TransactionSummary[]> {
    return (await tauriInvoke<TransactionSummary[]>('list_transactions')) ?? demoHistory;
  },
  async apply(target: PagefileTarget): Promise<ConfigurationRequest> {
    return requireTauriInvoke<ConfigurationRequest>('request_configuration', { target });
  },
  async readConfigurationResult(transactionId: string): Promise<TransactionExecutionResult | null> {
    return requireTauriInvoke<TransactionExecutionResult | null>('read_transaction_result', { transactionId });
  },
  async requestRecovery(originalTransactionId: string): Promise<ConfigurationRequest> {
    return requireTauriInvoke<ConfigurationRequest>('request_recovery', { originalTransactionId });
  }
};
