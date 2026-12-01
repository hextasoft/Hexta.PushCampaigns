import { cleanup } from '@testing-library/react';

// jsdom has no object URLs; the cropper and the CSV download use them.
if (!URL.createObjectURL) {
  URL.createObjectURL = () => 'blob:test';
  URL.revokeObjectURL = () => {};
}

afterEach(() => cleanup());
