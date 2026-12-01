import { DEFAULT_PUSH_CAMPAIGN_LABELS as labels } from './labels';
import { CampaignResults } from './models';
import {
  failureReasonLabel,
  funnel,
  funnelStepRate,
  isReportLive,
  percentOf,
  recipientReasonLabel,
  skipReasonLabel,
} from './report';

const totals: CampaignResults['totals'] = { targeted: 1200, sent: 1000, delivered: 900, opened: 180, failed: 12, skipped: 200 };

describe('delivery report logic', () => {
  it('builds the funnel with % of sent', () => {
    expect(funnel(totals).map((step) => [step.key, step.count, step.percentOfSent, step.width])).toEqual([
      ['targeted', 1200, null, 100],
      ['sent', 1000, 100, 83],
      ['delivered', 900, 90, 75],
      ['opened', 180, 18, 15],
    ]);
    expect(percentOf(1, 3)).toBe(33.3);
    expect(percentOf(1, 0)).toBeNull();
  });

  it('prefers the server’s rates', () => {
    const withRates = { ...totals, deliveredRate: 89.9 };
    const steps = funnel(withRates);
    expect(funnelStepRate(steps[2]!, withRates)).toBe(89.9);
    expect(funnelStepRate(steps[3]!, withRates)).toBe(18);
  });

  it('names reasons, and shows unknown ones as the server does', () => {
    expect(skipReasonLabel('weeklyCap', labels)).toBe('Weekly limit reached');
    expect(failureReasonLabel('tokenNotRegistered', labels)).toBe('App removed or sign-in expired');
    expect(failureReasonLabel('somethingNew', labels)).toBe('somethingNew');
    expect(recipientReasonLabel({ name: 'A', reference: null, status: 'skipped', reason: 'optedOut', atUtc: null }, labels)).toBe(
      'Turned offers off',
    );
    expect(recipientReasonLabel({ name: 'A', reference: null, status: 'sent', atUtc: null }, labels)).toBe('—');
  });

  it('is live while sending, or planned and partly held', () => {
    expect(isReportLive(null)).toBe(false);
    expect(isReportLive({ status: 'sending', progress: null } as CampaignResults)).toBe(true);
    expect(isReportLive({ status: 'scheduled', progress: { done: 1, total: 2 } } as CampaignResults)).toBe(true);
    expect(isReportLive({ status: 'sent', progress: null } as CampaignResults)).toBe(false);
  });
});
