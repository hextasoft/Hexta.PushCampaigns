// Writes dist/styles.css from the stylesheet the provider injects, for products that load it as a file
// (for example under a Content Security Policy without inline styles).
import { writeFileSync } from 'node:fs';
import { PUSH_CAMPAIGNS_CSS } from '../dist/index.js';

writeFileSync(new URL('../dist/styles.css', import.meta.url), PUSH_CAMPAIGNS_CSS.trimStart());
console.log('dist/styles.css written');
