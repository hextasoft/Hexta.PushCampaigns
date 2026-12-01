import {
  addLanguage,
  addableLanguages,
  applyFestival,
  confirmationNeeded,
  displayClockTime,
  draftFingerprint,
  draftFromCampaign,
  emptyContent,
  emptyDraft,
  festivalYears,
  hasContent,
  isConfiguredLink,
  isConflict,
  problemMessages,
  quietHoursDelay,
  removeLanguage,
  textLength,
  toCampaignRequest,
  toScheduleRequest,
  upcomingFestivals,
  utcToZoned,
  validateDraft,
  type AudienceCount,
  type Campaign,
  type ContentDraft,
  type DraftProblem,
  type EditorDraft,
  type Festival,
  type ScheduleRequest,
} from '@hexta/push-campaigns-core';
import { useEffect, useMemo, useRef, useState } from 'react';
import { AudienceBuilder } from '../components/audience-builder';
import { ImagePicker, type PushImageTheme, type PushPicture } from '../components/image-picker';
import { PushPreview } from '../components/push-preview';
import { useCampaign, useFestivals, usePushConfig } from '../hooks/campaigns';
import { usePushCampaigns } from '../provider';
import { NavLink, type PushNavigationProps } from '../ui/nav';
import { Tabs, type TabOption } from '../ui/tabs';

const WEB_LINK = '__web__';

export interface CampaignEditorProps extends PushNavigationProps {
  /** The campaign to edit; absent for a new one. */
  id?: string | null;
  /**
   * A new campaign was saved for the first time and has this id. Use it to show the campaign's own address without
   * leaving the page, e.g. `window.history.replaceState(null, '', base + id)` (navigating would start the editor
   * again).
   */
  onCreated?: (id: string) => void;
  /** Called whenever "has unsaved changes" changes, for the product's "Leave this page?" guard. */
  onDirtyChange?: (dirty: boolean) => void;
}

type Notice = { tone: 'success' | 'danger' | 'default'; text: string } | null;
type Busy = 'save' | 'send' | 'test' | null;

/**
 * The campaign editor (a full page): name, message per language with light and dark pictures and a link, audience
 * with a live count, schedule with quiet hours, festival ideas, preview, test send, save draft and send or schedule.
 * The browser warns before closing the tab with unsaved changes; `onDirtyChange` lets the product's router ask too.
 */
