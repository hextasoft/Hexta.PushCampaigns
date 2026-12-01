import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { providePushCampaigns } from '@hexta/push-campaigns';
import { routes } from './app.routes';
import { MOCK_BASE, mockPushBackend } from './mock-backend';
import { demoServer } from './server-choice';

const server = demoServer();

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    // The pretend server answers only when no real server was chosen.
    provideHttpClient(withInterceptors(server.apiBaseUrl ? [] : [mockPushBackend])),
    providePushCampaigns({
      apiBaseUrl: server.apiBaseUrl ?? MOCK_BASE,
      sender: server.sender,
      senderHeader: server.senderHeader,
      // The campaigns sample host's development-only sign-in: act as a seeded person.
      headers: server.devUser ? { 'X-Dev-User': server.devUser } : undefined,
      // Example only: a product turns its in-app paths into full addresses for the "Opens …" hint.
      linkResolver: (link) => `app.example.com${link.path}`,
      labels: { appName: 'Example Books' },
    }),
  ],
};
