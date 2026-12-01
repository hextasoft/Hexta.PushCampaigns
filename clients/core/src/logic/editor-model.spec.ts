import { sampleCampaign, sampleConfig } from '../testing/fixtures';
import { newCondition } from './audience';
import {
  EditorDraft,
  draftFingerprint,
  draftFromCampaign,
  emptyDraft,
  addLanguage,
  addableLanguages,
  removeLanguage,
  isHttpsUrl,
  quietHoursDelay,
  toCampaignRequest,
  toScheduleRequest,
  validateDraft,
} from './editor-model';

function filledDraft(): EditorDraft {
  const draft = emptyDraft(sampleConfig());
  draft.name = 'Pongal offer';
  draft.content['en'] = { title: 'Happy Pongal!', body: 'Gold at 30% off', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null };
  return draft;
}

describe('editor model', () => {
  it('starts empty: default language only, every device, send now', () => {
    const draft = emptyDraft(sampleConfig());
    expect(draft.languages).toEqual(['en']);
    expect(Object.keys(draft.content)).toEqual(['en']);
    expect(draft.devices).toEqual(['android', 'ios', 'browser']);
    expect(draft.conditions).toEqual([]);
    expect(draft.scheduleMode).toBe('now');
    expect(draft.link).toBeNull();
  });

  it('reads the http-api.md example campaign and writes the same request back', () => {
    const config = sampleConfig();
    const campaign = sampleCampaign();
    const draft = draftFromCampaign(campaign, config);
    expect(draft.scheduleMode).toBe('later');
    expect(draft.scheduleDate).toBe('2027-01-14');
    expect(draft.scheduleTime).toBe('09:00');
    expect(draft.link).toBe('plan');

    // An uploaded picture goes back by its key only: the address in the response is made by the server.
    expect(toCampaignRequest(draft, config)).toEqual({
      name: campaign.name,
      content: campaign.content.map((row) => ({ ...row, imageUrl: row.imageKey ? null : row.imageUrl })),
      audience: campaign.audience,
      festival: 'pongal',
    });
    expect(toScheduleRequest(draft, config)).toEqual({ sendAtUtc: '2027-01-14T03:30:00Z' });
  });

  it('sends the languages added, default first', () => {
    const config = sampleConfig();
    let draft = filledDraft();
    draft = addLanguage(draft, 'ta', config);
    draft.content['ta'] = { title: ' வணக்கம் ', body: 'உரை', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null };
    draft.link = 'https://example.com/offer';
    const request = toCampaignRequest(draft, config);
    expect(request.content.map((row) => row.language)).toEqual(['en', 'ta']);
    expect(request.content[1]).toEqual({
      language: 'ta',
      title: 'வணக்கம்',
      body: 'உரை',
      imageUrl: null,
      imageKey: null,
      imageUrlDark: null,
      imageKeyDark: null,
      link: 'https://example.com/offer',
    });
    expect(request.audience).toEqual({ devices: ['android', 'ios', 'browser'], conditions: [] });
    expect(request.festival).toBeNull();
  });

  it('saves an uploaded picture by its key and an address picture by its address', () => {
    const config = sampleConfig();
    const draft = filledDraft();
    draft.content['en'] = {
      ...draft.content['en']!,
      imageUrl: 'https://localhost:7180/push-images/a.jpg',
      imageKey: 'campaigns/2026/12/a.jpg',
      imageUrlDark: 'https://cdn.example.com/dark.png',
      imageKeyDark: null,
    };
    const [row] = toCampaignRequest(draft, config).content;
    expect(row).toMatchObject({
      imageUrl: null,
      imageKey: 'campaigns/2026/12/a.jpg',
      imageUrlDark: 'https://cdn.example.com/dark.png',
      imageKeyDark: null,
    });
  });

  it('schedules now as a null time', () => {
    expect(toScheduleRequest(filledDraft(), sampleConfig())).toEqual({ sendAtUtc: null });
  });

  it('accepts a complete draft', () => {
    expect(validateDraft(filledDraft(), sampleConfig(), 'draft')).toEqual([]);
    expect(validateDraft(filledDraft(), sampleConfig(), 'send')).toEqual([]);
  });

  it('asks for a name and the default language', () => {
    const codes = validateDraft(emptyDraft(sampleConfig()), sampleConfig(), 'draft').map((problem) => problem.code);
    expect(codes).toEqual(['nameRequired', 'defaultLanguageRequired']);
  });

  it('checks every language that has content, with the configured limits', () => {
    const draft = filledDraft();
    draft.content['en']!.title = 'x'.repeat(66);
    draft.languages = ['en', 'hi', 'ta'];
    draft.content['hi'] = { title: 'नमस्ते', body: '', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null };
    draft.content['ta'] = { title: '', body: 'y'.repeat(241), imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null };
    expect(validateDraft(draft, sampleConfig(), 'draft')).toEqual([
      { code: 'titleTooLong', language: 'en', used: 66, max: 65 },
      { code: 'bodyRequired', language: 'hi' },
      { code: 'titleRequired', language: 'ta' },
      { code: 'bodyTooLong', language: 'ta', used: 241, max: 240 },
    ]);
  });

  it('asks for text in every added language, and counts characters as people see them', () => {
    const config = sampleConfig();
    let draft = addLanguage(filledDraft(), 'hi', config);
    expect(validateDraft(draft, config, 'draft')).toEqual([
      { code: 'titleRequired', language: 'hi' },
      { code: 'bodyRequired', language: 'hi' },
    ]);
    draft = removeLanguage(draft, 'hi', config);
    // 65 family emoji are 65 characters on screen (715 UTF-16 units): within the 65 limit.
    draft.content['en']!.title = '👨‍👩‍👧‍👦'.repeat(65);
    expect(validateDraft(draft, config, 'draft')).toEqual([]);
    draft.content['en']!.title = '👨‍👩‍👧‍👦'.repeat(66);
    expect(validateDraft(draft, config, 'draft')).toEqual([{ code: 'titleTooLong', language: 'en', used: 66, max: 65 }]);
  });

  it('adds configured languages in order and never removes the default', () => {
    const config = { ...sampleConfig(), languages: [...sampleConfig().languages, { code: 'ar', name: 'العربية', direction: 'Rtl' }, { code: 'zh', name: '中文' }] };
    let draft = emptyDraft(config);
    expect(addableLanguages(draft, config).map((language) => language.name)).toEqual(['English', 'हिन्दी', 'தமிழ்', 'العربية', '中文'].slice(1));
    draft = addLanguage(draft, 'zh', config);
    draft = addLanguage(draft, 'ar', config);
    draft = addLanguage(draft, 'xx', config);
    expect(draft.languages).toEqual(['en', 'ar', 'zh']);
    expect(removeLanguage(draft, 'en', config)).toBe(draft);
    const removed = removeLanguage(draft, 'ar', config);
    expect(removed.languages).toEqual(['en', 'zh']);
    expect(removed.content['ar']).toBeUndefined();
  });

  it('reads the languages of a saved campaign, default first', () => {
    const config = sampleConfig();
    const campaign = sampleCampaign();
    campaign.content = [...campaign.content].reverse();
    expect(draftFromCampaign(campaign, config).languages).toEqual(['en', 'ta']);
  });

  it('wants a configured link or a full https address', () => {
    const config = sampleConfig();
    const draft = filledDraft();
    for (const link of ['plan', 'https://example.com/x', null]) {
      draft.link = link;
      expect(validateDraft(draft, config, 'draft')).toEqual([]);
    }
    for (const link of ['', 'http://example.com', 'example.com', 'unknownKey']) {
      draft.link = link;
      expect(validateDraft(draft, config, 'draft').map((problem) => problem.code)).toEqual(['linkUrlInvalid']);
    }
    expect(isHttpsUrl('https://a.b/c?d=1')).toBe(true);
    expect(isHttpsUrl('javascript:alert(1)')).toBe(false);
  });

  it('needs a device and finished conditions', () => {
    const config = sampleConfig();
    const draft = filledDraft();
    draft.devices = [];
    draft.conditions = [newCondition(config.dimensions[0]!)];
    expect(validateDraft(draft, config, 'draft')).toEqual([
      { code: 'devicesRequired' },
      { code: 'conditionIncomplete', key: 'state' },
    ]);
  });

  it('checks the send time only when sending', () => {
    const config = sampleConfig();
    const draft = filledDraft();
    draft.scheduleMode = 'later';
    draft.scheduleDate = '';
    expect(validateDraft(draft, config, 'draft')).toEqual([]);
    expect(validateDraft(draft, config, 'send')).toEqual([{ code: 'scheduleRequired' }]);

    const now = new Date('2027-01-14T04:00:00Z'); // 9:30 AM in India
    draft.scheduleDate = '2027-01-14';
    draft.scheduleTime = '09:00';
    expect(validateDraft(draft, config, 'send', now)).toEqual([{ code: 'schedulePast' }]);
    draft.scheduleTime = '10:00';
    expect(validateDraft(draft, config, 'send', now)).toEqual([]);
  });

  it('says when quiet hours delay the send', () => {
    const config = sampleConfig();
    const draft = filledDraft();
    expect(quietHoursDelay(draft, config, new Date('2027-01-14T17:00:00Z'))).toBe('now'); // 10:30 PM IST
    expect(quietHoursDelay(draft, config, new Date('2027-01-14T06:00:00Z'))).toBeNull(); // 11:30 AM IST
    draft.scheduleMode = 'later';
    draft.scheduleTime = '22:00';
    expect(quietHoursDelay(draft, config)).toBe('picked');
    draft.scheduleTime = '09:00';
    expect(quietHoursDelay(draft, config)).toBeNull();
    expect(quietHoursDelay(draft, { ...config, quietHours: null })).toBeNull();
  });

  it('changes the fingerprint for saved fields only', () => {
    const config = sampleConfig();
    const draft = filledDraft();
    const before = draftFingerprint(draft, config);
    expect(draftFingerprint({ ...draft, scheduleMode: 'later', scheduleTime: '11:00' }, config)).toBe(before);
    expect(draftFingerprint({ ...draft, name: 'Other' }, config)).not.toBe(before);
    expect(draftFingerprint({ ...draft, conditions: [newCondition(config.dimensions[0]!)] }, config)).not.toBe(before);
  });
});
