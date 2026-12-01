import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';
import { demoServer } from './server-choice';

@Component({
  selector: 'demo-root',
  imports: [RouterOutlet, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="bar">
      <a routerLink="/campaigns" class="brand">Example Books</a>
      <span class="tag">Push campaigns demo ({{ serverName }})</span>
    </header>
    <main>
      <router-outlet />
    </main>
  `,
  styles: `
    .bar { display: flex; align-items: center; gap: 12px; padding: 12px 16px; background: var(--demo-ink); color: #fff; }
    .brand { color: #fff; font-weight: 700; text-decoration: none; }
    .tag { font-size: 0.8125rem; opacity: 0.75; }
    main { padding: 20px 16px 48px; }
  `,
})
export class App {
  protected readonly serverName = demoServer().apiBaseUrl ?? 'pretend server';
}
