import { cropSizeProblem, encodeUnderLimit, notificationImageRules, planImage } from './notification-image';

describe('notification picture rules (ported from ZippDrive)', () => {
  const rules = notificationImageRules({ maxBytes: 1048576, aspectRatio: '2:1' });

  it('takes the limits from the configuration', () => {
    expect(rules).toEqual({
      targetWidth: 1024,
      targetHeight: 512,
      aspectRatio: 2,
      maxFileSizeBytes: 1048576,
      allowedMimeTypes: ['image/jpeg', 'image/png', 'image/webp'],
    });
    expect(notificationImageRules({ maxBytes: 500_000, aspectRatio: '16:9' })).toMatchObject({ targetWidth: 1024, targetHeight: 576 });
    expect(notificationImageRules({ maxBytes: 1, aspectRatio: 'bad' }).targetHeight).toBe(512);
  });

  it('uploads exact pictures as they are, scales larger 2:1 ones, crops the rest', () => {
    expect(planImage({ width: 1024, height: 512 }, rules)).toBe('asIs');
    expect(planImage({ width: 2048, height: 1024 }, rules)).toBe('scale');
    expect(planImage({ width: 1600, height: 801 }, rules)).toBe('scale');
    expect(planImage({ width: 800, height: 400 }, rules)).toBe('crop'); // right shape but too small
    expect(planImage({ width: 1000, height: 1000 }, rules)).toBe('crop');
    expect(planImage({ width: 1024, height: 768 }, rules)).toBe('crop');
  });

  it('checks the crop came out at the target size', () => {
    expect(cropSizeProblem({ width: 1024, height: 512 }, rules)).toBeNull();
    expect(cropSizeProblem({ width: 1024, height: 513 }, rules)).toEqual({ width: 1024, height: 513, targetWidth: 1024, targetHeight: 512 });
  });

  it('steps the quality down until the picture fits', async () => {
    const tried: number[] = [];
    const blob = await encodeUnderLimit(async (quality) => {
      tried.push(quality);
      return new Blob([new Uint8Array(Math.round(quality * 1000))]);
    }, 700);
    expect(tried).toEqual([0.92, 0.85, 0.78, 0.7]);
    expect(blob?.size).toBe(700);
    expect(await encodeUnderLimit(async () => new Blob([new Uint8Array(5000)]), 100)).toBeNull();
  });
});
