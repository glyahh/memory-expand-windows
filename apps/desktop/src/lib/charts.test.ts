import { describe, expect, it } from 'vitest';
import { buildMemoryTrendOption } from './charts';

describe('buildMemoryTrendOption', () => {
  it('uses a solid green series for physical memory and a dashed dark series for committed memory', () => {
    const option = buildMemoryTrendOption([
      { capturedAtMs: 1, usedPhysicalMiB: 1024, committedMiB: 2048 }
    ]);

    expect(option.series[0].lineStyle.color).toBe('#14745c');
    expect(option.series[0].lineStyle.type).toBe('solid');
    expect(option.series[1].lineStyle.color).toBe('#242528');
    expect(option.series[1].lineStyle.type).toBe('dashed');
  });
});
