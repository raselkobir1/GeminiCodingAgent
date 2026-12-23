import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, SESSION_STORAGE_KEY } from './auth.service';

describe('AuthService', () => {
  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: 'login', children: [] }]),
      ],
    });
  });

  it('stores the token after login and clears it on logout', async () => {
    const auth = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpTestingController);

    const login = auth.login('rasel', 'secret-password');
    http.expectOne('/api/auth/login').flush({
      accessToken: 'jwt',
      expiresAt: new Date(Date.now() + 3600_000).toISOString(),
      user: { id: '1', username: 'rasel' },
    });
    await login;

    expect(auth.token).toBe('jwt');
    expect(auth.user()?.username).toBe('rasel');
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toContain('jwt');

    auth.logout();
    expect(auth.token).toBeNull();
    expect(sessionStorage.getItem(SESSION_STORAGE_KEY)).toBeNull();
  });

  it('ignores an expired stored session', () => {
    sessionStorage.setItem(
      SESSION_STORAGE_KEY,
      JSON.stringify({
        token: 'old',
        expiresAt: new Date(Date.now() - 1000).toISOString(),
        user: { id: '1', username: 'x' },
      }),
    );
    const auth = TestBed.inject(AuthService);
    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.token).toBeNull();
  });
});
