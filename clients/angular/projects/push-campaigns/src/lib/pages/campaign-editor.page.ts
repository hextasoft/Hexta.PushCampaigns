import { Location } from '@angular/common';
import { httpResource } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  HostListener,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { PushCampaignsApi } from '../api';
import { AudienceBuilderComponent } from '../components/audience-builder.component';
import { ImagePickerComponent } from '../components/image-picker.component';
import { PushPreviewComponent } from '../components/push-preview.component';
import { PushConfigStore } from '../config-store';
import { ConditionDraft } from '../logic/audience';
import {
  ContentDraft,
  DraftProblem,
  addLanguage,
  addableLanguages,
  hasContent,
  removeLanguage,
  EditorDraft,
  draftFingerprint,
  draftFromCampaign,
  emptyContent,
  emptyDraft,
  isConfiguredLink,
  quietHoursDelay,
  textLength,
  toCampaignRequest,
  toScheduleRequest,
  validateDraft,
} from '../logic/editor-model';
import { applyFestival, festivalYears, upcomingFestivals } from '../logic/festivals';
import { displayClockTime, utcToZoned } from '../logic/time-zone';
import { AudienceCount, Campaign, Festival, PushDeviceKind, ScheduleRequest } from '../models';
import { PushCampaignsSettings } from '../options';
import { HasUnsavedChanges } from '../unsaved-changes';
import { PushConfirmService } from '../ui/confirm';
import { confirmationNeeded, isConflict, problemMessages } from '../ui/problem';
import { HPC_BASE_STYLES } from '../ui/styles';
import { HpcTabOption, HpcTabsComponent } from '../ui/tabs';
import { EDITOR_STYLES } from './campaign-editor.styles';

const WEB_LINK = '__web__';

/**
 * The campaign editor (full page): name, message per language with picture and link, audience with a live count,
 * schedule with quiet hours, festival ideas, preview, test send, save draft and schedule.
 *
 * Route: `new` or `:id` (the library's routes). Implements {@link HasUnsavedChanges} for the leave-page guard.
 */
