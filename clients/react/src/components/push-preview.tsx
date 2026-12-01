import { applyTokens, type PushDeviceKind } from '@hexta/push-campaigns-core';
import { useEffect, useId, useMemo, useState } from 'react';
import { usePushSettings } from '../provider';
import { Tabs, type TabOption } from '../ui/tabs';

export type PushPreviewTheme = 'light' | 'dark';

export interface PushPreviewProps {
  title?: string;
  body?: string;
  /** Light-mode picture. */
  imageUrl?: string | null;
  /** Dark-mode picture; falls back to the light one (and the other way round). */
  imageUrlDark?: string | null;
  /** Writing direction of the text. */
  dir?: 'ltr' | 'rtl';
  /** Language tag of the text. */
  lang?: string | null;
  /** Shown under the mock-ups, e.g. that the picture comes from the default language. */
  imageNote?: string | null;
  /** Which previews to offer (the devices the sender reaches). */
  devices?: readonly PushDeviceKind[];
  /** Shown as the app (and in the browser, as the site). Defaults to the `appName` label. */
  appLabel?: string | null;
  /** Phone theme shown at first (uncontrolled), or always with `onThemeChange` (controlled). */
  theme?: PushPreviewTheme;
  onThemeChange?: (theme: PushPreviewTheme) => void;
}

const ALL_DEVICES: PushDeviceKind[] = ['android', 'ios', 'browser'];

/**
 * How the push looks on Android, iPhone and in a browser, in light or dark mode, with `{FirstName}` shown as its
 * sample. A close likeness, not a pixel copy: each system decides the final look, and phones show the picture when the
 * notification is expanded. The mock-ups keep system colours on purpose (they show the phone, not the product).
 */
export function PushPreview({
  title = '',
  body = '',
  imageUrl = null,
  imageUrlDark = null,
  dir = 'ltr',
  lang = null,
  imageNote = null,
  devices = ALL_DEVICES,
  appLabel = null,
  theme: themeProp,
  onThemeChange,
}: PushPreviewProps) {
  const settings = usePushSettings();
  const labels = settings.labels;
  const id = useId().replace(/:/g, '');
  const [ownTheme, setOwnTheme] = useState<PushPreviewTheme>(themeProp ?? 'light');
  const theme = onThemeChange && themeProp ? themeProp : ownTheme;
  const setTheme = (next: PushPreviewTheme) => {
    setOwnTheme(next);
    onThemeChange?.(next);
  };

  const tabs = useMemo<TabOption<PushDeviceKind>[]>(() => {
    const names: Record<PushDeviceKind, string> = {
      android: labels.previewAndroid,
      ios: labels.previewIos,
      browser: labels.previewBrowser,
    };
    return (devices.length ? devices : ALL_DEVICES).map((value) => ({ value, label: names[value] }));
  }, [devices, labels]);
  const [chosen, setChosen] = useState<PushDeviceKind>(tabs[0]?.value ?? 'android');
  // Keep the chosen tab valid when the devices change.
  const device = tabs.some((tab) => tab.value === chosen) ? chosen : (tabs[0]?.value ?? 'android');
  useEffect(() => {
    if (device !== chosen) setChosen(device);
  }, [device, chosen]);

  const appName = appLabel || labels.appName;
  const initial = appName.trim().charAt(0).toUpperCase() || '•';
  const shownTitle = applyTokens(title.trim(), settings.tokens) || labels.previewTitlePlaceholder;
  const shownBody = applyTokens(body.trim(), settings.tokens) || labels.previewBodyPlaceholder;
  const shownImage = theme === 'dark' ? imageUrlDark || imageUrl : imageUrl || imageUrlDark;
  const text = `${title} ${body}`.toLowerCase();
  const usedTokens = settings.tokens.filter((item) => text.includes(`{${item.token.toLowerCase()}}`));
  let site = '';
  try {
    site = globalThis.location?.host ?? '';
  } catch {
    site = '';
  }

  const textBlock = (
    <div className="hpc-preview__text" dir={dir} lang={lang ?? undefined}>
      <strong>{shownTitle}</strong>
      <span>{shownBody}</span>
    </div>
  );

  return (
    <div className="hpc hpc-preview">
      <div className="hpc-preview__bar">
        {tabs.length > 1 && (
          <Tabs options={tabs} value={device} onChange={setChosen} label={labels.sectionPreview} idPrefix={id} panelId={`${id}-panel`} />
        )}
        <div className="hpc-preview__theme" role="group" aria-label={labels.previewTheme}>
          <button type="button" aria-pressed={theme === 'light'} onClick={() => setTheme('light')}>
            {labels.previewLight}
          </button>
          <button type="button" aria-pressed={theme === 'dark'} onClick={() => setTheme('dark')}>
            {labels.previewDark}
          </button>
        </div>
      </div>
      <div
        className={`hpc-preview__stage${theme === 'dark' ? ' hpc-preview__stage--dark' : ''}`}
        id={`${id}-panel`}
        role="tabpanel"
        aria-labelledby={tabs.length > 1 ? `${id}-${device}` : undefined}
        data-theme={theme}
      >
        {device === 'android' && (
          <div className="hpc-preview__card hpc-preview__card--android" data-testid="preview-android">
            <div className="hpc-preview__row">
              <span className="hpc-preview__icon" aria-hidden="true">{initial}</span>
              <span className="hpc-preview__app">{appName}</span>
              <span aria-hidden="true">•</span>
              <span>{labels.previewNow}</span>
            </div>
            {textBlock}
            {shownImage && <img src={shownImage} alt={labels.imageAlt} className="hpc-preview__picture" />}
          </div>
        )}
        {device === 'ios' && (
          <div className="hpc-preview__card hpc-preview__card--ios" data-testid="preview-ios">
            <div className="hpc-preview__row">
              <span className="hpc-preview__icon" aria-hidden="true">{initial}</span>
              <span className="hpc-preview__app">{appName}</span>
              <span className="hpc-preview__time">{labels.previewNow}</span>
            </div>
            <div className="hpc-preview__ios-body">
              {textBlock}
              {shownImage && <img src={shownImage} alt={labels.imageAlt} className="hpc-preview__thumb" />}
            </div>
          </div>
        )}
        {device === 'browser' && (
          <div className="hpc-preview__card hpc-preview__card--browser" data-testid="preview-browser">
            <div className="hpc-preview__row">
              <span className="hpc-preview__icon" aria-hidden="true">{initial}</span>
              <span className="hpc-preview__app">{appName}</span>
              <span className="hpc-preview__site">{site}</span>
            </div>
            {shownImage && <img src={shownImage} alt={labels.imageAlt} className="hpc-preview__picture" />}
            {textBlock}
          </div>
        )}
      </div>
      {imageNote && (
        <p className="hpc-hint hpc-preview__note" data-testid="preview-image-note">
          {imageNote}
        </p>
      )}
      {shownImage && device !== 'browser' && <p className="hpc-hint hpc-preview__note">{labels.previewNote}</p>}
      {usedTokens.map((item) => (
        <p key={item.token} className="hpc-hint hpc-preview__note" data-testid="preview-token">
          {settings.text('previewSample', { token: `{${item.token}}`, sample: item.sample })}
        </p>
      ))}
    </div>
  );
}
