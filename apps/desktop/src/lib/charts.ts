import type { MemorySample } from './telemetry';

export interface TrendSeries {
  name: string;
  type: 'line';
  smooth: boolean;
  data: number[];
  lineStyle: { color: string; type: 'solid' | 'dashed'; width: number };
  areaStyle?: { color: string; opacity: number };
}

export interface MemoryTrendOption {
  xAxis: { type: 'category'; data: string[] };
  yAxis: { type: 'value'; axisLabel: { formatter: (value: number) => string } };
  series: TrendSeries[];
}

export function buildMemoryTrendOption(samples: readonly MemorySample[]): MemoryTrendOption {
  return {
    xAxis: {
      type: 'category',
      data: samples.map((sample) => new Date(sample.capturedAtMs).toLocaleTimeString('zh-CN', { minute: '2-digit', second: '2-digit' }))
    },
    yAxis: { type: 'value', axisLabel: { formatter: (value) => `${Math.round(value / 1024)} GB` } },
    series: [
      {
        name: '已用物理内存', type: 'line', smooth: true,
        data: samples.map((sample) => sample.usedPhysicalMiB),
        lineStyle: { color: '#14745c', type: 'solid', width: 3 },
        areaStyle: { color: '#14745c', opacity: 0.16 }
      },
      {
        name: '已提交内存', type: 'line', smooth: true,
        data: samples.map((sample) => sample.committedMiB),
        lineStyle: { color: '#242528', type: 'dashed', width: 2 }
      }
    ]
  };
}