@Component({
  selector: 'hpc-campaign-editor-page',
  imports: [RouterLink, AudienceBuilderComponent, ImagePickerComponent, PushPreviewComponent, HpcTabsComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './campaign-editor.page.html',
  styles: [HPC_BASE_STYLES, EDITOR_STYLES],
})
export class CampaignEditorPage implements HasUnsavedChanges {
  protected readonly settings = inject(PushCampaignsSettings);
  protected readonly store = inject(PushConfigStore);
  private readonly api = inject(PushCampaignsApi);
  private readonly confirm = inject(PushConfirmService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly location = inject(Location);

  /** From the route (`:id`); absent for a new campaign. Bound by `withComponentInputBinding()` or read from the route. */
  readonly id = input<string | undefined>(undefined);

  protected readonly labels = this.settings.labels;
  protected readonly webLink = WEB_LINK;

  /** The campaign's id once it exists (a new one gets it on the first save). */
  protected readonly campaignId = signal<string | null>(null);
  protected readonly routeId = computed(() => this.id() ?? this.route.snapshot.paramMap.get('id') ?? null);

  private readonly campaignResource = httpResource<Campaign>(() => {
    const id = this.routeId();
    return id ? this.api.read(this.api.campaignUrl(id)) : undefined;
  });

  protected readonly config = this.store.config;
  protected readonly draft = signal<EditorDraft | null>(null);
  protected readonly status = signal<Campaign['status']>('draft');
  /** Who made and scheduled the campaign, and when quiet hours hold it (from the server). */
  protected readonly info = signal<Pick<Campaign, 'createdBy' | 'scheduledBy' | 'notBeforeUtc' | 'targeted'> | null>(null);
  private readonly savedFingerprint = signal<string | null>(null);

  protected readonly loadError = computed(
    () => this.store.resource.status() === 'error' || this.campaignResource.status() === 'error',
  );
  protected readonly readOnly = computed(() => this.status() !== 'draft' && this.status() !== 'scheduled');

  protected readonly activeLanguage = signal<string>('');
  protected readonly linkChoice = signal<string>('');
  protected readonly audienceCount = signal<AudienceCount | null>(null);

  protected readonly busy = signal<'save' | 'send' | 'test' | null>(null);
  protected readonly problems = signal<DraftProblem[]>([]);
  protected readonly serverMessages = signal<string[]>([]);
  protected readonly notice = signal<{ tone: 'success' | 'danger' | 'default'; text: string } | null>(null);

  private readonly now = signal(new Date());
  protected readonly today = computed(() => utcToZoned(this.now(), this.store.timeZone()).date);

  private readonly years = computed(() => festivalYears(this.today(), this.settings.festivalDaysAhead));
  private readonly festivalsThisYear = httpResource<Festival[]>(() =>
    this.config() ? this.api.read(this.api.festivalsUrl(this.years()[0]!)) : undefined,
  );
  private readonly festivalsNextYear = httpResource<Festival[]>(() => {
    const next = this.years()[1];
    return this.config() && next ? this.api.read(this.api.festivalsUrl(next)) : undefined;
  });
  protected readonly festivals = computed(() =>
    upcomingFestivals(
      [
        ...(this.festivalsThisYear.hasValue() ? (this.festivalsThisYear.value() ?? []) : []),
        ...(this.festivalsNextYear.hasValue() ? (this.festivalsNextYear.value() ?? []) : []),
      ],
      this.today(),
      this.settings.festivalDaysAhead,
    ),
  );
  protected readonly chosenFestival = computed(() => {
    const key = this.draft()?.festival;
    if (!key) return null;
    return this.festivals().find((festival) => festival.key === key) ?? { key, name: key, date: '', states: [], dateConfirmed: true };
  });

  /** One tab per language in the campaign, default first. */
  protected readonly languageTabs = computed<HpcTabOption[]>(() => {
    const config = this.config();
    const draft = this.draft();
    if (!config || !draft) return [];
    return draft.languages.map((code) => ({
      value: code,
      label:
        code === config.defaultLanguage
          ? this.settings.text('contentDefaultLanguage', { language: this.store.languageName(code) })
          : this.store.languageName(code),
    }));
  });
  protected readonly addable = computed(() => {
    const config = this.config();
    const draft = this.draft();
    return config && draft ? addableLanguages(draft, config) : [];
  });
  protected readonly isDefaultActive = computed(() => this.activeLanguage() === this.config()?.defaultLanguage);
  protected readonly activeDirection = computed(() => this.store.languageDirection(this.activeLanguage()));

  protected readonly activeContent = computed<ContentDraft>(
    () => this.draft()?.content[this.activeLanguage()] ?? emptyContent(),
  );
  /** Preview: the active language; a language without its own picture shows the default language's (and says so). */
  protected readonly previewContent = computed<
    Pick<ContentDraft, 'title' | 'body' | 'imageUrl' | 'imageUrlDark'> & { imageNote: string | null }
  >(() => {
    const active = this.activeContent();
    const config = this.config();
    const fallback = config ? this.draft()?.content[config.defaultLanguage] : undefined;
    const ownPicture = !!active.imageUrl || !!active.imageUrlDark;
    const borrowed = !ownPicture && !this.isDefaultActive() && !!(fallback?.imageUrl || fallback?.imageUrlDark);
    const pictures = ownPicture ? active : (fallback ?? active);
    return {
      title: active.title,
      body: active.body,
      imageUrl: pictures.imageUrl ?? null,
      imageUrlDark: pictures.imageUrlDark ?? null,
      imageNote: borrowed
        ? this.settings.text('previewDefaultImage', {
            language: this.store.languageName(this.activeLanguage()),
            defaultLanguage: this.store.languageName(config!.defaultLanguage),
          })
        : null,
    };
  });

  protected readonly linkOpens = computed(() => {
    const config = this.config();
    const link = this.draft()?.link;
    if (!config || !link) return null;
    const option = config.links.find((item) => item.key === link);
    if (option) return this.settings.linkTarget(option);
    return link;
  });

  protected readonly quietDelay = computed(() => {
    const draft = this.draft();
    const config = this.config();
    return draft && config ? quietHoursDelay(draft, config, this.now()) : null;
  });
  protected readonly quietFrom = computed(() => displayClockTime(this.config()?.quietHours?.from ?? '', this.settings.options.locale));
  protected readonly quietTo = computed(() => displayClockTime(this.config()?.quietHours?.to ?? '', this.settings.options.locale));
  protected readonly hasQuietHours = computed(() => {
    const quiet = this.config()?.quietHours;
    return !!quiet?.from && !!quiet?.to && quiet.from !== quiet.to;
  });

  protected readonly tokensHint = computed(() => {
    const tokens = this.settings.tokens;
    return tokens.length
      ? this.settings.text('tokensHint', { tokens: tokens.map((item) => '{' + item.token + '}').join(', ') })
      : null;
  });

  protected readonly problemTexts = computed(() => {
    const config = this.config();
    return config ? this.problems().map((problem) => this.problemText(problem)) : [];
  });

  constructor() {
    // Build the draft once the configuration (and the campaign, when editing) has loaded.
    effect(() => {
      const config = this.config();
      if (!config || untracked(this.draft)) return;
      const id = this.routeId();
      let draft: EditorDraft;
      if (id) {
        if (!this.campaignResource.hasValue()) return;
        const campaign = this.campaignResource.value()!;
        draft = draftFromCampaign(campaign, config);
        untracked(() => {
          this.campaignId.set(campaign.id);
          this.status.set(campaign.status);
          this.info.set(campaign);
        });
      } else {
        draft = emptyDraft(config);
      }
      untracked(() => {
        this.draft.set(draft);
        this.savedFingerprint.set(draftFingerprint(draft, config));
        this.activeLanguage.set(config.defaultLanguage);
        this.linkChoice.set(draft.link === null ? '' : isConfiguredLink(draft.link, config) ? draft.link : WEB_LINK);
      });
    });
  }

  hasUnsavedChanges(): boolean {
    const draft = this.draft();
    const config = this.config();
    if (!draft || !config || this.readOnly()) return false;
    return draftFingerprint(draft, config) !== this.savedFingerprint();
  }

  @HostListener('window:beforeunload', ['$event'])
  protected beforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
      event.returnValue = '';
    }
  }

  protected retryLoad(): void {
    this.store.resource.reload();
    this.campaignResource.reload();
  }

  // ---- Editing -------------------------------------------------------------------------------------------------

  private patch(change: Partial<EditorDraft>): void {
    const draft = this.draft();
    if (draft) this.draft.set({ ...draft, ...change });
  }

  protected setName(name: string): void {
    this.patch({ name });
  }

  protected setContent(field: keyof ContentDraft, value: string | null): void {
    const draft = this.draft();
    if (!draft) return;
    const language = this.activeLanguage();
    const current = draft.content[language] ?? emptyContent();
    this.draft.set({ ...draft, content: { ...draft.content, [language]: { ...current, [field]: value } } });
  }

  protected addLanguage(select: HTMLSelectElement): void {
    const draft = this.draft();
    const config = this.config();
    const code = select.value;
    if (!draft || !config || !code) return;
    this.draft.set(addLanguage(draft, code, config));
    this.activeLanguage.set(code);
    select.value = '';
  }

  protected async removeActiveLanguage(): Promise<void> {
    const draft = this.draft();
    const config = this.config();
    const code = this.activeLanguage();
    if (!draft || !config || code === config.defaultLanguage) return;
    const name = this.store.languageName(code);
    if (hasContent(draft.content[code])) {
      const ok = await this.confirm.ask({
        title: this.settings.text('languageRemoveTitle', { language: name }),
        message: this.settings.text('languageRemoveMessage', { language: name }),
        confirmLabel: this.labels.languageRemoveConfirm,
        cancelLabel: this.labels.cancel,
        tone: 'danger',
      });
      if (!ok) return;
    }
    this.draft.set(removeLanguage(this.draft()!, code, config));
    this.activeLanguage.set(config.defaultLanguage);
  }

  protected setLinkChoice(choice: string): void {
    this.linkChoice.set(choice);
    this.patch({ link: choice === '' ? null : choice === WEB_LINK ? '' : choice });
  }

  protected setWebLink(value: string): void {
    this.patch({ link: value.trim() });
  }

  protected setDevices(devices: PushDeviceKind[]): void {
    this.patch({ devices });
  }

  protected setConditions(conditions: ConditionDraft[]): void {
    this.patch({ conditions });
  }

  protected setScheduleMode(mode: 'now' | 'later'): void {
    const draft = this.draft();
    if (!draft) return;
    this.now.set(new Date());
    this.draft.set({
      ...draft,
      scheduleMode: mode,
      scheduleDate: mode === 'later' && !draft.scheduleDate ? this.today() : draft.scheduleDate,
    });
  }

  protected setSchedule(field: 'scheduleDate' | 'scheduleTime', value: string): void {
    this.patch({ [field]: value });
  }

  protected useFestival(festival: Festival): void {
    const draft = this.draft();
    const config = this.config();
    if (!draft || !config) return;
    this.draft.set(
      applyFestival(draft, festival, config, this.settings.festivalStatesDimension, (item) =>
        this.settings.text('festivalNameTemplate', { name: item.name, year: item.date.slice(0, 4) }),
      ),
    );
  }

  protected clearFestival(): void {
    this.patch({ festival: null });
  }

  protected counter(text: string, max: number): string {
    return this.settings.text('counter', { used: textLength(text), max });
  }

  protected isOver(text: string, max: number): boolean {
    return textLength(text) > max;
  }

  protected festivalDate(festival: Festival): string {
    return festival.date ? this.settings.calendarDate(festival.date) : '';
  }

  // ---- Saving --------------------------------------------------------------------------------------------------

  protected async saveDraft(): Promise<void> {
    if (!this.check('draft')) return;
    this.busy.set('save');
    try {
      if (await this.persist()) this.notice.set({ tone: 'success', text: this.labels.saved });
    } finally {
      this.busy.set(null);
    }
  }

  protected async send(): Promise<void> {
    const draft = this.draft();
    const config = this.config();
    if (!draft || !config || !this.check('send')) return;
    const schedule = toScheduleRequest(draft, config)!;
    const people = this.audienceCount()?.people ?? null;
    const threshold = this.settings.options.largeAudience ?? config.confirmAudienceAbove ?? this.settings.largeAudience;
    const large = people !== null && people > threshold;
    // Above the threshold the server answers 409 with its own fresh numbers and that is the one dialog asked
    // (scheduleWithConfirmation); asking here as well would mean two dialogs with possibly different counts.
    const confirmed = large || await this.confirm.ask(
      schedule.sendAtUtc
        ? {
            title: this.labels.scheduleTitle,
            message: `${this.settings.text('scheduleMessage', {
              when: this.settings.dateTime(schedule.sendAtUtc, config.timeZone),
            })} ${this.settings.text('scheduleAudience', { people: this.settings.number(people) })}`,
            tone: large ? 'danger' : 'default',
            confirmLabel: this.labels.scheduleSubmit,
            cancelLabel: this.labels.cancel,
          }
        : {
            title: large
              ? this.settings.text('sendLargeTitle', { people: this.settings.number(people) })
              : this.labels.sendNowTitle,
            message: this.settings.text('sendNowMessage', { people: this.settings.number(people) }),
            confirmLabel: this.labels.sendNowConfirm,
            cancelLabel: this.labels.cancel,
            tone: large ? 'danger' : 'default',
          },
    );
    if (!confirmed) return;
    this.busy.set('send');
    try {
      if (!(await this.persist())) return;
      const campaign = await this.scheduleWithConfirmation(schedule);
      if (!campaign) return;
      this.status.set(campaign?.status ?? 'scheduled');
      this.savedFingerprint.set(draftFingerprint(this.draft()!, config));
      await this.router.navigate(['..'], { relativeTo: this.route, state: { pushCampaignsNotice: schedule.sendAtUtc ? this.labels.scheduled : this.labels.sendingQueued } });
    } catch (error) {
      this.showServerError(error);
    } finally {
      this.busy.set(null);
    }
  }

  /**
   * Schedules; when the server says the audience is large enough to need confirming (409 with
   * `confirmationNeeded`), asks with the server's own numbers and sends again with `confirm: true`. Null when the
   * person said no.
   */
  private async scheduleWithConfirmation(schedule: ScheduleRequest): Promise<Campaign | null> {
    const config = this.config()!;
    try {
      return await firstValueFrom(this.api.schedule(this.campaignId()!, schedule));
    } catch (error) {
      const needed = confirmationNeeded(error);
      if (!needed) throw error;
      const confirmed = await this.confirm.ask({
        title: this.settings.text('confirmLargeTitle', { people: this.settings.number(needed.people) }),
        message: this.settings.text('confirmLargeMessage', {
          people: this.settings.number(needed.people),
          devices: this.settings.number(needed.devices),
          when: schedule.sendAtUtc
            ? this.settings.dateTime(schedule.sendAtUtc, config.timeZone)
            : this.labels.confirmLargeNow,
        }),
        confirmLabel: this.labels.confirmLargeSubmit,
        cancelLabel: this.labels.cancel,
        tone: 'danger',
      });
      if (!confirmed) return null;
      return await firstValueFrom(this.api.schedule(this.campaignId()!, { ...schedule, confirm: true }));
    }
  }

  protected async testSend(): Promise<void> {
    if (!this.check('draft')) return;
    this.busy.set('test');
    try {
      if (!(await this.persist())) return;
      const result = await firstValueFrom(this.api.testSend(this.campaignId()!));
      this.notice.set(
        result.devices === 0
          ? { tone: 'danger', text: result.error || this.labels.testNoDevices }
          : {
              tone: result.failed ? 'danger' : 'success',
              text: this.settings.text('testSent', { sent: result.sent, devices: result.devices }),
            },
      );
    } catch (error) {
      const messages = problemMessages(error);
      this.notice.set({ tone: 'danger', text: messages.length ? messages.join(' ') : this.labels.testFailed });
    } finally {
      this.busy.set(null);
    }
  }

  /** Client checks; shows the problems and returns false when there are any. */
  private check(intent: 'draft' | 'send'): boolean {
    const draft = this.draft();
    const config = this.config();
    if (!draft || !config) return false;
    this.now.set(new Date());
    this.notice.set(null);
    this.serverMessages.set([]);
    const problems = validateDraft(draft, config, intent, this.now());
    this.problems.set(problems);
    return problems.length === 0;
  }

  /** Creates or updates the campaign when needed. False (with messages shown) when the server refused. */
  private async persist(): Promise<boolean> {
    const draft = this.draft()!;
    const config = this.config()!;
    const fingerprint = draftFingerprint(draft, config);
    const id = this.campaignId();
    if (id && fingerprint === this.savedFingerprint()) return true;
    try {
      const body = toCampaignRequest(draft, config);
      const saved = id ? await firstValueFrom(this.api.update(id, body)) : await firstValueFrom(this.api.create(body));
      this.savedFingerprint.set(fingerprint);
      if (!id && saved?.id) {
        this.campaignId.set(saved.id);
        // Show the campaign's own address without reloading the page.
        const url = this.router.serializeUrl(this.router.createUrlTree(['..', saved.id], { relativeTo: this.route }));
        this.location.replaceState(url);
      }
      if (saved?.status) this.status.set(saved.status);
      return true;
    } catch (error) {
      this.showServerError(error);
      return false;
    }
  }

  private showServerError(error: unknown): void {
    if (isConflict(error)) {
      this.notice.set({ tone: 'danger', text: this.labels.saveConflict });
      this.status.set('sending');
      return;
    }
    const messages = problemMessages(error);
    this.serverMessages.set(messages);
    this.notice.set({
      tone: 'danger',
      text: this.settings.text('saveFailed', { detail: messages.length ? '' : this.labels.actionFailed }).trim(),
    });
  }

  private problemText(problem: DraftProblem): string {
    const language = 'language' in problem ? this.store.languageName(problem.language) : '';
    switch (problem.code) {
      case 'nameRequired':
        return this.labels.nameRequired;
      case 'defaultLanguageRequired':
        return this.settings.text('defaultLanguageRequired', { language });
      case 'titleRequired':
        return this.settings.text('titleRequired', { language });
      case 'bodyRequired':
        return this.settings.text('bodyRequired', { language });
      case 'titleTooLong':
        return this.settings.text('titleTooLong', { language, used: problem.used, max: problem.max });
      case 'bodyTooLong':
        return this.settings.text('bodyTooLong', { language, used: problem.used, max: problem.max });
      case 'linkUrlInvalid':
        return this.labels.linkUrlInvalid;
      case 'devicesRequired':
        return this.labels.audienceDevicesRequired;
      case 'conditionIncomplete':
        return this.settings.text('audienceIncomplete', { label: this.store.dimensionLabel(problem.key) });
      case 'scheduleRequired':
        return this.labels.scheduleRequired;
      case 'schedulePast':
        return this.labels.schedulePast;
    }
  }
}
