import {
  Campaign,
  CampaignContent,
  CampaignRequest,
  PushDeviceKind,
  PushEditorConfig,
  PushLanguage,
  ScheduleRequest,
} from '../models';
import {
  ConditionDraft,
  audienceRequest,
  fromApiCondition,
  isConditionComplete,
} from './audience';
import { countCharacters } from './text';
import { isInQuietHours, utcToZoned, zonedToUtcIso } from './time-zone';

/**
 * Text and picture in one language. A picture uploaded through `POST /images` has its store key (what is saved) and
 * its address (what the preview shows); a picture given as an https address has only the address.
 */
export interface ContentDraft {
  title: string;
  body: string;
  imageUrl: string | null;
  imageKey: string | null;
  /** Dark-mode picture; optional, falls back to the light one. */
  imageUrlDark: string | null;
  imageKeyDark: string | null;
}

/** Everything the editor holds. One link for every language; text and picture per language. */
export interface EditorDraft {
  name: string;
  /**
   * Languages the campaign has text for, default first. The default language is always there; the others are added
   * and removed with "Add language".
   */
  languages: string[];
  content: Record<string, ContentDraft>;
  /**
   * A configured link key, an https address, or null for the app's home screen. An empty string means "a web
   * address" was chosen and is still to be typed.
   */
  link: string | null;
  devices: PushDeviceKind[];
  conditions: ConditionDraft[];
  scheduleMode: 'now' | 'later';
  /** `YYYY-MM-DD` in the configured time zone. */
  scheduleDate: string;
  /** `HH:mm` in the configured time zone. */
  scheduleTime: string;
  festival: string | null;
}

export type DraftProblem =
  | { code: 'nameRequired' }
  | { code: 'defaultLanguageRequired'; language: string }
  | { code: 'titleRequired' | 'bodyRequired'; language: string }
  | { code: 'titleTooLong' | 'bodyTooLong'; language: string; used: number; max: number }
  | { code: 'linkUrlInvalid' }
  | { code: 'devicesRequired' }
  | { code: 'conditionIncomplete'; key: string }
  | { code: 'scheduleRequired' }
  | { code: 'schedulePast' };

export const DEFAULT_SCHEDULE_TIME = '10:00';

/** Characters as a person sees them (grapheme clusters); the counters and the length checks use it. */
export function textLength(text: string): number {
  return countCharacters(text);
}

export function emptyContent(): ContentDraft {
  return { title: '', body: '', imageUrl: null, imageKey: null, imageUrlDark: null, imageKeyDark: null };
}

export function emptyDraft(config: PushEditorConfig): EditorDraft {
  return {
    name: '',
    languages: [config.defaultLanguage],
    content: { [config.defaultLanguage]: emptyContent() },
    link: null,
    devices: [...config.devices],
    conditions: [],
    scheduleMode: 'now',
    scheduleDate: '',
    scheduleTime: DEFAULT_SCHEDULE_TIME,
    festival: null,
  };
}

/** Default first, then the configured order; languages not configured (from an older campaign) keep their place last. */
function orderLanguages(codes: readonly string[], config: PushEditorConfig): string[] {
  const unique = [...new Set(codes)];
  const configured = config.languages.map((language) => language.code);
  const rank = (code: string) =>
    code === config.defaultLanguage ? -1 : configured.includes(code) ? configured.indexOf(code) : configured.length;
  return unique
    .map((code, index) => ({ code, index }))
    .sort((first, second) => rank(first.code) - rank(second.code) || first.index - second.index)
    .map((item) => item.code);
}

