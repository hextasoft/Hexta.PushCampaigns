/*
 * Public API of @hexta/push-campaigns-react.
 */

// Provider and context
export {
  PushCampaignsProvider,
  usePushCampaigns,
  usePushSettings,
  usePushClient,
  usePushConfirm,
  type PushCampaignsProviderProps,
  type PushCampaignsContextValue,
} from './provider';

// Pages
export { CampaignList, type CampaignListProps } from './pages/campaign-list';
export { CampaignEditor, type CampaignEditorProps } from './pages/campaign-editor';
export { CampaignReport, type CampaignReportProps } from './pages/campaign-report';

// Components
export { PushPreview, type PushPreviewProps, type PushPreviewTheme } from './components/push-preview';
export { AudienceBuilder, type AudienceBuilderProps } from './components/audience-builder';
export { ImagePicker, type ImagePickerProps, type PushImageTheme, type PushPicture } from './components/image-picker';
export { Cropper } from './components/cropper';
export { ConfirmDialog } from './ui/confirm';

// Navigation (router-agnostic)
export { pushRoutePath, type PushRoute, type PushNavigateOptions, type PushNavigationProps } from './ui/nav';

// Hooks
export {
  usePushConfig,
  useCampaigns,
  useCampaign,
  useCampaignReport,
  useRecipients,
  useAudienceCount,
  useDimensionOptions,
  useFestivals,
  type CampaignReportResource,
  type AudienceCountState,
} from './hooks/campaigns';
export { useResource, type PushResource, type ResourceStatus } from './hooks/use-resource';
export { useWebPush, type WebPushState } from './hooks/web-push';

// Styles
export { PUSH_CAMPAIGNS_CSS } from './styles';

// Everything framework-free (HTTP shapes, client, helpers, labels), so one import is enough.
export * from '@hexta/push-campaigns-core';
