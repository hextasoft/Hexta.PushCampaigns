import { applyTokens, countCharacters, languageDirection } from './text';

describe('writing direction', () => {
  it('uses the configured direction in any case', () => {
    expect(languageDirection({ code: 'ar', direction: 'Rtl' })).toBe('rtl');
    expect(languageDirection({ code: 'xx', direction: 'RTL' })).toBe('rtl');
    expect(languageDirection({ code: 'ar', direction: 'ltr' })).toBe('ltr');
  });

  it('works it out from the tag when missing', () => {
    for (const code of ['ar', 'fa', 'he', 'ur', 'ar-EG', 'ur_PK']) expect(languageDirection({ code })).toBe('rtl');
    for (const code of ['en', 'ta', 'hi', 'zh-Hans', 'ja']) expect(languageDirection({ code, direction: null })).toBe('ltr');
    expect(languageDirection('he')).toBe('rtl');
    expect(languageDirection(null)).toBe('ltr');
  });
});

describe('character counting', () => {
  it('counts what a person sees', () => {
    expect(countCharacters('')).toBe(0);
    expect(countCharacters('Happy Pongal!')).toBe(13);
    // A family emoji is one character on screen (seven code points, eleven UTF-16 units).
    expect(countCharacters('👨‍👩‍👧‍👦')).toBe(1);
    expect(countCharacters('🇮🇳 India')).toBe(7);
    // Tamil: consonant + vowel sign is one letter on screen.
    expect(countCharacters('கா')).toBe(1);
    expect(countCharacters('مرحبا')).toBe(5);
    expect(countCharacters('你好')).toBe(2);
  });

  it('falls back to code points without Intl.Segmenter', () => {
    expect(countCharacters('😀😀', false)).toBe(2);
    expect(countCharacters('கா', false)).toBe(2);
  });
});

describe('personalisation tokens', () => {
  it('shows the sample for each token, in any case, and leaves others as typed', () => {
    const tokens = [{ token: 'FirstName', sample: 'Priya' }];
    expect(applyTokens('Hi {FirstName}, {firstname}!', tokens)).toBe('Hi Priya, Priya!');
    expect(applyTokens('Hi {LastName}', tokens)).toBe('Hi {LastName}');
    expect(applyTokens('Cost $& {X.Y}', [{ token: 'X.Y', sample: '$1' }])).toBe('Cost $& $1');
  });
});
