import { describe, expect, it } from 'vitest';
import { MemoryTelemetryBuffer } from './telemetry';

describe('MemoryTelemetryBuffer', () => {
  it('keeps only the latest ten minutes of samples', () => {
    const buffer = new MemoryTelemetryBuffer();
    buffer.push({ capturedAtMs: 0, usedPhysicalMiB: 100, committedMiB: 200 });
    buffer.push({ capturedAtMs: 600_000, usedPhysicalMiB: 120, committedMiB: 220 });
    buffer.push({ capturedAtMs: 600_001, usedPhysicalMiB: 140, committedMiB: 240 });

    expect(buffer.samples()).toEqual([
      { capturedAtMs: 600_000, usedPhysicalMiB: 120, committedMiB: 220 },
      { capturedAtMs: 600_001, usedPhysicalMiB: 140, committedMiB: 240 }
    ]);
  });
});