export function draftFromCampaign(campaign: Campaign, config: PushEditorConfig): EditorDraft {
  const draft = emptyDraft(config);
  draft.name = campaign.name ?? '';
  for (const row of campaign.content ?? []) {
    draft.content[row.language] = {
      title: row.title ?? '',
      body: row.body ?? '',
      imageUrl: row.imageUrl ?? null,
      imageKey: row.imageKey ?? null,
      imageUrlDark: row.imageUrlDark ?? null,
      imageKeyDark: row.imageKeyDark ?? null,
    };
  }
  draft.languages = orderLanguages([config.defaultLanguage, ...(campaign.content ?? []).map((row) => row.language)], config);
  const withLink =
    campaign.content?.find((row) => row.language === config.defaultLanguage && row.link) ??
    campaign.content?.find((row) => row.link);
  draft.link = withLink?.link ?? null;
  const devices = campaign.audience?.devices ?? [];
  draft.devices = devices.length ? config.devices.filter((device) => devices.includes(device)) : [...config.devices];
  draft.conditions = (campaign.audience?.conditions ?? []).map(fromApiCondition);
  if (campaign.scheduledAtUtc) {
    const zoned = utcToZoned(campaign.scheduledAtUtc, config.timeZone);
    draft.scheduleMode = 'later';
    draft.scheduleDate = zoned.date;
    draft.scheduleTime = zoned.time;
  }
  draft.festival = campaign.festival ?? null;
  return draft;
}

/** Configured languages not in the campaign yet, in the configured order (the "Add language" list). */
export function addableLanguages(draft: EditorDraft, config: PushEditorConfig): PushLanguage[] {
  return config.languages.filter((language) => !draft.languages.includes(language.code));
}

/** Adds a configured language (empty text). Unknown or already added: unchanged. */
export function addLanguage(draft: EditorDraft, code: string, config: PushEditorConfig): EditorDraft {
  if (draft.languages.includes(code) || !config.languages.some((language) => language.code === code)) return draft;
  return {
    ...draft,
    languages: orderLanguages([...draft.languages, code], config),
    content: { ...draft.content, [code]: draft.content[code] ?? emptyContent() },
  };
}

/** Removes a language and its text and picture. The default language can't be removed. */
export function removeLanguage(draft: EditorDraft, code: string, config: PushEditorConfig): EditorDraft {
  if (code === config.defaultLanguage || !draft.languages.includes(code)) return draft;
  const content = { ...draft.content };
  delete content[code];
  return { ...draft, languages: draft.languages.filter((item) => item !== code), content };
}

/** A language has content once any of its text or its picture is filled in. */
export function hasContent(content: ContentDraft | undefined): boolean {
  return !!content && (!!content.title.trim() || !!content.body.trim() || !!content.imageUrl || !!content.imageUrlDark);
}

/** Languages to send: every language in the campaign, default first. */
export function languagesToSend(draft: EditorDraft, config: PushEditorConfig): string[] {
  return orderLanguages([config.defaultLanguage, ...draft.languages], config);
}

export function isHttpsUrl(value: string): boolean {
  try {
    const url = new URL(value.trim());
    return url.protocol === 'https:' && !!url.hostname;
  } catch {
    return false;
  }
}

/** Whether a link value is one of the configured links (otherwise it should be an https address). */
export function isConfiguredLink(link: string | null, config: PushEditorConfig): boolean {
  return !!link && config.links.some((option) => option.key === link);
}

/** Body of `POST /campaigns` and `PUT /campaigns/{id}`. */
export function toCampaignRequest(draft: EditorDraft, config: PushEditorConfig): CampaignRequest {
  const link = draft.link?.trim() || null;
  const content: CampaignContent[] = languagesToSend(draft, config).map((language) => {
    const row = draft.content[language] ?? emptyContent();
    // An uploaded picture is saved by its key (the server makes a fresh address when it sends); an address is sent
    // only for a picture that has no key.
    return {
      language,
      title: row.title.trim(),
      body: row.body.trim(),
      imageUrl: row.imageKey ? null : row.imageUrl,
      imageKey: row.imageKey,
      imageUrlDark: row.imageKeyDark ? null : row.imageUrlDark,
      imageKeyDark: row.imageKeyDark,
      link,
    };
  });
  return {
    name: draft.name.trim(),
    content,
    audience: audienceRequest(config, draft.devices, draft.conditions),
    festival: draft.festival,
  };
}

