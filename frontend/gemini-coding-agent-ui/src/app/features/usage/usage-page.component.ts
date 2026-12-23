import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { UsageApiService } from '../../core/api/usage-api.service';
import { UsageSummaryDto, errorMessage } from '../../core/api/models';
import { ChartBar, formatTokens, layoutChart, totalTokens } from './usage-chart';

/** Token usage and estimated cost (Phase 7). Costs come from the configured price table and are estimates. */
@Component({
  selector: 'app-usage-page',
  imports: [NgTemplateOutlet],
  templateUrl: './usage-page.component.html',
  styleUrl: './usage-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UsagePageComponent {
  private readonly api = inject(UsageApiService);

  protected readonly ranges = [7, 30, 90] as const;
  protected readonly range = signal<number>(30);
  protected readonly summary = signal<UsageSummaryDto | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly showTable = signal(false);
  protected readonly hovered = signal<ChartBar | null>(null);

  protected readonly chart = computed(() => {
    const s = this.summary();
    return s ? layoutChart(s.days) : null;
  });

  protected readonly formatTokens = formatTokens;
  protected readonly totalTokens = totalTokens;

  constructor() {
    void this.load(30);
  }

  protected async load(days: number): Promise<void> {
    this.range.set(days);
    this.hovered.set(null);
    const to = new Date();
    const from = new Date(to.getTime() - (days - 1) * 86_400_000);
    try {
      this.summary.set(await this.api.summary(isoDay(from), isoDay(to)));
      this.error.set(null);
    } catch (e) {
      this.error.set(errorMessage(e, 'Could not load usage.'));
    }
  }

  protected cost(value: number | null): string {
    if (value === null) {
      return '–';
    }
    return value < 0.01 && value > 0 ? '<$0.01' : `$${value.toFixed(2)}`;
  }

  protected dayLabel(day: string): string {
    return new Date(day + 'T00:00:00Z').toLocaleDateString(undefined, {
      month: 'short',
      day: 'numeric',
      timeZone: 'UTC',
    });
  }

  protected barLabel(bar: ChartBar): string {
    return `${this.dayLabel(bar.day.day)}: ${bar.tokens.toLocaleString()} tokens, ${bar.day.calls} calls, cost ${this.cost(bar.day.costUsd)}`;
  }

  /** Tooltip position as a percentage of the chart width, kept inside the chart. */
  protected tooltipLeft(bar: ChartBar, width: number): number {
    const center = ((bar.bandX + bar.bandWidth / 2) / width) * 100;
    return Math.min(85, Math.max(15, center));
  }
}

function isoDay(date: Date): string {
  return date.toISOString().slice(0, 10);
}