export function CampaignEditor({ id = null, onCreated, onDirtyChange, ...navigation }: CampaignEditorProps) {
  const { settings, names, client, confirm } = usePushCampaigns();
  const labels = settings.labels;
  const configResource = usePushConfig();
  const config = configResource.data ?? null;

  const [campaignId, setCampaignId] = useState<string | null>(id || null);
  // A campaign created here is not loaded again when the product passes its new id back in.
  const createdHere = useRef(false);
  const loadId = id && !createdHere.current ? id : null;
  const campaignResource = useCampaign(loadId);

  const [draft, setDraft] = useState<EditorDraft | null>(null);
  const [status, setStatus] = useState<Campaign['status']>('draft');
  const [info, setInfo] = useState<Pick<Campaign, 'createdBy' | 'scheduledBy' | 'notBeforeUtc'> | null>(null);
  const [savedFingerprint, setSavedFingerprint] = useState<string | null>(null);
  const [activeLanguage, setActiveLanguage] = useState('');
  const [linkChoice, setLinkChoice] = useState('');
  const [audienceCount, setAudienceCount] = useState<AudienceCount | null>(null);
  const [busy, setBusy] = useState<Busy>(null);
  const [problems, setProblems] = useState<DraftProblem[]>([]);
  const [serverMessages, setServerMessages] = useState<string[]>([]);
  const [notice, setNotice] = useState<Notice>(null);
  const [now, setNow] = useState(() => new Date());
  const [languagePick, setLanguagePick] = useState('');

  const readOnly = status !== 'draft' && status !== 'scheduled';
  const loadError = configResource.status === 'error' || (!!loadId && campaignResource.status === 'error' && !draft);
  const timeZone = config?.timeZone ?? 'UTC';
  const today = utcToZoned(now, timeZone).date;

  // Build the draft once the configuration (and the campaign, when editing) has loaded.
  const built = useRef(false);
  useEffect(() => {
    if (built.current || !config) return;
    let next: EditorDraft;
    if (loadId) {
      const campaign = campaignResource.data;
      if (!campaign) return;
      next = draftFromCampaign(campaign, config);
      setCampaignId(campaign.id);
      setStatus(campaign.status);
      setInfo(campaign);
    } else {
      next = emptyDraft(config);
    }
    built.current = true;
    setDraft(next);
    setSavedFingerprint(draftFingerprint(next, config));
    setActiveLanguage(config.defaultLanguage);
    setLinkChoice(next.link === null ? '' : isConfiguredLink(next.link, config) ? next.link : WEB_LINK);
  }, [config, loadId, campaignResource.data]);

  const dirty = !!draft && !!config && !readOnly && draftFingerprint(draft, config) !== savedFingerprint;
  const dirtyRef = useRef(onDirtyChange);
  dirtyRef.current = onDirtyChange;
  useEffect(() => {
    dirtyRef.current?.(dirty);
  }, [dirty]);
  useEffect(() => {
    if (!dirty) return;
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [dirty]);

  // Festival ideas: this year, and next year near the year end.
  const years = useMemo(
    () => (config && config.festivals !== false ? festivalYears(today, settings.festivalDaysAhead) : []),
    [config, today, settings.festivalDaysAhead],
  );
  const festivalsResource = useFestivals(years);
  const festivals = useMemo(
    () => upcomingFestivals(festivalsResource.data ?? [], today, settings.festivalDaysAhead),
    [festivalsResource.data, today, settings.festivalDaysAhead],
  );
  const chosenFestival: Festival | null = draft?.festival
    ? (festivals.find((festival) => festival.key === draft.festival) ?? {
        key: draft.festival,
        name: draft.festival,
        date: '',
        states: [],
        dateConfirmed: true,
      })
    : null;

  // ---- Editing -------------------------------------------------------------------------------------------------

  const patch = (change: Partial<EditorDraft>) => setDraft((current) => (current ? { ...current, ...change } : current));

  const setContent = (change: Partial<ContentDraft>, language = activeLanguage) =>
    setDraft((current) => {
      if (!current) return current;
      const row = current.content[language] ?? emptyContent();
      return { ...current, content: { ...current.content, [language]: { ...row, ...change } } };
    });

  const setPicture = (theme: PushImageTheme, picture: PushPicture | null) =>
    setContent(
      theme === 'light'
        ? { imageKey: picture?.key ?? null, imageUrl: picture?.url ?? null }
        : { imageKeyDark: picture?.key ?? null, imageUrlDark: picture?.url ?? null },
    );

  const doAddLanguage = () => {
    if (!draft || !config || !languagePick) return;
    setDraft(addLanguage(draft, languagePick, config));
    setActiveLanguage(languagePick);
    setLanguagePick('');
  };

  const removeActiveLanguage = async () => {
    if (!draft || !config || activeLanguage === config.defaultLanguage) return;
    const code = activeLanguage;
    const name = names.languageName(code);
    if (hasContent(draft.content[code])) {
      const ok = await confirm({
        title: settings.text('languageRemoveTitle', { language: name }),
        message: settings.text('languageRemoveMessage', { language: name }),
        confirmLabel: labels.languageRemoveConfirm,
        cancelLabel: labels.cancel,
        tone: 'danger',
      });
      if (!ok) return;
    }
    setDraft((current) => (current ? removeLanguage(current, code, config) : current));
    setActiveLanguage(config.defaultLanguage);
  };

  const chooseLink = (choice: string) => {
    setLinkChoice(choice);
    patch({ link: choice === '' ? null : choice === WEB_LINK ? '' : choice });
  };

  const setScheduleMode = (mode: 'now' | 'later') => {
    const moment = new Date();
    setNow(moment);
    setDraft((current) =>
      current
        ? {
            ...current,
            scheduleMode: mode,
            scheduleDate:
              mode === 'later' && !current.scheduleDate ? utcToZoned(moment, timeZone).date : current.scheduleDate,
          }
        : current,
    );
  };

  const useFestival = (festival: Festival) => {
    if (!draft || !config) return;
    setDraft(
      applyFestival(draft, festival, config, settings.festivalStatesDimension, (item) =>
        settings.text('festivalNameTemplate', { name: item.name, year: item.date.slice(0, 4) }),
      ),
    );
  };

  // ---- Saving --------------------------------------------------------------------------------------------------

  /** Client checks; shows the problems and returns false when there are any. */
  const check = (intent: 'draft' | 'send'): boolean => {
    if (!draft || !config) return false;
    const moment = new Date();
    setNow(moment);
    setNotice(null);
    setServerMessages([]);
    const found = validateDraft(draft, config, intent, moment);
    setProblems(found);
    return found.length === 0;
  };

  const showServerError = (error: unknown) => {
    if (isConflict(error)) {
      setNotice({ tone: 'danger', text: labels.saveConflict });
      setStatus('sending');
      return;
    }
    const messages = problemMessages(error);
    setServerMessages(messages);
    setNotice({ tone: 'danger', text: settings.text('saveFailed', { detail: messages.length ? '' : labels.actionFailed }).trim() });
  };

  /** Creates or updates the campaign when needed. The id, or null (with messages shown) when the server refused. */
  const persist = async (): Promise<string | null> => {
    const fingerprint = draftFingerprint(draft!, config!);
    if (campaignId && fingerprint === savedFingerprint) return campaignId;
    try {
      const body = toCampaignRequest(draft!, config!);
      const saved = campaignId ? await client.updateCampaign(campaignId, body) : await client.createCampaign(body);
      setSavedFingerprint(fingerprint);
      const savedId = saved?.id ?? campaignId;
      if (!campaignId && saved?.id) {
        createdHere.current = true;
        setCampaignId(saved.id);
        onCreated?.(saved.id);
      }
      if (saved?.status) setStatus(saved.status);
      return savedId;
    } catch (error) {
      showServerError(error);
      return null;
    }
  };

  const saveDraft = async () => {
    if (!check('draft')) return;
    setBusy('save');
    try {
      if (await persist()) setNotice({ tone: 'success', text: labels.saved });
    } finally {
      setBusy(null);
    }
  };

  /**
   * Schedules; when the server says the audience is large enough to need confirming (409 with `confirmationNeeded`),
   * asks with the server's own numbers and sends again with `confirm: true`. Null when the person said no.
   */
  const scheduleWithConfirmation = async (savedId: string, schedule: ScheduleRequest): Promise<Campaign | null> => {
    try {
      return await client.scheduleCampaign(savedId, schedule);
    } catch (error) {
      const needed = confirmationNeeded(error);
      if (!needed) throw error;
      const confirmed = await confirm({
        title: settings.text('confirmLargeTitle', { people: settings.number(needed.people) }),
        message: settings.text('confirmLargeMessage', {
          people: settings.number(needed.people),
          devices: settings.number(needed.devices),
          when: schedule.sendAtUtc ? settings.dateTime(schedule.sendAtUtc, timeZone) : labels.confirmLargeNow,
        }),
        confirmLabel: labels.confirmLargeSubmit,
        cancelLabel: labels.cancel,
        tone: 'danger',
      });
      if (!confirmed) return null;
      return client.scheduleCampaign(savedId, { ...schedule, confirm: true });
    }
  };

  const send = async () => {
    if (!draft || !config || !check('send')) return;
    const schedule = toScheduleRequest(draft, config)!;
    const people = audienceCount?.people ?? null;
    const threshold = settings.options.largeAudience ?? config.confirmAudienceAbove ?? settings.largeAudience;
    const large = people !== null && people > threshold;
    // Above the threshold the server answers 409 with its own fresh numbers and that is the one dialog asked;
    // asking here as well would mean two dialogs with possibly different counts.
    const confirmed =
      large ||
      (await confirm(
        schedule.sendAtUtc
          ? {
              title: labels.scheduleTitle,
              message: `${settings.text('scheduleMessage', { when: settings.dateTime(schedule.sendAtUtc, timeZone) })} ${settings.text(
                'scheduleAudience',
                { people: settings.number(people) },
              )}`,
              confirmLabel: labels.scheduleSubmit,
              cancelLabel: labels.cancel,
            }
          : {
              title: labels.sendNowTitle,
              message: settings.text('sendNowMessage', { people: settings.number(people) }),
              confirmLabel: labels.sendNowConfirm,
              cancelLabel: labels.cancel,
            },
      ));
    if (!confirmed) return;
    setBusy('send');
    try {
      const savedId = await persist();
      if (!savedId) return;
      const campaign = await scheduleWithConfirmation(savedId, schedule);
      if (!campaign) return;
      setStatus(campaign.status ?? 'scheduled');
      setSavedFingerprint(draftFingerprint(draft, config));
      dirtyRef.current?.(false);
      navigation.onNavigate({ page: 'list' }, { notice: schedule.sendAtUtc ? labels.scheduled : labels.sendingQueued });
    } catch (error) {
      showServerError(error);
    } finally {
      setBusy(null);
    }
  };

  const testSend = async () => {
    if (!check('draft')) return;
    setBusy('test');
    try {
      const savedId = await persist();
      if (!savedId) return;
      const result = await client.testSend(savedId);
      setNotice(
        result.devices === 0
          ? { tone: 'danger', text: result.error || labels.testNoDevices }
          : {
              tone: result.failed ? 'danger' : 'success',
              text: settings.text('testSent', { sent: result.sent, devices: result.devices }),
            },
      );
    } catch (error) {
      const messages = problemMessages(error);
      setNotice({ tone: 'danger', text: messages.length ? messages.join(' ') : labels.testFailed });
    } finally {
      setBusy(null);
    }
  };

  const problemText = (problem: DraftProblem): string => {
    const language = 'language' in problem ? names.languageName(problem.language) : '';
    switch (problem.code) {
      case 'nameRequired':
        return labels.nameRequired;
      case 'defaultLanguageRequired':
        return settings.text('defaultLanguageRequired', { language });
      case 'titleRequired':
        return settings.text('titleRequired', { language });
      case 'bodyRequired':
        return settings.text('bodyRequired', { language });
      case 'titleTooLong':
        return settings.text('titleTooLong', { language, used: problem.used, max: problem.max });
      case 'bodyTooLong':
        return settings.text('bodyTooLong', { language, used: problem.used, max: problem.max });
      case 'linkUrlInvalid':
        return labels.linkUrlInvalid;
      case 'devicesRequired':
        return labels.audienceDevicesRequired;
      case 'conditionIncomplete':
        return settings.text('audienceIncomplete', { label: names.dimensionLabel(problem.key) });
      case 'scheduleRequired':
        return labels.scheduleRequired;
      case 'schedulePast':
        return labels.schedulePast;
    }
  };

  // ---- View ----------------------------------------------------------------------------------------------------

  const header = (
    <header className="hpc-page-header">
      <div>
        <NavLink to={{ page: 'list' }} navigation={navigation} className="hpc-link hpc-back">
          ‹ {labels.back}
        </NavLink>
        <h1>{campaignId || id ? labels.editorEditTitle : labels.editorNewTitle}</h1>
      </div>
      {campaignId && (status === 'sent' || status === 'sending') && (
        <NavLink to={{ page: 'report', id: campaignId }} navigation={navigation} className="hpc-btn">
          {labels.actionResults}
        </NavLink>
      )}
    </header>
  );

  if (loadError) {
    return (
      <div className="hpc hpc-page">
        {header}
        <div className="hpc-note hpc-note--danger" role="alert">
          {labels.loadFailed}{' '}
          <button
            type="button"
            className="hpc-link"
            onClick={() => {
              configResource.reload();
              campaignResource.reload();
            }}
          >
            {labels.retry}
          </button>
        </div>
      </div>
    );
  }
  if (!draft || !config) {
    return (
      <div className="hpc hpc-page">
        {header}
        <p className="hpc-hint" role="status">
          {labels.loading}
        </p>
      </div>
    );
  }

  const isDefaultActive = activeLanguage === config.defaultLanguage;
  const activeDirection = names.languageDirection(activeLanguage);
  const content = draft.content[activeLanguage] ?? emptyContent();
  const languageTabs: TabOption[] = draft.languages.map((code) => ({
    value: code,
    label:
      code === config.defaultLanguage
        ? settings.text('contentDefaultLanguage', { language: names.languageName(code) })
        : names.languageName(code),
    lang: code,
    dir: names.languageDirection(code),
  }));
  const addable = addableLanguages(draft, config);

  // Preview: the active language; a language without its own picture shows the default language's (and says so).
  const fallback = draft.content[config.defaultLanguage];
  const ownPicture = !!content.imageUrl || !!content.imageUrlDark;
  const borrowed = !ownPicture && !isDefaultActive && !!(fallback?.imageUrl || fallback?.imageUrlDark);
  const pictures = ownPicture ? content : (fallback ?? content);
  const imageNote = borrowed
    ? settings.text('previewDefaultImage', {
        language: names.languageName(activeLanguage),
        defaultLanguage: names.languageName(config.defaultLanguage),
      })
    : null;

  const linkOption = draft.link ? config.links.find((item) => item.key === draft.link) : undefined;
  const linkOpens = draft.link ? (linkOption ? settings.linkTarget(linkOption) : draft.link) : null;

  const quietDelay = quietHoursDelay(draft, config, now);
  const quietFrom = displayClockTime(config.quietHours?.from ?? '', settings.options.locale);
  const quietTo = displayClockTime(config.quietHours?.to ?? '', settings.options.locale);
  const hasQuietHours = !!config.quietHours?.from && !!config.quietHours?.to && config.quietHours.from !== config.quietHours.to;
  const tokensHint = settings.tokens.length
    ? settings.text('tokensHint', { tokens: settings.tokens.map((item) => `{${item.token}}`).join(', ') })
    : null;
  const problemTexts = problems.map(problemText);
  const counter = (text: string, max: number) => settings.text('counter', { used: textLength(text), max });
  const isOver = (text: string, max: number) => textLength(text) > max;
  const festivalDate = (festival: Festival) => (festival.date ? settings.calendarDate(festival.date) : '');
  const multiLanguage = languageTabs.length > 1;

  return (
    <div className="hpc hpc-page">
      {header}

      {readOnly && (
        <p className="hpc-note hpc-note--warning">
          {settings.text('editorReadOnly', { status: names.statusName(status).toLowerCase() })}
        </p>
      )}
      {status === 'scheduled' && info?.notBeforeUtc && (
        <p className="hpc-note" data-testid="held-until">
          {settings.text('heldUntil', { when: settings.dateTime(info.notBeforeUtc, timeZone) })}
        </p>
      )}
      {(info?.createdBy || info?.scheduledBy) && (
        <p className="hpc-hint hpc-made-by" data-testid="made-by">
          {info.createdBy && settings.text('createdBy', { name: info.createdBy })}
          {info.createdBy && info.scheduledBy && status !== 'draft' && ' '}
          {info.scheduledBy && status !== 'draft' && settings.text('scheduledBy', { name: info.scheduledBy })}
        </p>
      )}

      <div className="hpc-editor">
        <fieldset className="hpc-editor__form" disabled={readOnly || busy !== null}>
          {/* Name */}
          <section className="hpc-card" aria-labelledby="hpc-sec-name">
            <h2 id="hpc-sec-name">{labels.sectionName}</h2>
            <div className="hpc-field">
              <label className="hpc-label" htmlFor="hpc-name">
                {labels.nameLabel}
              </label>
              <input
                id="hpc-name"
                className="hpc-input"
                type="text"
                autoComplete="off"
                maxLength={200}
                placeholder={labels.namePlaceholder}
                value={draft.name}
                onChange={(event) => patch({ name: event.target.value })}
                aria-describedby="hpc-name-hint"
              />
              <span id="hpc-name-hint" className="hpc-hint">
                {labels.nameHint}
              </span>
            </div>
          </section>

          {/* Festival ideas */}
          {((festivals.length > 0 && !readOnly) || chosenFestival) && (
            <section className="hpc-card" aria-labelledby="hpc-sec-festivals">
              <h2 id="hpc-sec-festivals">{labels.sectionFestivals}</h2>
              {chosenFestival && (
                <p className="hpc-editor__chosen">
                  <span className="hpc-badge hpc-badge--scheduled">
                    {settings.text('festivalChosen', { name: chosenFestival.name })}
                  </span>
                  {!readOnly && (
                    <button type="button" className="hpc-link" onClick={() => patch({ festival: null })}>
                      {labels.festivalClear}
                    </button>
                  )}
                </p>
              )}
              {!readOnly && festivals.length > 0 && (
                <>
                  <p className="hpc-hint">{labels.festivalsHint}</p>
                  <ul className="hpc-editor__festivals">
                    {festivals.map((festival) => (
                      <li key={festival.key + festival.date}>
                        <span className="hpc-editor__festival-name">{festival.name}</span>
                        <span className="hpc-hint">
                          {festivalDate(festival)}
                          {!festival.dateConfirmed && ` (${labels.festivalDateNotConfirmed})`}
                        </span>
                        <button
                          type="button"
                          className="hpc-btn hpc-btn--sm"
                          aria-label={settings.text('festivalUseLabel', { name: festival.name, date: festivalDate(festival) })}
                          onClick={() => useFestival(festival)}
                        >
                          {labels.festivalUse}
                        </button>
                      </li>
                    ))}
                  </ul>
                </>
              )}
            </section>
          )}

          {/* Message */}
          <section className="hpc-card" aria-labelledby="hpc-sec-content">
            <h2 id="hpc-sec-content">{labels.sectionContent}</h2>
            {config.languages.length > 1 && (
              <p className="hpc-hint">
                {settings.text('contentHint', { language: names.languageName(config.defaultLanguage) })}
              </p>
            )}
            {multiLanguage && (
              <Tabs
                options={languageTabs}
                value={activeLanguage}
                onChange={setActiveLanguage}
                label={labels.contentLanguages}
                idPrefix="hpc-lang"
                panelId="hpc-lang-panel"
              />
            )}
            {addable.length > 0 && !readOnly && (
              <div className="hpc-editor__add-language">
                <label className="hpc-label" htmlFor="hpc-add-language">
                  {labels.languageAddLabel}
                </label>
                <div className="hpc-editor__add-row" data-no-dirty="">
                  <select
                    id="hpc-add-language"
                    className="hpc-select"
                    value={languagePick}
                    onChange={(event) => setLanguagePick(event.target.value)}
                  >
                    <option value="">{labels.languageChoose}</option>
                    {addable.map((language) => (
                      <option key={language.code} value={language.code} lang={language.code} dir={names.languageDirection(language.code)}>
                        {language.name}
                      </option>
                    ))}
                  </select>
                  <button type="button" className="hpc-btn" onClick={doAddLanguage}>
                    {labels.languageAdd}
                  </button>
                </div>
              </div>
            )}
            <div
              id="hpc-lang-panel"
              className="hpc-editor__content"
              role={multiLanguage ? 'tabpanel' : undefined}
              aria-labelledby={multiLanguage ? `hpc-lang-${activeLanguage}` : undefined}
            >
              {!isDefaultActive && !readOnly && (
                <button
                  type="button"
                  className="hpc-btn hpc-btn--sm hpc-btn--ghost hpc-editor__remove-language"
                  onClick={() => void removeActiveLanguage()}
                >
                  {settings.text('languageRemove', { language: names.languageName(activeLanguage) })}
                </button>
              )}
              <div className="hpc-field">
                <div className="hpc-label-row">
                  <label className="hpc-label" htmlFor="hpc-title">
                    {labels.titleLabel}
                  </label>
                  <span
                    className={`hpc-hint${isOver(content.title, config.text.titleMax) ? ' hpc-over' : ''}`}
                    id="hpc-title-count"
                    aria-live="polite"
                  >
                    {counter(content.title, config.text.titleMax)}
                  </span>
                </div>
                <input
                  id="hpc-title"
                  className="hpc-input"
                  type="text"
                  autoComplete="off"
                  lang={activeLanguage}
                  dir={activeDirection}
                  value={content.title}
                  aria-invalid={isOver(content.title, config.text.titleMax) || undefined}
                  aria-describedby="hpc-title-count"
                  onChange={(event) => setContent({ title: event.target.value })}
                />
              </div>
              <div className="hpc-field">
                <div className="hpc-label-row">
                  <label className="hpc-label" htmlFor="hpc-body">
                    {labels.bodyLabel}
                  </label>
                  <span
                    className={`hpc-hint${isOver(content.body, config.text.bodyMax) ? ' hpc-over' : ''}`}
                    id="hpc-body-count"
                    aria-live="polite"
                  >
                    {counter(content.body, config.text.bodyMax)}
                  </span>
                </div>
                <textarea
                  id="hpc-body"
                  className="hpc-input"
                  rows={4}
                  lang={activeLanguage}
                  dir={activeDirection}
                  value={content.body}
                  aria-invalid={isOver(content.body, config.text.bodyMax) || undefined}
                  aria-describedby="hpc-body-count"
                  onChange={(event) => setContent({ body: event.target.value })}
                />
                {tokensHint && (
                  <span className="hpc-hint" data-testid="tokens-hint">
                    {tokensHint}
                  </span>
                )}
              </div>
              <ImagePicker
                key={activeLanguage}
                imageUrl={content.imageUrl}
                imageUrlDark={content.imageUrlDark}
                limits={config.image}
                disabled={readOnly}
                alt={settings.text('imagePreviewAlt', { language: names.languageName(activeLanguage) })}
                onChange={setPicture}
              />
            </div>

            <div className="hpc-field">
              <label className="hpc-label" htmlFor="hpc-link">
                {labels.linkLabel}
              </label>
              <select id="hpc-link" className="hpc-select" value={linkChoice} onChange={(event) => chooseLink(event.target.value)}>
                <option value="">{labels.linkNone}</option>
                {config.links.map((link) => (
                  <option key={link.key} value={link.key}>
                    {link.label}
                  </option>
                ))}
                <option value={WEB_LINK}>{labels.linkWeb}</option>
              </select>
              {linkChoice === WEB_LINK && (
                <>
                  <label className="hpc-label" htmlFor="hpc-link-url">
                    {labels.linkUrlLabel}
                  </label>
                  <input
                    id="hpc-link-url"
                    className="hpc-input"
                    type="url"
                    inputMode="url"
                    autoComplete="off"
                    placeholder={labels.linkUrlPlaceholder}
                    value={draft.link ?? ''}
                    onChange={(event) => patch({ link: event.target.value.trim() })}
                  />
                </>
              )}
              {linkOpens && <span className="hpc-hint">{settings.text('linkOpens', { target: linkOpens })}</span>}
            </div>
          </section>

          {/* Audience */}
          <section className="hpc-card" aria-labelledby="hpc-sec-audience">
            <h2 id="hpc-sec-audience">{labels.sectionAudience}</h2>
            <AudienceBuilder
              config={config}
              devices={draft.devices}
              onDevicesChange={(devices) => patch({ devices })}
              conditions={draft.conditions}
              onConditionsChange={(conditions) => patch({ conditions })}
              disabled={readOnly}
              onCounted={setAudienceCount}
            />
          </section>

          {/* Schedule */}
          <section className="hpc-card" aria-labelledby="hpc-sec-schedule">
            <h2 id="hpc-sec-schedule">{labels.sectionSchedule}</h2>
            <div className="hpc-editor__choices" role="radiogroup" aria-labelledby="hpc-sec-schedule">
              <label className="hpc-check">
                <input
                  type="radio"
                  name="hpc-schedule"
                  value="now"
                  checked={draft.scheduleMode === 'now'}
                  onChange={() => setScheduleMode('now')}
                />
                <span>{labels.scheduleNow}</span>
              </label>
              <label className="hpc-check">
                <input
                  type="radio"
                  name="hpc-schedule"
                  value="later"
                  checked={draft.scheduleMode === 'later'}
                  onChange={() => setScheduleMode('later')}
                />
                <span>{labels.scheduleLater}</span>
              </label>
            </div>
            {draft.scheduleMode === 'later' && (
              <>
                <div className="hpc-editor__when">
                  <div className="hpc-field">
                    <label className="hpc-label" htmlFor="hpc-date">
                      {labels.scheduleDate}
                    </label>
                    <input
                      id="hpc-date"
                      className="hpc-input"
                      type="date"
                      min={today}
                      value={draft.scheduleDate}
                      onChange={(event) => patch({ scheduleDate: event.target.value })}
                    />
                  </div>
                  <div className="hpc-field">
                    <label className="hpc-label" htmlFor="hpc-time">
                      {labels.scheduleTime}
                    </label>
                    <input
                      id="hpc-time"
                      className="hpc-input"
                      type="time"
                      step={300}
                      value={draft.scheduleTime}
                      onChange={(event) => patch({ scheduleTime: event.target.value })}
                    />
                  </div>
                </div>
                <p className="hpc-hint">{settings.text('scheduleTimeZone', { timeZone })}</p>
              </>
            )}
            {quietDelay === 'now' && (
              <p className="hpc-note hpc-note--warning" role="status">
                {settings.text('quietHoursNow', { to: quietTo })}
              </p>
            )}
            {quietDelay === 'picked' && (
              <p className="hpc-note hpc-note--warning" role="status">
                {settings.text('quietHoursPicked', { to: quietTo })}
              </p>
            )}
            <ul className="hpc-editor__rules hpc-hint">
              {hasQuietHours && <li>{settings.text('quietHoursRule', { from: quietFrom, to: quietTo })}</li>}
              <li>{settings.text('weeklyCapRule', { cap: config.weeklyCap })}</li>
            </ul>
          </section>
        </fieldset>

        <aside className="hpc-editor__side">
          <section className="hpc-card" aria-labelledby="hpc-sec-preview">
            <h2 id="hpc-sec-preview">{labels.sectionPreview}</h2>
            {multiLanguage && <p className="hpc-hint">{names.languageName(activeLanguage)}</p>}
            <PushPreview
              title={content.title}
              body={content.body}
              imageUrl={pictures.imageUrl ?? null}
              imageUrlDark={pictures.imageUrlDark ?? null}
              imageNote={imageNote}
              dir={activeDirection}
              lang={activeLanguage}
              devices={draft.devices.length ? draft.devices : config.devices}
            />
          </section>

          {!readOnly && (
            <section className="hpc-card hpc-editor__actions" aria-label={labels.save}>
              {(problemTexts.length > 0 || serverMessages.length > 0) && (
                <div className="hpc-note hpc-note--danger" role="alert">
                  <p>{labels.fixProblems}</p>
                  <ul>
                    {problemTexts.map((text, index) => (
                      <li key={`p${index}`}>{text}</li>
                    ))}
                    {serverMessages.map((text, index) => (
                      <li key={`s${index}`}>{text}</li>
                    ))}
                  </ul>
                </div>
              )}
              <div className="hpc-status" role="status" aria-live="polite">
                {notice && <p className={`hpc-note hpc-note--${notice.tone}`}>{notice.text}</p>}
              </div>
              <button
                type="button"
                className="hpc-btn hpc-btn--primary"
                disabled={busy !== null}
                aria-busy={busy === 'send' || undefined}
                onClick={() => void send()}
              >
                {busy === 'send' ? labels.saving : draft.scheduleMode === 'now' ? labels.sendSubmit : labels.scheduleSubmit}
              </button>
              <button
                type="button"
                className="hpc-btn"
                disabled={busy !== null}
                aria-busy={busy === 'save' || undefined}
                onClick={() => void saveDraft()}
              >
                {busy === 'save' ? labels.saving : labels.saveDraft}
              </button>
              <button
                type="button"
                className="hpc-btn hpc-btn--ghost"
                disabled={busy !== null}
                aria-busy={busy === 'test' || undefined}
                onClick={() => void testSend()}
              >
                {busy === 'test' ? labels.testSending : labels.testSend}
              </button>
              <p className="hpc-hint">{labels.testNote}</p>
            </section>
          )}
        </aside>
      </div>
    </div>
  );
}
