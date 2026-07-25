import { describe, expect, it } from 'vitest';
import { calculateRequiredVhdxMiB, validateTargetVolume } from '../src/policy';

describe('calculateRequiredVhdxMiB', () => {
  it('adds the larger of 8 GiB or 25 percent headroom', () => {
    expect(calculateRequiredVhdxMiB(24 * 1024)).toBe(32 * 1024);
    expect(calculateRequiredVhdxMiB(40 * 1024)).toBe(50 * 1024);
  });
});

describe('validateTargetVolume', () => {
  it('rejects a non-NTFS or removable target volume', () => {
    expect(validateTargetVolume({ fileSystem: 'exFAT', driveType: 'fixed', freeMiB: 50000 }, 24000).allowed).toBe(false);
    expect(validateTargetVolume({ fileSystem: 'NTFS', driveType: 'removable', freeMiB: 50000 }, 24000).allowed).toBe(false);
  });

  it('accepts a healthy fixed NTFS volume with enough space', () => {
    expect(validateTargetVolume({
      fileSystem: 'NTFS',
      driveType: 'fixed',
      freeMiB: 50000,
      isOnline: true,
      isLocked: false,
      isReadOnly: false
    }, 24000)).toEqual({ allowed: true, reason: null });
  });

  it('blocks a volume whose online state cannot be confirmed', () => {
    expect(validateTargetVolume({ fileSystem: 'NTFS', driveType: 'fixed', freeMiB: 50000, isReadOnly: false, isLocked: false }, 24000)).toEqual({
      allowed: false,
      reason: '无法确认目标盘当前处于联机状态。'
    });
  });

  it('keeps the offline reason distinct from an unknown state', () => {
    expect(validateTargetVolume({ fileSystem: 'NTFS', driveType: 'fixed', freeMiB: 50000, isOnline: false, isReadOnly: false, isLocked: false }, 24000)).toEqual({
      allowed: false,
      reason: '目标盘当前处于脱机状态。'
    });
  });

  it('blocks a volume whose writable or unlocked state cannot be confirmed', () => {
    const base = { fileSystem: 'NTFS', driveType: 'fixed' as const, freeMiB: 50000, isOnline: true };

    expect(validateTargetVolume(base, 24000)).toEqual({
      allowed: false,
      reason: '无法确认目标盘可写。'
    });
    expect(validateTargetVolume({ ...base, isReadOnly: false }, 24000)).toEqual({
      allowed: false,
      reason: '无法确认目标盘已解锁。'
    });
  });
});
