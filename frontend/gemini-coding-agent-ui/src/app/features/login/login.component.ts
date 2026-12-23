import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { ProblemDetails, problemMessage } from '../../core/api/models';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  templateUrl: './login.component.html',
  styleUrl: './login.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly setupRequired = signal(false);
  protected readonly error = signal<string | null>(null);

  protected username = '';
  protected password = '';
  protected confirmPassword = '';

  async ngOnInit(): Promise<void> {
    try {
      this.setupRequired.set((await this.auth.getSetupStatus()).setupRequired);
    } catch {
      this.error.set('Cannot reach the API. Is the backend running on http://localhost:5080?');
    } finally {
      this.loading.set(false);
    }
  }

  protected async submit(): Promise<void> {
    this.error.set(null);
    if (this.setupRequired() && this.password !== this.confirmPassword) {
      this.error.set('The passwords do not match.');
      return;
    }

    this.busy.set(true);
    try {
      if (this.setupRequired()) {
        await this.auth.setup(this.username, this.password);
      } else {
        await this.auth.login(this.username, this.password);
      }
      await this.router.navigate(['/chat']);
    } catch (e) {
      const problem = e instanceof HttpErrorResponse ? (e.error as ProblemDetails | null) : null;
      const fallback =
        e instanceof HttpErrorResponse && e.status === 429
          ? 'Too many attempts. Wait a minute and try again.'
          : 'Something went wrong. Try again.';
      this.error.set(problemMessage(problem, fallback));
    } finally {
      this.busy.set(false);
    }
  }
}
