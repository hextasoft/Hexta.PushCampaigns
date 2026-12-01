import { EnvironmentProviders, InjectionToken, Injectable, inject, makeEnvironmentProviders } from '@angular/core';
import {
  PushSettings,
  checkPushCampaignsOptions,
  type PushCampaignsOptions,
  type PushConfirmRequest,
} from '@hexta/push-campaigns-core';

// The options and the settings helpers are shared with the React library (@hexta/push-campaigns-core).
export type { PushCampaignsOptions, PushConfirmRequest };

export const PUSH_CAMPAIGNS_OPTIONS = new InjectionToken<PushCampaignsOptions>('PUSH_CAMPAIGNS_OPTIONS');

/**
 * Configures the campaign pages.
 *
 * ```ts
 * providers: [provideHttpClient(), providePushCampaigns({ apiBaseUrl: '/api/push', sender: 'platform' })]
 * ```
 */
export function providePushCampaigns(options: PushCampaignsOptions): EnvironmentProviders {
  checkPushCampaignsOptions(options, 'providePushCampaigns');
  return makeEnvironmentProviders([{ provide: PUSH_CAMPAIGNS_OPTIONS, useValue: options }]);
}

/** Options with defaults applied, plus text, number and date helpers the pages share. */
@Injectable({ providedIn: 'root' })
export class PushCampaignsSettings extends PushSettings {
  constructor() {
    const options = inject(PUSH_CAMPAIGNS_OPTIONS, { optional: true });
    if (!options) {
      throw new Error(
        'Push campaigns are not configured. Add providePushCampaigns({ apiBaseUrl, sender }) to the providers.',
      );
    }
    super(options);
  }
}