/** Body of `POST /campaigns/{id}/schedule`, or null when the date or time is missing. */
export function toScheduleRequest(draft: EditorDraft, config: PushEditorConfig): ScheduleRequest | null {
  if (draft.scheduleMode === 'now') return { sendAtUtc: null };
  const sendAtUtc = zonedToUtcIso(draft.scheduleDate, draft.scheduleTime, config.timeZone);
  return sendAtUtc ? { sendAtUtc } : null;
}

/**
 * Problems that stop a save (`intent: 'draft'`) or a schedule/send (`intent: 'send'`), in the order the page shows
 * them. The server checks the same rules again.
 */
export function validateDraft(
  draft: EditorDraft,
  config: PushEditorConfig,
  intent: 'draft' | 'send',
  now: Date = new Date(),
): DraftProblem[] {
  const problems: DraftProblem[] = [];
  if (!draft.name.trim()) problems.push({ code: 'nameRequired' });

  const defaultContent = draft.content[config.defaultLanguage];
  if (!hasContent(defaultContent)) {
    problems.push({ code: 'defaultLanguageRequired', language: config.defaultLanguage });
  }
  for (const language of languagesToSend(draft, config)) {
    const row = draft.content[language];
    if (!row || (language === config.defaultLanguage && !hasContent(row))) continue;
    if (!row.title.trim()) problems.push({ code: 'titleRequired', language });
    if (!row.body.trim()) problems.push({ code: 'bodyRequired', language });
    const titleLength = textLength(row.title.trim());
    if (titleLength > config.text.titleMax) {
      problems.push({ code: 'titleTooLong', language, used: titleLength, max: config.text.titleMax });
    }
    const bodyLength = textLength(row.body.trim());
    if (bodyLength > config.text.bodyMax) {
      problems.push({ code: 'bodyTooLong', language, used: bodyLength, max: config.text.bodyMax });
    }
  }

  // An empty string means "a web address" was chosen but not typed yet.
  if (draft.link !== null && !isConfiguredLink(draft.link, config) && !isHttpsUrl(draft.link)) {
    problems.push({ code: 'linkUrlInvalid' });
  }
  if (draft.devices.length === 0) problems.push({ code: 'devicesRequired' });
  for (const condition of draft.conditions) {
    if (!isConditionComplete(condition)) problems.push({ code: 'conditionIncomplete', key: condition.key });
  }

  if (intent === 'send' && draft.scheduleMode === 'later') {
    const request = toScheduleRequest(draft, config);
    if (!request?.sendAtUtc) problems.push({ code: 'scheduleRequired' });
    else if (Date.parse(request.sendAtUtc) <= now.getTime()) problems.push({ code: 'schedulePast' });
  }
  return problems;
}

/** Whether sending would wait for quiet hours to end: the picked time, or now when sending now. */
export function quietHoursDelay(
  draft: EditorDraft,
  config: PushEditorConfig,
  now: Date = new Date(),
): 'now' | 'picked' | null {
  if (draft.scheduleMode === 'now') {
    return isInQuietHours(utcToZoned(now, config.timeZone).time, config.quietHours) ? 'now' : null;
  }
  if (!draft.scheduleTime) return null;
  return isInQuietHours(draft.scheduleTime, config.quietHours) ? 'picked' : null;
}

/**
 * A stable text form of what "Save draft" would save, to tell whether there are unsaved changes. The send time is
 * not part of it: it is only stored when the campaign is scheduled.
 */
export function draftFingerprint(draft: EditorDraft, config: PushEditorConfig): string {
  return JSON.stringify({
    request: toCampaignRequest(draft, config),
    pending: draft.conditions.filter((condition) => !isConditionComplete(condition)).map((condition) => condition.key),
  });
}
