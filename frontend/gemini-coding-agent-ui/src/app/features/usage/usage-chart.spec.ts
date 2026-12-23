import { UsageDayDto } from '../../core/api/models';
import { formatTokens, layoutChart, niceMax } from './usage-chart';

const day = (d: string, input: number, output = 0): UsageDayDto => ({
  day: d,
  calls: 1,
  inputTokens: input,
  outputTokens: output,
  thinkingTokens: 0,
  costUsd: null,
});

describe('usage chart', () => {
  it('rounds the axis up to a nice number', () => {
    expect(niceMax(0)).toBe(1);
    expect(niceMax(730)).toBe(1000);
    expect(niceMax(1800)).toBe(2000);
    expect(niceMax(2300)).toBe(2500);
    expect(niceMax(41_000)).toBe(50_000);
  });

  it('formats token counts compactly', () => {
    expect(formatTokens(950)).toBe('950');
    expect(formatTokens(12_345)).toBe('12K');
    expect(formatTokens(4_500_000)).toBe('4.5M');
  });

  it('draws one bar per day, capped at 24px, with nothing drawn for empty days', () => {
    const layout = layoutChart([day('2026-12-20', 1000, 500), day('2026-12-21', 0), day('2026-12-22', 2000)]);

    expect(layout.bars.length).toBe(3);
    expect(layout.bars[0].tokens).toBe(1500);
    expect(layout.bars[1].path).toBe('');
    expect(layout.bars[2].path).toContain(`V${layout.baseline}Z`);
    const widths = layout.bars.filter((b) => b.path).map((b) => {
      const xs = [...b.path.matchAll(/[MH](\d+(\.\d+)?)/g)].map((m) => Number(m[1]));
      return Math.max(...xs) - Math.min(...xs);
    });
    widths.forEach((w) => expect(w).toBeLessThanOrEqual(24));
    expect(layout.ticks.map((t) => t.label)).toEqual(['0', '500', '1.0K', '1.5K', '2.0K']);
  });
});
