import { UsageDayDto } from '../../core/api/models';

export interface ChartBar {
  day: UsageDayDto;
  tokens: number;
  /** Band (hover target) left edge and width. */
  bandX: number;
  bandWidth: number;
  /** SVG path of the bar: rounded 4px at the top, square at the baseline. Empty when the value is 0. */
  path: string;
}

export interface ChartTick {
  value: number;
  y: number;
  label: string;
}

export interface ChartLayout {
  width: number;
  height: number;
  plotLeft: number;
  plotRight: number;
  plotTop: number;
  baseline: number;
  bars: ChartBar[];
  ticks: ChartTick[];
  /** Indexes of days whose date is printed under the axis (a few, evenly spaced). */
  labelEvery: number;
}

export const totalTokens = (d: {
  inputTokens: number;
  outputTokens: number;
  thinkingTokens: number;
}): number => d.inputTokens + d.outputTokens + d.thinkingTokens;

/** Compact token counts: 950, 12.3K, 4.5M. */
export function formatTokens(n: number): string {
  if (n >= 1_000_000) {
    return `${(n / 1_000_000).toFixed(n >= 10_000_000 ? 0 : 1)}M`;
  }
  if (n >= 1_000) {
    return `${(n / 1_000).toFixed(n >= 10_000 ? 0 : 1)}K`;
  }
  return String(n);
}

/** A "nice" axis maximum (1, 2, 2.5 or 5 times a power of ten) at or above the largest value. */
export function niceMax(value: number): number {
  if (value <= 0) {
    return 1;
  }
  const power = 10 ** Math.floor(Math.log10(value));
  for (const step of [1, 2, 2.5, 5, 10]) {
    if (step * power >= value) {
      return step * power;
    }
  }
  return 10 * power;
}

/** Column chart geometry for tokens per day: one series, bars at most 24px wide, 4 gridlines. */
export function layoutChart(days: UsageDayDto[], width = 800, height = 220): ChartLayout {
  const plotLeft = 48;
  const plotRight = width - 8;
  const plotTop = 10;
  const baseline = height - 24;
  const max = niceMax(Math.max(0, ...days.map(totalTokens)));
  const band = days.length ? (plotRight - plotLeft) / days.length : 0;
  const barWidth = Math.max(2, Math.min(24, band - 2));
  const scale = (v: number) => baseline - ((baseline - plotTop) * v) / max;

  const bars = days.map((day, i) => {
    const tokens = totalTokens(day);
    const bandX = plotLeft + i * band;
    const x = bandX + (band - barWidth) / 2;
    const top = scale(tokens);
    const h = baseline - top;
    const r = Math.min(4, barWidth / 2, h);
    const path =
      tokens <= 0
        ? ''
        : `M${x},${baseline}V${top + r}Q${x},${top} ${x + r},${top}H${x + barWidth - r}Q${x + barWidth},${top} ${x + barWidth},${top + r}V${baseline}Z`;
    return { day, tokens, bandX, bandWidth: band, path };
  });

  const ticks = [0, 0.25, 0.5, 0.75, 1].map((f) => ({
    value: max * f,
    y: scale(max * f),
    label: formatTokens(max * f),
  }));
  return {
    width,
    height,
    plotLeft,
    plotRight,
    plotTop,
    baseline,
    bars,
    ticks,
    labelEvery: Math.max(1, Math.ceil(days.length / 8)),
  };
}
