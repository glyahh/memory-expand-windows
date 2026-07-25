import type { TargetValidationResult, TargetVolumeInput } from './types';

const MEBIBYTES_PER_GIBIBYTE = 1024;
const MINIMUM_VHDX_HEADROOM_MIB = 8 * MEBIBYTES_PER_GIBIBYTE;

export function calculateRequiredVhdxMiB(pagefileMaximumMiB: number): number {
  const percentageHeadroom = Math.ceil(pagefileMaximumMiB * 0.25);
  return pagefileMaximumMiB + Math.max(MINIMUM_VHDX_HEADROOM_MIB, percentageHeadroom);
}

export function validateTargetVolume(
  volume: TargetVolumeInput,
  pagefileMaximumMiB: number
): TargetValidationResult {
  if (volume.fileSystem.toUpperCase() !== 'NTFS') {
    return { allowed: false, reason: '目标盘必须为 NTFS 本地磁盘。' };
  }
  if (volume.driveType !== 'fixed') {
    return { allowed: false, reason: '目标盘必须是固定本地磁盘。' };
  }
  if (volume.isReadOnly === true) {
    return { allowed: false, reason: '目标盘当前为只读状态。' };
  }
  if (volume.isReadOnly !== false) {
    return { allowed: false, reason: '无法确认目标盘可写。' };
  }
  if (volume.isLocked === true) {
    return { allowed: false, reason: '目标盘当前处于锁定状态。' };
  }
  if (volume.isLocked !== false) {
    return { allowed: false, reason: '无法确认目标盘已解锁。' };
  }
  if (volume.isOnline === false) {
    return { allowed: false, reason: '目标盘当前处于脱机状态。' };
  }
  if (volume.isOnline !== true) {
    return { allowed: false, reason: '无法确认目标盘当前处于联机状态。' };
  }
  if (volume.freeMiB < pagefileMaximumMiB) {
    return { allowed: false, reason: '目标盘可用空间不足。' };
  }
  return { allowed: true, reason: null };
}
