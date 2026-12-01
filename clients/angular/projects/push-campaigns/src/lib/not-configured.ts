/**
 * The services are provided by `providePushCampaigns()`, in the injector it is added to (the application's, or a
 * lazy route's `providers`). Asked for anywhere else, they explain what is missing instead of failing with
 * "No provider".
 */
export function pushCampaignsNotConfigured(): never {
  throw new Error(
    'Push campaigns are not configured. Add providePushCampaigns({ apiBaseUrl, sender }) to the providers of the ' +
      'application, or of the route that shows the pages.',
  );
}
