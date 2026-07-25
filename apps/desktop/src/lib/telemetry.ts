export interface MemorySample {
  capturedAtMs: number;
  usedPhysicalMiB: number;
  committedMiB: number;
}

const TEN_MINUTES_MS = 10 * 60 * 1000;

export class MemoryTelemetryBuffer {
  private readonly values: MemorySample[] = [];

  push(sample: MemorySample): void {
    this.values.push(sample);
    const oldestAllowed = sample.capturedAtMs - TEN_MINUTES_MS;
    while (this.values.length > 0 && this.values[0].capturedAtMs < oldestAllowed) {
      this.values.shift();
    }
  }

  samples(): readonly MemorySample[] {
    return this.values;
  }
}
