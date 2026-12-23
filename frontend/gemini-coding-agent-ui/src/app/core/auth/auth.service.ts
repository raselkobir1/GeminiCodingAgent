import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { LoginResponse, SetupStatus, UserDto } from '../api/models';

interface StoredSession {
  token: string;
  expiresAt: string;
  user: UserDto;
}

export const SESSION_STORAGE_KEY = 'gca.session';

/** Holds the access token in memory and sessionStorage (cleared when the browser tab closes). */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly session = signal<StoredSession | null>(AuthService.restore());

  readonly user = computed(() => this.session()?.user ?? null);
  readonly isAuthenticated = computed(() => this.session() !== null);

  get token(): string | null {
    const current = this.session();
    if (current && new Date(current.expiresAt).getTime() <= Date.now()) {
      this.clear();
      return null;
    }
    return current?.token ?? null;
  }

  async getSetupStatus(): Promise<SetupStatus> {
    return firstValueFrom(this.http.get<SetupStatus>('/api/auth/setup-status'));
  }

  async login(username: string, password: string): Promise<void> {
    this.store(
      await firstValueFrom(
        this.http.post<LoginResponse>('/api/auth/login', { username, password }),
      ),
    );
  }

  async setup(username: string, password: string): Promise<void> {
    this.store(
      await firstValueFrom(
        this.http.post<LoginResponse>('/api/auth/setup', { username, password }),
      ),
    );
  }

  logout(): void {
    this.clear();
    void this.router.navigate(['/login']);
  }

  private store(response: LoginResponse): void {
    const value: StoredSession = {
      token: response.accessToken,
      expiresAt: response.expiresAt,
      user: response.user,
    };
    sessionStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(value));
    this.session.set(value);
  }

  private clear(): void {
    sessionStorage.removeItem(SESSION_STORAGE_KEY);
    this.session.set(null);
  }

  private static restore(): StoredSession | null {
    try {
      const raw = sessionStorage.getItem(SESSION_STORAGE_KEY);
      if (!raw) {
        return null;
      }
      const value = JSON.parse(raw) as StoredSession;
      return new Date(value.expiresAt).getTime() > Date.now() ? value : null;
    } catch {
      return null;
    }
  }
}
