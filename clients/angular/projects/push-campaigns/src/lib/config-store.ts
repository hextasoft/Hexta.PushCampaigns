import { httpResource } from '@angular/common/http';
import { Injectable, computed, inject } from '@angular/core';
import { PushNames } from '@hexta/push-campaigns-core';
import { PushCampaignsApi } from './api';
import { CampaignStatus, PushDeviceKind, PushEditorConfig } from './models';
import { PushCampaignsSettings } from './options';
import { pushCampaignsNotConfigured } from './not-configured';
import { TextDirection } from './logic/text';

/** `GET /config`, loaded once and shared by the pages, plus names for codes. */
@Injectable({ providedIn: 'root', useFactory: pushCampaignsNotConfigured })
export class PushConfigStore {
  private readonly api = inject(PushCampaignsApi);
  private readonly settings = inject(PushCampaignsSettings);

  readonly resource = httpResource<PushEditorConfig>(() => this.api.read(this.api.configUrl()));
  readonly config = computed(() => (this.resource.hasValue() ? this.resource.value() : null));
  readonly timeZone = computed(() => this.config()?.timeZone ?? 'UTC');
  /** The shared naming rules (core), for the configuration loaded so far. */
  private readonly names = computed(() => new PushNames(this.config(), this.settings.labels));

  languageName(code: string | null | undefined): string {
    return this.names().languageName(code);
  }

  /** Writing direction of a language (configured, or from its tag). */
  languageDirection(code: string | null | undefined): TextDirection {
    return this.names().languageDirection(code);
  }

  deviceName(device: PushDeviceKind | string | null | undefined): string {
    return this.names().deviceName(device);
  }

  statusName(status: CampaignStatus): string {
    return this.names().statusName(status);
  }

  dimensionLabel(key: string): string {
    return this.names().dimensionLabel(key);
  }
}
