export const REPORT_STYLES = `
.page { max-width: 1200px; margin: 0 auto; display: flex; flex-direction: column; gap: 16px; }
.hpc-page-header { margin-bottom: 0; }
.back { display: inline-block; margin-bottom: 6px; font-size: 0.875rem; }
.hpc-card { display: flex; flex-direction: column; gap: 12px; min-width: 0; }
.two { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
.count { color: var(--_muted); font-weight: 600; margin-left: 6px; }
.funnel { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 14px; }
.step-head { display: flex; align-items: baseline; gap: 10px; flex-wrap: wrap; }
.step-name { font-weight: 600; min-width: 90px; }
.step-count { font-size: 1.375rem; font-variant-numeric: tabular-nums; }
.bar-track { height: 10px; border-radius: 999px; background: var(--_surface-muted); overflow: hidden; margin-top: 6px; }
.bar-track.thin { height: 6px; margin-top: 3px; }
.bar { height: 100%; border-radius: 999px; background: var(--_primary); min-width: 2px; }
.bar.opened { background: var(--_success); }
.funnel li[data-step='targeted'] .bar { background: var(--_muted); }
.funnel li[data-step='opened'] .bar { background: var(--_success); }
.progress .bar-track { height: 14px; }
.actions-line { font-size: 0.9375rem; }
.scroll { overflow-x: auto; }
.hpc-table tbody th { font-weight: 600; color: var(--_text); }
.chart .bars-col { width: 40%; min-width: 120px; }
.legend { display: flex; align-items: center; gap: 6px; }
.swatch { display: inline-block; width: 12px; height: 12px; border-radius: 3px; background: var(--_primary); }
.swatch.opened { background: var(--_success); margin-left: 10px; }
.people-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
.ref { display: block; }
@media (max-width: 760px) {
  .two { grid-template-columns: minmax(0, 1fr); }
  .chart .bars-col { display: none; }
}
`;
