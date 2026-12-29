/**
 * The library's stylesheet. Colours, radius and font come from the product through CSS custom properties named
 * `--hexta-push-*` (the same ones as the Angular library, see the README), with light defaults. Every class starts
 * with `hpc-` and every page and component root has the class `hpc`, so nothing leaks into the product.
 *
 * The provider adds it as a `<style>` element; `@hexta/push-campaigns-react/styles.css` is the same text as a file.
 */
export const PUSH_CAMPAIGNS_CSS = `
.hpc {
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
  color: var(--_text);
  font-family: var(--_font);
  box-sizing: border-box;
}
.hpc *, .hpc *::before, .hpc *::after { box-sizing: border-box; }
.hpc h1, .hpc h2, .hpc h3, .hpc p { margin: 0; }
.hpc h1 { font-size: 1.5rem; line-height: 1.25; font-weight: 700; }
.hpc h2 { font-size: 1.0625rem; line-height: 1.3; font-weight: 650; }
.hpc h3 { font-size: 0.9375rem; font-weight: 600; }

.hpc .hpc-btn {
  display: inline-flex; align-items: center; justify-content: center; gap: 6px;
  min-height: 40px; padding: 0 16px; border-radius: var(--_radius-sm);
  border: 1px solid var(--_border); background: var(--_surface); color: var(--_text);
  font: inherit; font-weight: 600; font-size: 0.875rem; cursor: pointer; text-decoration: none; white-space: nowrap;
}
.hpc .hpc-btn:hover:not(:disabled) { background: var(--_surface-muted); }
.hpc button:focus-visible, .hpc a:focus-visible, .hpc .hpc-input:focus-visible, .hpc .hpc-select:focus-visible,
.hpc input[type='checkbox']:focus-visible, .hpc input[type='radio']:focus-visible, .hpc input[type='range']:focus-visible,
.hpc .hpc-cropper__frame:focus-visible { outline: none; box-shadow: var(--_focus); }
.hpc .hpc-btn:disabled { opacity: 0.55; cursor: not-allowed; }
.hpc .hpc-btn--primary { background: var(--_primary); border-color: var(--_primary); color: var(--_on-primary); }
.hpc .hpc-btn--primary:hover:not(:disabled) { background: var(--_primary); filter: brightness(1.08); }
.hpc .hpc-btn--danger { background: var(--_danger); border-color: var(--_danger); color: #fff; }
.hpc .hpc-btn--danger:hover:not(:disabled) { background: var(--_danger); filter: brightness(1.08); }
.hpc .hpc-btn--danger-text { color: var(--_danger); }
.hpc .hpc-btn--ghost { border-color: transparent; background: transparent; }
.hpc .hpc-btn--sm { min-height: 32px; padding: 0 10px; font-size: 0.8125rem; }

.hpc .hpc-card {
  display: flex; flex-direction: column; gap: 14px; min-width: 0;
  background: var(--_surface); border: 1px solid var(--_border); border-radius: var(--_radius);
  box-shadow: var(--_shadow); padding: 20px;
}
.hpc .hpc-field { display: flex; flex-direction: column; gap: 6px; }
.hpc .hpc-label { font-size: 0.875rem; font-weight: 600; }
.hpc .hpc-label-row { display: flex; justify-content: space-between; gap: 8px; align-items: baseline; }
.hpc .hpc-hint { font-size: 0.8125rem; color: var(--_muted); }
.hpc .hpc-error { font-size: 0.8125rem; color: var(--_danger); }
.hpc .hpc-over { color: var(--_danger); font-weight: 600; }
.hpc .hpc-input, .hpc .hpc-select {
  width: 100%; min-height: 40px; padding: 8px 12px; border-radius: var(--_radius-sm);
  border: 1px solid var(--_border); background: var(--_surface); color: var(--_text); font: inherit; font-size: 0.9375rem;
}
.hpc textarea.hpc-input { min-height: 88px; resize: vertical; }
.hpc .hpc-input[aria-invalid='true'] { border-color: var(--_danger); }
.hpc .hpc-check { display: inline-flex; align-items: center; gap: 8px; min-height: 36px; cursor: pointer; font-size: 0.9375rem; }
.hpc .hpc-check input { width: 18px; height: 18px; margin: 0; accent-color: var(--_primary); }

.hpc .hpc-badge {
  display: inline-flex; align-items: center; height: 24px; padding: 0 10px; border-radius: 999px;
  font-size: 0.75rem; font-weight: 600; background: var(--_surface-muted); color: var(--_muted); white-space: nowrap;
}
.hpc .hpc-badge--scheduled { background: var(--_primary-soft); color: var(--_primary); }
.hpc .hpc-badge--sending { background: var(--_warning-soft); color: var(--_warning); }
.hpc .hpc-badge--sent { background: var(--_success-soft); color: var(--_success); }
.hpc .hpc-badge--cancelled { background: var(--_danger-soft); color: var(--_danger); }

.hpc .hpc-note { padding: 10px 12px; border-radius: var(--_radius-sm); background: var(--_surface-muted); color: var(--_text); font-size: 0.875rem; }
.hpc .hpc-note--warning { background: var(--_warning-soft); color: var(--_warning); }
.hpc .hpc-note--danger { background: var(--_danger-soft); color: var(--_danger); }
.hpc .hpc-note--success { background: var(--_success-soft); color: var(--_success); }
.hpc .hpc-note ul { margin: 6px 0 0; padding-inline-start: 18px; }
.hpc .hpc-status:empty { display: none; }

.hpc .hpc-table { width: 100%; border-collapse: collapse; font-size: 0.875rem; }
.hpc .hpc-table th { text-align: start; font-weight: 600; color: var(--_muted); font-size: 0.8125rem; }
.hpc .hpc-table tbody th { color: var(--_text); }
.hpc .hpc-table th, .hpc .hpc-table td { padding: 10px 12px; border-bottom: 1px solid var(--_border); vertical-align: middle; }
.hpc .hpc-table .num { text-align: end; font-variant-numeric: tabular-nums; }
.hpc .hpc-scroll { overflow-x: auto; }

.hpc-sr-only, .hpc .hpc-sr-only {
  position: absolute; width: 1px; height: 1px; padding: 0; margin: -1px; overflow: hidden;
  clip: rect(0, 0, 0, 0); white-space: nowrap; border: 0;
}
.hpc .hpc-page-header { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; flex-wrap: wrap; margin-bottom: 16px; }
.hpc .hpc-page-header p { color: var(--_muted); margin-top: 4px; font-size: 0.9375rem; }
.hpc .hpc-page-header .hpc-hint { font-size: 0.8125rem; }
.hpc .hpc-link { color: var(--_primary); font-weight: 600; text-decoration: none; background: none; border: 0; padding: 0; font: inherit; cursor: pointer; }
.hpc .hpc-link:hover { text-decoration: underline; }
.hpc .hpc-back { display: inline-block; margin-bottom: 6px; font-size: 0.875rem; }
.hpc .hpc-made-by { margin-bottom: 12px; }
.hpc .hpc-made-by, .hpc .hpc-note + .hpc-editor, .hpc > .hpc-note { margin-bottom: 12px; }
.hpc-page { max-width: 1200px; margin: 0 auto; }

/* Tabs */
.hpc .hpc-tabs { display: flex; flex-wrap: wrap; gap: 4px; padding: 4px; border-radius: var(--_radius); background: var(--_surface-muted); }
.hpc .hpc-tabs button {
  flex: 1 0 auto; min-height: 36px; padding: 0 12px; border: 0; border-radius: var(--_radius-sm);
  background: transparent; color: var(--_muted); font: inherit; font-weight: 600; font-size: 0.875rem; cursor: pointer;
}
.hpc .hpc-tabs button:hover { color: var(--_text); }
.hpc .hpc-tabs button[aria-selected='true'] { background: var(--_surface); color: var(--_text); box-shadow: var(--_shadow); }

/* Pagination */
.hpc .hpc-pagination { display: flex; align-items: center; justify-content: center; gap: 12px; padding: 12px 0; flex-wrap: wrap; }
.hpc .hpc-pagination__where { font-size: 0.875rem; color: var(--_muted); }

/* Confirmation */
.hpc-dialog {
  width: min(440px, calc(100vw - 32px)); padding: 24px; border: 1px solid var(--_border);
  border-radius: var(--_radius); background: var(--_surface); color: var(--_text); box-shadow: 0 20px 50px rgba(15, 23, 42, 0.25);
}
.hpc-dialog::backdrop { background: var(--hexta-push-overlay, rgba(15, 23, 42, 0.5)); }
.hpc-dialog p { margin-top: 8px; color: var(--_muted); line-height: 1.5; }
.hpc-dialog .hpc-dialog__actions { display: flex; justify-content: flex-end; gap: 8px; margin-top: 20px; flex-wrap: wrap; }

/* List */
.hpc .hpc-list__panel { margin-top: 12px; background: var(--_surface); border: 1px solid var(--_border); border-radius: var(--_radius); padding: 4px 8px; }
.hpc .hpc-status { margin-top: 12px; }
.hpc .hpc-list__empty { display: flex; flex-direction: column; align-items: center; gap: 12px; padding: 40px 16px; color: var(--_muted); text-align: center; }
.hpc .hpc-list__name { font-weight: 600; max-width: 320px; }
.hpc .hpc-list__name .hpc-link { text-align: start; }
.hpc .hpc-list__actions { display: flex; gap: 6px; justify-content: flex-end; flex-wrap: wrap; }
@media (max-width: 760px) {
  .hpc .hpc-list__table thead { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0, 0, 0, 0); }
  .hpc .hpc-list__table, .hpc .hpc-list__table tbody, .hpc .hpc-list__table tr, .hpc .hpc-list__table td { display: block; width: 100%; }
  .hpc .hpc-list__table tr { padding: 12px 4px; border-bottom: 1px solid var(--_border); }
  .hpc .hpc-list__table td { border: 0; padding: 4px 0; display: flex; justify-content: space-between; gap: 12px; text-align: end; }
  .hpc .hpc-list__table td::before { content: attr(data-label); color: var(--_muted); font-weight: 600; font-size: 0.8125rem; text-align: start; }
  .hpc .hpc-list__table td.hpc-list__name { max-width: none; font-size: 1rem; justify-content: flex-start; text-align: start; }
  .hpc .hpc-list__table td.hpc-list__name::before, .hpc .hpc-list__table td.hpc-list__acts::before { content: none; }
  .hpc .hpc-list__actions { justify-content: flex-start; margin-top: 6px; }
}

/* Editor */
.hpc .hpc-editor { display: grid; grid-template-columns: minmax(0, 1fr) 380px; gap: 20px; align-items: start; }
.hpc .hpc-editor__form { display: flex; flex-direction: column; gap: 16px; margin: 0; padding: 0; border: 0; min-width: 0; }
.hpc .hpc-editor__side { display: flex; flex-direction: column; gap: 16px; position: sticky; top: 16px; min-width: 0; }
.hpc .hpc-editor__content { display: flex; flex-direction: column; gap: 14px; }
.hpc .hpc-editor__choices { display: flex; flex-wrap: wrap; gap: 4px 20px; }
.hpc .hpc-editor__when { display: grid; grid-template-columns: repeat(2, minmax(0, 200px)); gap: 12px; }
.hpc .hpc-editor__rules { margin: 0; padding-inline-start: 18px; display: flex; flex-direction: column; gap: 4px; }
.hpc .hpc-editor__festivals { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 8px; }
.hpc .hpc-editor__festivals li { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.hpc .hpc-editor__festival-name { font-weight: 600; }
.hpc .hpc-editor__festivals li .hpc-btn { margin-inline-start: auto; }
.hpc .hpc-editor__add-language { display: flex; flex-direction: column; gap: 6px; }
.hpc .hpc-editor__add-row { display: flex; gap: 8px; }
.hpc .hpc-editor__add-row .hpc-select { flex: 1; min-width: 0; }
.hpc .hpc-editor__remove-language { align-self: flex-end; }
.hpc .hpc-editor__chosen { font-size: 0.875rem; display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.hpc .hpc-editor__actions .hpc-btn { width: 100%; }
@media (max-width: 960px) {
  .hpc .hpc-editor { grid-template-columns: minmax(0, 1fr); }
  .hpc .hpc-editor__side { position: static; }
}
@media (max-width: 480px) {
  .hpc .hpc-card { padding: 14px; }
  .hpc .hpc-editor__when { grid-template-columns: minmax(0, 1fr); }
}

/* Audience */
.hpc-audience { display: flex; flex-direction: column; gap: 12px; }
.hpc .hpc-audience__devices { margin: 0; padding: 0; border: 0; }
.hpc .hpc-audience__row { display: flex; flex-wrap: wrap; gap: 0 20px; }
.hpc .hpc-audience__add { display: flex; flex-direction: column; gap: 6px; max-width: 320px; }
.hpc .hpc-audience__count {
  display: flex; flex-wrap: wrap; gap: 4px 8px; align-items: baseline; padding: 12px 14px;
  border-radius: var(--_radius-sm); background: var(--_primary-soft); color: var(--_text); min-height: 44px;
}
.hpc .hpc-condition { position: relative; margin: 0; padding: 12px 14px; border: 1px solid var(--_border); border-radius: var(--_radius-sm); min-width: 0; }
.hpc .hpc-condition legend { padding: 0 4px; }
.hpc .hpc-condition__remove { position: absolute; top: 4px; inset-inline-end: 4px; width: 32px; padding: 0; }
.hpc .hpc-condition__rule { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; margin-bottom: 8px; }
.hpc .hpc-condition__op { width: auto; min-width: 140px; }
.hpc .hpc-condition__op-text { font-size: 0.875rem; color: var(--_muted); }
.hpc .hpc-condition__days { width: 96px; }
.hpc .hpc-condition__tools { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 8px; }
.hpc .hpc-condition__search { flex: 1 1 180px; width: auto; }
.hpc .hpc-condition__choices { display: flex; flex-wrap: wrap; gap: 0 16px; }
.hpc .hpc-condition__grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(180px, 1fr)); max-height: 240px; overflow: auto; }

/* Picture picker and cropper */
.hpc-picker { display: flex; flex-direction: column; gap: 10px; }
.hpc .hpc-picker__grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
.hpc .hpc-picker__slot { display: flex; flex-direction: column; gap: 6px; padding: 10px; border: 1px dashed var(--_border); border-radius: var(--_radius-sm); min-width: 0; }
.hpc .hpc-picker__slot-label { font-weight: 600; font-size: 0.875rem; }
.hpc .hpc-picker__thumb { display: block; width: 100%; aspect-ratio: 2 / 1; object-fit: cover; border-radius: var(--_radius-sm); border: 1px solid var(--_border); background: var(--_surface-muted); }
.hpc .hpc-picker__thumb--dark { background: #1c1c1e; }
.hpc .hpc-picker__row { display: flex; gap: 6px; flex-wrap: wrap; }
.hpc .hpc-picker__address { display: flex; gap: 6px; align-items: center; }
.hpc .hpc-picker__address .hpc-input { flex: 1; min-width: 0; }
.hpc .hpc-picker__address .hpc-btn { flex: none; }
.hpc .hpc-picker__cropper { display: flex; flex-direction: column; gap: 8px; padding: 12px; border: 1px solid var(--_border); border-radius: var(--_radius-sm); background: var(--_surface-muted); }
.hpc .hpc-picker__cropper-head { display: flex; justify-content: space-between; align-items: center; gap: 8px; flex-wrap: wrap; }
.hpc .hpc-cropper { display: flex; flex-direction: column; gap: 8px; max-width: 640px; }
.hpc .hpc-cropper__stage { position: relative; width: 100%; overflow: hidden; border-radius: var(--_radius-sm); background: #111827; touch-action: none; user-select: none; }
.hpc .hpc-cropper__image { position: absolute; inset: 0; width: 100%; height: 100%; display: block; pointer-events: none; }
.hpc .hpc-cropper__frame {
  position: absolute; cursor: move; border: 2px solid #ffffff; outline: 1px solid rgba(0, 0, 0, 0.6);
  box-shadow: 0 0 0 9999px rgba(15, 23, 42, 0.55);
}
.hpc .hpc-cropper__frame:focus-visible { box-shadow: 0 0 0 9999px rgba(15, 23, 42, 0.55), var(--_focus); border-color: var(--_primary); }
.hpc .hpc-cropper__size { display: flex; align-items: center; gap: 10px; }
.hpc .hpc-cropper__size input { flex: 1; accent-color: var(--_primary); }
@media (max-width: 480px) { .hpc .hpc-picker__grid { grid-template-columns: minmax(0, 1fr); } }

/* Preview (the mock-ups keep system colours: they show the phone, not the product) */
.hpc .hpc-preview__bar { display: flex; flex-direction: column; gap: 8px; }
.hpc .hpc-preview__theme { display: inline-flex; align-self: flex-end; gap: 2px; padding: 2px; border-radius: var(--_radius-sm); background: var(--_surface-muted); }
.hpc .hpc-preview__theme button { border: 0; background: transparent; color: var(--_muted); font: inherit; font-size: 0.75rem; font-weight: 600; padding: 4px 10px; border-radius: 6px; cursor: pointer; }
.hpc .hpc-preview__theme button[aria-pressed='true'] { background: var(--_surface); color: var(--_text); box-shadow: var(--_shadow); }
.hpc .hpc-preview__stage { margin-top: 10px; padding: 16px; border-radius: var(--_radius); background: linear-gradient(160deg, #e2e8f0, #cbd5e1); }
.hpc .hpc-preview__stage--dark { background: linear-gradient(160deg, #334155, #0f172a); }
.hpc .hpc-preview__card { font-family: system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif; color: #1c1c1e; overflow: hidden; }
.hpc .hpc-preview__card--android { background: #f8fafc; border-radius: 20px; padding: 12px 14px; }
.hpc .hpc-preview__card--ios { background: rgba(242, 242, 247, 0.95); border-radius: 18px; padding: 10px 12px; }
.hpc .hpc-preview__card--browser { background: #ffffff; border-radius: 8px; padding: 10px 12px; box-shadow: 0 6px 20px rgba(0, 0, 0, 0.25); max-width: 360px; margin-inline-start: auto; }
.hpc .hpc-preview__stage--dark .hpc-preview__card--android { background: #2b2d31; color: #f2f2f7; }
.hpc .hpc-preview__stage--dark .hpc-preview__card--ios { background: rgba(28, 28, 30, 0.95); color: #ffffff; }
.hpc .hpc-preview__stage--dark .hpc-preview__card--browser { background: #202124; color: #e8eaed; }
.hpc .hpc-preview__row { display: flex; align-items: center; gap: 6px; font-size: 0.75rem; color: #636366; }
.hpc .hpc-preview__stage--dark .hpc-preview__row { color: rgba(255, 255, 255, 0.65); }
.hpc .hpc-preview__icon {
  display: inline-grid; place-items: center; width: 18px; height: 18px; border-radius: 5px;
  background: var(--_primary); color: var(--_on-primary); font-size: 0.625rem; font-weight: 700;
}
.hpc .hpc-preview__card--ios .hpc-preview__icon { width: 20px; height: 20px; border-radius: 6px; }
.hpc .hpc-preview__app { font-weight: 600; }
.hpc .hpc-preview__card--ios .hpc-preview__app { text-transform: uppercase; letter-spacing: 0.02em; font-weight: 500; }
.hpc .hpc-preview__time { margin-inline-start: auto; }
.hpc .hpc-preview__site { margin-inline-start: auto; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 50%; }
.hpc .hpc-preview__text { display: flex; flex-direction: column; gap: 2px; margin-top: 6px; font-size: 0.875rem; line-height: 1.35; min-width: 0; text-align: start; }
.hpc .hpc-preview__text strong { font-weight: 600; overflow-wrap: anywhere; }
.hpc .hpc-preview__text span { opacity: 0.85; overflow-wrap: anywhere; display: -webkit-box; -webkit-line-clamp: 4; -webkit-box-orient: vertical; overflow: hidden; }
.hpc .hpc-preview__ios-body { display: flex; gap: 10px; align-items: flex-start; }
.hpc .hpc-preview__ios-body .hpc-preview__text { flex: 1; }
.hpc .hpc-preview__thumb { width: 44px; height: 44px; border-radius: 8px; object-fit: cover; margin-top: 6px; flex: none; }
.hpc .hpc-preview__picture { display: block; width: 100%; aspect-ratio: 2 / 1; object-fit: cover; border-radius: 10px; margin-top: 8px; }
.hpc .hpc-preview__card--browser .hpc-preview__picture { border-radius: 4px; margin: 8px 0 0; }
.hpc .hpc-preview__note { margin-top: 8px; }

/* Report */
.hpc-report { display: flex; flex-direction: column; gap: 16px; }
.hpc-report .hpc-page-header { margin-bottom: 0; }
.hpc .hpc-two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
.hpc .hpc-count { color: var(--_muted); font-weight: 600; margin-inline-start: 6px; }
.hpc .hpc-funnel { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 14px; }
.hpc .hpc-funnel__head { display: flex; align-items: baseline; gap: 10px; flex-wrap: wrap; }
.hpc .hpc-funnel__name { font-weight: 600; min-width: 90px; }
.hpc .hpc-funnel__count { font-size: 1.375rem; font-variant-numeric: tabular-nums; }
.hpc .hpc-bar-track { height: 10px; border-radius: 999px; background: var(--_surface-muted); overflow: hidden; margin-top: 6px; }
.hpc .hpc-bar-track--thin { height: 6px; margin-top: 3px; }
.hpc .hpc-bar { height: 100%; border-radius: 999px; background: var(--_primary); min-width: 2px; }
.hpc .hpc-bar--opened { background: var(--_success); }
.hpc .hpc-funnel li[data-step='targeted'] .hpc-bar { background: var(--_muted); }
.hpc .hpc-funnel li[data-step='opened'] .hpc-bar { background: var(--_success); }
.hpc .hpc-report__progress .hpc-bar-track { height: 14px; }
.hpc .hpc-report__actions-line { font-size: 0.9375rem; }
.hpc .hpc-chart__bars { width: 40%; min-width: 120px; }
.hpc .hpc-legend { display: flex; align-items: center; gap: 6px; }
.hpc .hpc-swatch { display: inline-block; width: 12px; height: 12px; border-radius: 3px; background: var(--_primary); }
.hpc .hpc-swatch--opened { background: var(--_success); margin-inline-start: 10px; }
.hpc .hpc-report__people-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
.hpc .hpc-ref { display: block; }
@media (max-width: 760px) {
  .hpc .hpc-two { grid-template-columns: minmax(0, 1fr); }
  .hpc .hpc-chart__bars { display: none; }
}
`;
