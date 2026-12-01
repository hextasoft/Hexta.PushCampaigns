export const EDITOR_STYLES = `
.page { max-width: 1200px; margin: 0 auto; }
.back { display: inline-block; margin-bottom: 6px; font-size: 0.875rem; }
.layout { display: grid; grid-template-columns: minmax(0, 1fr) 380px; gap: 20px; align-items: start; }
.form { display: flex; flex-direction: column; gap: 16px; margin: 0; padding: 0; border: 0; min-width: 0; }
.hpc-card { display: flex; flex-direction: column; gap: 14px; }
.side { display: flex; flex-direction: column; gap: 16px; position: sticky; top: 16px; }
.label-row { display: flex; justify-content: space-between; gap: 8px; align-items: baseline; }
.over { color: var(--_danger); font-weight: 600; }
.content { display: flex; flex-direction: column; gap: 14px; }
.choices { display: flex; flex-wrap: wrap; gap: 4px 20px; }
.when { display: grid; grid-template-columns: repeat(2, minmax(0, 200px)); gap: 12px; }
.rules { margin: 0; padding-left: 18px; display: flex; flex-direction: column; gap: 4px; }
.festivals { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 8px; }
.festivals li { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.festival-name { font-weight: 600; }
.festivals li .hpc-btn { margin-left: auto; }
.add-language { display: flex; flex-direction: column; gap: 6px; }
.add-row { display: flex; gap: 8px; }
.add-row .hpc-select { flex: 1; min-width: 0; }
.remove-language { align-self: flex-end; }
.chosen { font-size: 0.875rem; display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.actions .hpc-btn { width: 100%; }
.actions ul { margin: 6px 0 0; padding-left: 18px; }
.status:empty { display: none; }
@media (max-width: 960px) {
  .layout { grid-template-columns: minmax(0, 1fr); }
  .side { position: static; }
}
@media (max-width: 480px) {
  .hpc-card { padding: 14px; }
  .when { grid-template-columns: minmax(0, 1fr); }
}
`;
