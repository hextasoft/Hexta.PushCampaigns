import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { providePushCampaigns } from '@hexta/push-campaigns';
import { routes } from './app.routes';
import { MOCK_BASE, mockPushBackend } from './mock-backend';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([mockPushBackend])),
    providePushCampaigns({
      apiBaseUrl: MOCK_BASE,
      sender: 'platform',
      // Example only: a product turns its in-app paths into full addresses for the "Opens …" hint.
      linkResolver: (link) => `app.example.com${link.path}`,
      labels: { appName: 'Example Books' },
    }),
  ],
};
