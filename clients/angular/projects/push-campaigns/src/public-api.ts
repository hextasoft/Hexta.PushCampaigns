/*
 * Public API of @hexta/push-campaigns.
 */

// Configuration
export {
  providePushCampaigns,
  PUSH_CAMPAIGNS_OPTIONS,
  PushCampaignsSettings,
  type PushCampaignsOptions,
  type PushConfirmRequest,
} from './lib/options';
export {
  DEFAULT_PUSH_CAMPAIGN_LABELS,
  formatLabel,
  type PushCampaignLabels,
  type PushCampaignLabelKey,
} from './lib/labels';

// Routes, pages and guard
export { pushCampaignsRoutes } from './lib/routes';
export { CampaignListPage } from './lib/pages/campaign-list.page';
export { CampaignEditorPage } from './lib/pages/campaign-editor.page';
export { CampaignResultsPage } from './lib/pages/campaign-results.page';
export { pushCampaignsUnsavedChangesGuard, type HasUnsavedChanges } from './lib/unsaved-changes';

// Components
export { PushPreviewComponent } from './lib/components/push-preview.component';
export { AudienceBuilderComponent } from './lib/components/audience-builder.component';
export { ImagePickerComponent, type PushImageTheme } from './lib/components/image-picker.component';
export { PushCropperComponent } from './lib/components/cropper.component';

// Helpers
export { languageDirection, countCharacters, applyTokens, type PushToken, type TextDirection } from './lib/logic/text';
export { notificationImageRules, planImage, NOTIFICATION_IMAGE_TARGET_WIDTH, type NotificationImageRules } from './lib/logic/notification-image';
export { funnel, percentOf, REPORT_REFRESH_MS } from './lib/pages/campaign-results.page';

// Services
export { PushCampaignsApi } from './lib/api';
export { PushConfigStore } from './lib/config-store';
export { PushConfirmService } from './lib/ui/confirm';

// HTTP shapes
export * from './lib/models';
