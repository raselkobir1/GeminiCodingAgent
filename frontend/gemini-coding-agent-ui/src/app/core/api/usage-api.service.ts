import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { UsageSummaryDto } from './models';

@Injectable({ providedIn: 'root' })
export class UsageApiService {
  private readonly http = inject(HttpClient);

  /** Dates as yyyy-MM-dd (UTC), both inclusive. Without dates: the last 30 days. */
  summary(from?: string, to?: string): Promise<UsageSummaryDto> {
    let params = new HttpParams();
    if (from) {
      params = params.set('from', from);
    }
    if (to) {
      params = params.set('to', to);
    }
    return firstValueFrom(this.http.get<UsageSummaryDto>('/api/usage', { params }));
  }
}
