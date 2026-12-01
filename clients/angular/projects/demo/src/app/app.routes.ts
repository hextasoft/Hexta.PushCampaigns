import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'campaigns' },
  {
    path: 'campaigns',
    loadChildren: () => import('@hexta/push-campaigns').then((m) => m.pushCampaignsRoutes),
  },
];
