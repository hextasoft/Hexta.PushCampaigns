import { PushLanguage } from '../models';

export type TextDirection = 'ltr' | 'rtl';

/** Languages written right to left, used only when the configuration doesn't say. */
const RTL_LANGUAGES = new Set(['ar', 'fa', 'he', 'ur']);

/**
 * Writing direction of a language: the configured `direction` (`Ltr` / `Rtl`, any case), else from the tag's primary
 * subtag (`ar-EG` → rtl), else left to right.
 */
export function languageDirection(language: Pick<PushLanguage, 'code' | 'direction'> | string | null | undefined): TextDirection {
  if (!language) return 'ltr';
  const code = typeof language === 'string' ? language : language.code;
  const configured = typeof language === 'string' ? null : language.direction?.trim().toLowerCase();
  if (configured === 'rtl' || configured === 'ltr') return configured;
  const primary = (code ?? '').split(/[-_]/)[0]?.toLowerCase() ?? '';
  return RTL_LANGUAGES.has(primary) ? 'rtl' : 'ltr';
}

/** A personalisation token, e.g. `{FirstName}`, and the sample the preview shows for it. */
export interface PushToken {
  /** Name without braces, e.g. `FirstName`. */
  token: string;
  sample: string;
}

/** Replaces `{Token}` (any case) with each token's sample, for the preview. Unknown tokens stay as typed. */
export function applyTokens(text: string, tokens: readonly PushToken[]): string {
  let result = text;
  for (const item of tokens) {
    const escaped = item.token.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    result = result.replace(new RegExp(`\\{${escaped}\\}`, 'gi'), () => item.sample);
  }
  return result;
}

type GraphemeSegmenter = { segment(text: string): Iterable<unknown> };

let segmenter: GraphemeSegmenter | null | undefined;

function graphemeSegmenter(): GraphemeSegmenter | null {
  if (segmenter === undefined) {
    const Segmenter = (Intl as unknown as { Segmenter?: new (locale?: string, options?: { granularity: string }) => GraphemeSegmenter })
      .Segmenter;
    segmenter = Segmenter ? new Segmenter(undefined, { granularity: 'grapheme' }) : null;
  }
  return segmenter;
}

/**
 * Characters as a person sees them (grapheme clusters): "நல்வாழ்த்து" or a family emoji counts as the letters
 * shown, not the code units. Falls back to code points (`Array.from`) where `Intl.Segmenter` is missing.
 */
export function countCharacters(text: string, useSegmenter = true): number {
  if (!text) return 0;
  const found = useSegmenter ? graphemeSegmenter() : null;
  if (!found) return Array.from(text).length;
  let count = 0;
  for (const _ of found.segment(text)) count++;
  return count;
}
