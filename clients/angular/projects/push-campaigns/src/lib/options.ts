import { EnvironmentProviders, InjectionToken, Injectable, inject, makeEnvironmentProviders } from '@angular/core';
import {
  PushSettings,
  checkPushCampaignsOptions,
  type PushCampaignsOptions,
  type PushConfirmRequest,
} from '@hexta/push-campaigns-core';
import { PushCampaignsApi } from './api';
import { PushConfigStore } from './config-store';
import { pushCampaignsNotConfigured } from './not-configured';
import { PushConfirmService } from './ui/confirm';

// The options and the settings helpers are shared with the React library (@hexta/push-campaigns-core).
export type { PushCampaignsOptions, PushConfirmRequest };

export const PUSH_CAMPAIGNS_OPTIONS = new InjectionToken<PushCampaignsOptions>('PUSH_CAMPAIGNS_OPTIONS');

/**
 * Configures the campaign pages, in the application's providers or in the providers of the route that shows them:
 *
 * ```ts
 * providers: [provideHttpClient(), providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform' })]
 * // or, only where the pages are:
 * { path: 'campaigns', providers: [providePushCampaigns({ … })], loadChildren: () => … }
 * ```
 *
 * The options and the services that use them (settings, API, configuration store, confirmation) are provided
 * together, in the injector this is added to, so the pages find them on a lazy route too. Two routes can show the
 * pages with different options (for example `/admin/push` and `/shop/push`), each with its own services.
 */
export function providePushCampaigns(
  options: PushCampaignsOptions | (() => PushCampaignsOptions),
): EnvironmentProviders {
  // A function runs in the injection context, so the options can use the product's services, for example
  // `providePushCampaigns(() => ({ …, confirm: (request) => dialog.ask(request) }))` with `dialog = inject(MyDialog)`.
  const optionsProvider =
    typeof options === 'function'
      ? { provide: PUSH_CAMPAIGNS_OPTIONS, useFactory: () => checked(options()) }
      : { provide: PUSH_CAMPAIGNS_OPTIONS, useValue: checked(options) };
  return makeEnvironmentProviders([
    optionsProvider,
    { provide: PushCampaignsSettings, useFactory: () => new PushCampaignsSettings() },
    { provide: PushCampaignsApi, useFactory: () => new PushCampaignsApi() },
    { provide: PushConfigStore, useFactory: () => new PushConfigStore() },
    { provide: PushConfirmService, useFactory: () => new PushConfirmService() },
  ]);
}

function checked(options: PushCampaignsOptions): PushCampaignsOptions {
  checkPushCampaignsOptions(options, 'providePushCampaigns');
  return options;
}

/**
 * Options with defaults applied, plus text, number and date helpers the pages share. Provided by
 * {@link providePushCampaigns}.
 */
@Injectable({ providedIn: 'root', useFactory: pushCampaignsNotConfigured })
export class PushCampaignsSettings extends PushSettings {
  constructor() {
    const options = inject(PUSH_CAMPAIGNS_OPTIONS, { optional: true });
    if (!options) pushCampaignsNotConfigured();
    super(options);
  }
}
