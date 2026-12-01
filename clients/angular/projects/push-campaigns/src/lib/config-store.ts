import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { PushCampaignsApi } from './api';
import { CampaignStatus, PushDeviceKind, PushEditorConfig } from './models';
import { PushCampaignsSettings } from './options';
import { PushCampaignLabelKey } from './labels';
import { TextDirection, languageDirection } from './logic/text';

const STATUS_LABELS: Record<CampaignStatus, PushCampaignLabelKey> = {
  draft: 'statusDraft',
  scheduled: 'statusScheduled',
  sending: 'statusSending',
  sent: 'statusSent',
  cancelled: 'statusCancelled',
};

const DEVICE_LABELS: Record<PushDeviceKind, PushCampaignLabelKey> = {
  android: 'deviceAndroid',
  ios: 'deviceIos',
  browser: 'deviceBrowser',
};

/** `GET /config`, loaded once and shared by the pages, plus names for codes. */
@Injectable({ providedIn: 'root' })
export class PushConfigStore {
  private readonly api = inject(PushCampaignsApi);
  private readonly settings = inject(PushCampaignsSettings);

  readonly resource = httpResource<PushEditorConfig>(() => this.api.read(this.api.configUrl()));
  readonly config = computed(() => (this.resource.hasValue() ? this.resource.value() : null));
  readonly timeZone = computed(() => this.config()?.timeZone ?? 'UTC');

  languageName(code: string | null | undefined): string {
    if (!code) return this.settings.labels.dash;
    return this.config()?.languages.find((language) => language.code === code)?.name ?? code;
  }

  /** Writing direction of a language (configured, or from its tag). */
  languageDirection(code: string | null | undefined): TextDirection {
    if (!code) return 'ltr';
    return languageDirection(this.config()?.languages.find((language) => language.code === code) ?? code);
  }

  deviceName(device: PushDeviceKind | string | null | undefined): string {
    if (!device) return this.settings.labels.dash;
    const key = DEVICE_LABELS[device as PushDeviceKind];
    return key ? this.settings.labels[key] : device;
  }

  statusName(status: CampaignStatus): string {
    return this.settings.labels[STATUS_LABELS[status]] ?? status;
  }

  dimensionLabel(key: string): string {
    return this.config()?.dimensions.find((dimension) => dimension.key === key)?.label ?? key;
  }
}
