import { Routes } from '@angular/router';
import { CampaignEditorPage } from './pages/campaign-editor.page';
import { CampaignListPage } from './pages/campaign-list.page';
import { CampaignResultsPage } from './pages/campaign-results.page';
import { pushCampaignsUnsavedChangesGuard } from './unsaved-changes';

/**
 * The campaign pages, for a product's router:
 *
 * ```ts
 * { path: 'campaigns', loadChildren: () => import('@hexta/push-campaigns').then((m) => m.pushCampaignsRoutes) }
 * ```
 *
 * `''` list · `new` editor · `:id` editor · `:id/results` results.
 */
export const pushCampaignsRoutes: Routes = [
  { path: '', component: CampaignListPage },
  { path: 'new', component: CampaignEditorPage, canDeactivate: [pushCampaignsUnsavedChangesGuard] },
  { path: ':id/results', component: CampaignResultsPage },
  { path: ':id', component: CampaignEditorPage, canDeactivate: [pushCampaignsUnsavedChangesGuard] },
];
