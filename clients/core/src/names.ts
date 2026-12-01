import { PushCampaignLabelKey, PushCampaignLabels } from './labels';
import { TextDirection, languageDirection } from './logic/text';
import { CampaignStatus, PushDeviceKind, PushEditorConfig } from './models';

/** Label of each campaign status. */
export const CAMPAIGN_STATUS_LABELS: Record<CampaignStatus, PushCampaignLabelKey> = {
  draft: 'statusDraft',
  scheduled: 'statusScheduled',
  sending: 'statusSending',
  sent: 'statusSent',
  cancelled: 'statusCancelled',
};

/** Label of each kind of device. */
export const DEVICE_LABELS: Record<PushDeviceKind, PushCampaignLabelKey> = {
  android: 'deviceAndroid',
  ios: 'deviceIos',
  browser: 'deviceBrowser',
};

/**
 * Names for the codes in the HTTP shapes (languages, devices, statuses, dimensions), from `GET /config` and the
 * labels. `config` may be null while it loads: codes are then shown as they are.
 */
export class PushNames {
  constructor(
    private readonly config: PushEditorConfig | null,
    private readonly labels: PushCampaignLabels,
  ) {}

  get timeZone(): string {
    return this.config?.timeZone ?? 'UTC';
  }

  languageName(code: string | null | undefined): string {
    if (!code) return this.labels.dash;
    return this.config?.languages.find((language) => language.code === code)?.name ?? code;
  }

  /** Writing direction of a language (configured, or from its tag). */
  languageDirection(code: string | null | undefined): TextDirection {
    if (!code) return 'ltr';
    return languageDirection(this.config?.languages.find((language) => language.code === code) ?? code);
  }

  deviceName(device: PushDeviceKind | string | null | undefined): string {
    if (!device) return this.labels.dash;
    const key = DEVICE_LABELS[device as PushDeviceKind];
    return key ? this.labels[key] : device;
  }

  statusName(status: CampaignStatus): string {
    return this.labels[CAMPAIGN_STATUS_LABELS[status]] ?? status;
  }

  dimensionLabel(key: string): string {
    return this.config?.dimensions.find((dimension) => dimension.key === key)?.label ?? key;
  }
}
