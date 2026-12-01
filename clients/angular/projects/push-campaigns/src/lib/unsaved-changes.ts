import { inject } from '@angular/core';
import { CanDeactivateFn } from '@angular/router';
import { PushCampaignsSettings } from './options';
import { PushConfirmService } from './ui/confirm';

/** A page that can tell whether it has changes that aren't saved (the campaign editor does). */
export interface HasUnsavedChanges {
  hasUnsavedChanges(): boolean;
}

/**
 * "Leave this page?" before leaving an editor with unsaved changes. The library's routes use it already; a product
 * that mounts the editor component on its own route adds `canDeactivate: [pushCampaignsUnsavedChangesGuard]`.
 */
export const pushCampaignsUnsavedChangesGuard: CanDeactivateFn<HasUnsavedChanges> = (component) => {
  if (!component?.hasUnsavedChanges?.()) return true;
  const labels = inject(PushCampaignsSettings).labels;
  return inject(PushConfirmService).ask({
    title: labels.unsavedTitle,
    message: labels.unsavedMessage,
    confirmLabel: labels.unsavedLeave,
    cancelLabel: labels.unsavedStay,
    tone: 'danger',
  });
};
