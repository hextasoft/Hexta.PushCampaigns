/**
 * Styles every page and component shares. Colours, radius and font come from the product through CSS custom
 * properties named `--hexta-push-*` (see the README), with light defaults, so the library never depends on a
 * product's own tokens.
 */
export const HPC_BASE_STYLES = `
:host {
  --_font: var(--hexta-push-font-family, inherit);
  --_text: var(--hexta-push-text, #1f2937);
  --_muted: var(--hexta-push-text-muted, #6b7280);
  --_surface: var(--hexta-push-surface, #ffffff);
  --_surface-muted: var(--hexta-push-surface-muted, #f3f4f6);
  --_border: var(--hexta-push-border, #e5e7eb);
  --_primary: var(--hexta-push-primary, #4f46e5);
  --_primary-soft: var(--hexta-push-primary-soft, #eef2ff);
  --_on-primary: var(--hexta-push-on-primary, #ffffff);
  --_danger: var(--hexta-push-danger, #dc2626);
  --_danger-soft: var(--hexta-push-danger-soft, #fef2f2);
  --_success: var(--hexta-push-success, #15803d);
  --_success-soft: var(--hexta-push-success-soft, #f0fdf4);
  --_warning: var(--hexta-push-warning, #b45309);
  --_warning-soft: var(--hexta-push-warning-soft, #fffbeb);
  --_radius: var(--hexta-push-radius, 12px);
  --_radius-sm: var(--hexta-push-radius-small, 8px);
  --_focus: var(--hexta-push-focus-ring, 0 0 0 3px rgba(79, 70, 229, 0.35));
  --_shadow: var(--hexta-push-shadow, 0 1px 2px rgba(15, 23, 42, 0.06), 0 1px 3px rgba(15, 23, 42, 0.08));
  display: block;
  color: var(--_text);
  font-family: var(--_font);
  box-sizing: border-box;
}
*, *::before, *::after { box-sizing: inherit; }
h1, h2, h3, p { margin: 0; }
h1 { font-size: 1.5rem; line-height: 1.25; font-weight: 700; }
h2 { font-size: 1.0625rem; line-height: 1.3; font-weight: 650; }
h3 { font-size: 0.9375rem; font-weight: 600; }

.hpc-btn {
  display: inline-flex; align-items: center; justify-content: center; gap: 6px;
  min-height: 40px; padding: 0 16px; border-radius: var(--_radius-sm);
  border: 1px solid var(--_border); background: var(--_surface); color: var(--_text);
  font: inherit; font-weight: 600; font-size: 0.875rem; cursor: pointer; text-decoration: none; white-space: nowrap;
}
.hpc-btn:hover:not(:disabled) { background: var(--_surface-muted); }
.hpc-btn:focus-visible, .hpc-input:focus-visible, .hpc-select:focus-visible, .hpc-check input:focus-visible + span,
button:focus-visible, a:focus-visible { outline: none; box-shadow: var(--_focus); }
.hpc-btn:disabled, .hpc-btn[aria-disabled='true'] { opacity: 0.55; cursor: not-allowed; }
.hpc-btn--primary { background: var(--_primary); border-color: var(--_primary); color: var(--_on-primary); }
.hpc-btn--primary:hover:not(:disabled) { background: var(--_primary); filter: brightness(1.08); }
.hpc-btn--danger { background: var(--_danger); border-color: var(--_danger); color: #fff; }
.hpc-btn--danger:hover:not(:disabled) { background: var(--_danger); filter: brightness(1.08); }
.hpc-btn--ghost { border-color: transparent; background: transparent; }
.hpc-btn--sm { min-height: 32px; padding: 0 10px; font-size: 0.8125rem; }

.hpc-card {
  background: var(--_surface); border: 1px solid var(--_border); border-radius: var(--_radius);
  box-shadow: var(--_shadow); padding: 20px;
}
.hpc-field { display: flex; flex-direction: column; gap: 6px; }
.hpc-label { font-size: 0.875rem; font-weight: 600; }
.hpc-hint { font-size: 0.8125rem; color: var(--_muted); }
.hpc-error { font-size: 0.8125rem; color: var(--_danger); }
.hpc-input, .hpc-select {
  width: 100%; min-height: 40px; padding: 8px 12px; border-radius: var(--_radius-sm);
  border: 1px solid var(--_border); background: var(--_surface); color: var(--_text); font: inherit; font-size: 0.9375rem;
}
textarea.hpc-input { min-height: 88px; resize: vertical; }
.hpc-input[aria-invalid='true'] { border-color: var(--_danger); }
.hpc-check { display: inline-flex; align-items: center; gap: 8px; min-height: 36px; cursor: pointer; font-size: 0.9375rem; }
.hpc-check input { width: 18px; height: 18px; margin: 0; accent-color: var(--_primary); }

.hpc-badge {
  display: inline-flex; align-items: center; height: 24px; padding: 0 10px; border-radius: 999px;
  font-size: 0.75rem; font-weight: 600; background: var(--_surface-muted); color: var(--_muted); white-space: nowrap;
}
.hpc-badge--scheduled { background: var(--_primary-soft); color: var(--_primary); }
.hpc-badge--sending { background: var(--_warning-soft); color: var(--_warning); }
.hpc-badge--sent { background: var(--_success-soft); color: var(--_success); }
.hpc-badge--cancelled { background: var(--_danger-soft); color: var(--_danger); }

.hpc-note {
  padding: 10px 12px; border-radius: var(--_radius-sm); background: var(--_surface-muted); color: var(--_text);
  font-size: 0.875rem;
}
.hpc-note--warning { background: var(--_warning-soft); color: var(--_warning); }
.hpc-note--danger { background: var(--_danger-soft); color: var(--_danger); }
.hpc-note--success { background: var(--_success-soft); color: var(--_success); }

.hpc-table { width: 100%; border-collapse: collapse; font-size: 0.875rem; }
.hpc-table th { text-align: left; font-weight: 600; color: var(--_muted); font-size: 0.8125rem; }
.hpc-table th, .hpc-table td { padding: 10px 12px; border-bottom: 1px solid var(--_border); vertical-align: middle; }
.hpc-table .num { text-align: right; font-variant-numeric: tabular-nums; }

.hpc-sr-only {
  position: absolute; width: 1px; height: 1px; padding: 0; margin: -1px; overflow: hidden;
  clip: rect(0, 0, 0, 0); white-space: nowrap; border: 0;
}
.hpc-page-header { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; flex-wrap: wrap; margin-bottom: 16px; }
.hpc-page-header p { color: var(--_muted); margin-top: 4px; font-size: 0.9375rem; }
.hpc-link { color: var(--_primary); font-weight: 600; text-decoration: none; background: none; border: 0; padding: 0; font: inherit; cursor: pointer; }
.hpc-link:hover { text-decoration: underline; }
`;
