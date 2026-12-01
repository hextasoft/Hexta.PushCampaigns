import { checkImageFile, exampleSize, parseAspectRatio, shapeAdvice } from './image-check';

const limits = { maxBytes: 1048576 };

describe('picture checks', () => {
  it('parses W:H ratios', () => {
    expect(parseAspectRatio('2:1')).toBe(2);
    expect(parseAspectRatio(' 16 : 9 ')).toBeCloseTo(16 / 9);
    expect(parseAspectRatio('2')).toBeNull();
    expect(parseAspectRatio('0:1')).toBeNull();
    expect(parseAspectRatio(null)).toBeNull();
    expect(exampleSize('2:1')).toEqual({ width: 1024, height: 512 });
  });

  it('accepts JPEG, PNG and WebP within the size limit', () => {
    for (const type of ['image/jpeg', 'image/png', 'image/webp']) {
      expect(checkImageFile({ size: 200_000, type }, limits)).toBeNull();
    }
  });

  it('refuses other types and files over the limit', () => {
    expect(checkImageFile({ size: 10, type: 'application/pdf' }, limits)).toEqual({ kind: 'notImage', type: 'application/pdf' });
    expect(checkImageFile({ size: 10, type: 'image/gif' }, limits)).toEqual({ kind: 'notImage', type: 'image/gif' });
    expect(checkImageFile({ size: 2_000_000, type: 'image/png' }, limits)).toEqual({
      kind: 'tooBig',
      bytes: 2_000_000,
      maxBytes: 1048576,
    });
    expect(checkImageFile({ size: 2_000_000, type: 'image/png' }, { maxBytes: 0 })).toBeNull();
  });

  it('advises the recommended shape without refusing', () => {
    expect(shapeAdvice({ width: 1024, height: 512 }, '2:1')).toBeNull();
    expect(shapeAdvice({ width: 1000, height: 505 }, '2:1')).toBeNull();
    expect(shapeAdvice({ width: 1000, height: 1000 }, '2:1')).toEqual({
      width: 1000,
      height: 1000,
      ratio: '2:1',
      exampleWidth: 1024,
      exampleHeight: 512,
    });
    expect(shapeAdvice({ width: 10, height: 999 }, '')).toBeNull();
  });
});
