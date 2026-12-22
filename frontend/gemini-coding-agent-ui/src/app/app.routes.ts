import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/login/login.component').then((m) => m.LoginComponent),
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./features/shell/shell.component').then((m) => m.ShellComponent),
    children: [
      {
        path: 'chat',
        loadComponent: () => import('./features/chat/chat-page.component').then((m) => m.ChatPageComponent),
      },
      {
        path: 'chat/:id',
        loadComponent: () => import('./features/chat/chat-page.component').then((m) => m.ChatPageComponent),
      },
      {
        path: 'workspaces/:id',
        loadComponent: () =>
          import('./features/workspace/workspace-page.component').then((m) => m.WorkspacePageComponent),
      },
      {
        path: 'workspaces/:id/runs/:runId',
        loadComponent: () =>
          import('./features/agent/agent-run-page.component').then((m) => m.AgentRunPageComponent),
      },
      { path: '', pathMatch: 'full', redirectTo: 'chat' },
    ],
  },
  { path: '**', redirectTo: 'chat' },
];
