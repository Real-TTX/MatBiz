// Board of the rebuild plan: reads the head of every package in packages/ and prints the state.
//
//   node docs/rebuild/plan.mjs            what is done, what runs, what can start now
//   node docs/rebuild/plan.mjs --check    validates heads, dependencies, cycles and the table in PLAN.md (exit code 1 on a finding)
//   node docs/rebuild/plan.mjs --waves    the order in which the packages can be worked off in parallel
//
// No dependencies; the head of a package is the block between the first two lines "---".
import { readdirSync, readFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const dir = join(here, 'packages');
// 'entfallen': dropped by a decision of the owner; stays readable, counts nowhere, nothing may wait for it.
const STATES = ['offen', 'in-arbeit', 'fertig', 'blockiert', 'vorschlag', 'entfallen'];
const COUNTS = p => p.status !== 'vorschlag' && p.status !== 'entfallen';
const LANES = ['server', 'matui', 'matdesktop', 'desktop', 'mobile', 'matcloud', 'katalog'];
// Gates (PLAN.md, "Tore"): K and C packages need M0 (all F), V W S E B X need M1 (all F and K).
// Free of the gate: C-03 (MatCloud ids), V-03 (pure tax engine in MatBiz.Domain) and S-04 (review of its tables), so the tax adviser can start early.
const GATE = { K: ['F'], C: ['F'], V: ['F', 'K'], W: ['F', 'K'], S: ['F', 'K'], E: ['F', 'K'], B: ['F', 'K'], X: ['F', 'K'] };
const UNGATED = new Set(['C-03', 'V-03', 'S-04']);
const SIZES = ['S', 'M', 'L'];
const findings = [];

function head(file) {
  const text = readFileSync(join(dir, file), 'utf8').replace(/^﻿/, '');
  const m = /^---\r?\n([\s\S]*?)\r?\n---/.exec(text);
  if (!m) { findings.push(file + ': no head'); return null; }
  const h = { file, lines: text.split(/\r?\n/).length };
  for (const line of m[1].split(/\r?\n/)) {
    const i = line.indexOf(':');
    if (i < 0) continue;
    const key = line.slice(0, i).trim();
    let value = line.slice(i + 1).trim();
    if (key === 'depends') value = value.replace(/^\[|\]$/g, '').split(',').map(s => s.trim()).filter(Boolean);
    h[key] = value;
  }
  h.depends ||= [];
  return h;
}

const packages = readdirSync(dir).filter(f => f.endsWith('.md') && !f.startsWith('_')).sort().map(head).filter(Boolean);
const byId = new Map(packages.map(p => [p.id, p]));
// What a package waits for: its own depends plus the packages of its gate.
for (const p of packages) {
  const gate = UNGATED.has(p.id) || p.status === 'vorschlag' ? [] : (GATE[p.id?.[0]] ?? []);
  p.waits = [...new Set([...p.depends, ...packages.filter(q => gate.includes(q.id[0]) && q.status !== 'vorschlag').map(q => q.id)])];
}

// ---- validation ----
for (const p of packages) {
  if (!p.id || !p.file.startsWith(p.id + '-')) findings.push(p.file + ': id does not match the file name');
  if (!p.title) findings.push(p.file + ': no title');
  if (!STATES.includes(p.status)) findings.push(p.file + ': status "' + p.status + '"');
  if (!LANES.includes(p.lane)) findings.push(p.file + ': lane "' + p.lane + '"');
  if (!SIZES.includes(p.size)) findings.push(p.file + ': size "' + p.size + '"');
  for (const d of p.depends) if (!byId.has(d)) findings.push(p.file + ': depends on unknown ' + d);
}
const seen = new Map();
function visit(id, path) {
  if (seen.get(id) === 2) return;
  if (seen.get(id) === 1) { findings.push('cycle: ' + [...path, id].join(' -> ')); return; }
  seen.set(id, 1);
  for (const d of byId.get(id)?.waits ?? []) visit(d, [...path, id]);
  seen.set(id, 2);
}
for (const p of packages) visit(p.id, []);

// The table in PLAN.md and the heads must say the same.
const plan = readFileSync(join(here, 'PLAN.md'), 'utf8');
const rows = [...plan.matchAll(/^\| \[([A-Z]-\d+)\]\(packages\/([^)]+)\) \| (.+?) \| ([SML]) \| (.+?) \|$/gm)];
for (const [, id, file, , size, needs] of rows) {
  const p = byId.get(id);
  if (!p) { findings.push('PLAN.md lists ' + id + ', but packages/' + file + ' is missing'); continue; }
  if (p.file !== file) findings.push(id + ': PLAN.md links ' + file + ', the file is ' + p.file);
  if (p.size !== size) findings.push(id + ': size ' + p.size + ' in the package, ' + size + ' in PLAN.md');
  const want = needs.trim() === '–' ? [] : needs.split(',').map(s => s.trim());
  if ([...want].sort().join() !== [...p.depends].sort().join())
    findings.push(id + ': depends [' + p.depends.join(', ') + '] in the package, [' + want.join(', ') + '] in PLAN.md');
}
const listed = new Set(rows.map(r => r[1]));
for (const p of packages) if (p.status !== 'vorschlag' && !listed.has(p.id)) findings.push(p.id + ': not in the table of PLAN.md');

if (process.argv.includes('--check')) {
  if (findings.length) { console.log(findings.join('\n')); console.log('\n' + findings.length + ' finding(s)'); process.exit(1); }
  console.log(packages.length + ' packages, ' + rows.length + ' rows in PLAN.md: all consistent');
  process.exit(0);
}

// ---- waves ----
if (process.argv.includes('--waves')) {
  const done = new Set();
  let rest = packages.filter(COUNTS);
  for (let wave = 1; rest.length; wave++) {
    const now = rest.filter(p => p.waits.every(d => done.has(d)));
    if (!now.length) { console.log('stuck: ' + rest.map(p => p.id).join(', ')); break; }
    console.log('Welle ' + wave + ': ' + now.map(p => p.id).join(', '));
    now.forEach(p => done.add(p.id));
    rest = rest.filter(p => !done.has(p.id));
  }
  process.exit(0);
}

// ---- board ----
const is = s => packages.filter(p => p.status === s);
const done = new Set(is('fertig').map(p => p.id));
const ready = is('offen').filter(p => p.waits.every(d => done.has(d)));
const line = p => '  ' + p.id.padEnd(5) + ' ' + p.size + '  ' + p.lane.padEnd(10) + ' ' + p.title;
console.log('MatBiz Neubau: ' + done.size + ' von ' + packages.filter(COUNTS).length + ' Paketen fertig\n');
for (const [name, list] of [['In Arbeit', is('in-arbeit')], ['Blockiert', is('blockiert')], ['Bereit', ready], ['Vorschläge', is('vorschlag')], ['Entfallen', is('entfallen')]]) {
  if (!list.length) continue;
  console.log(name + ' (' + list.length + ')');
  console.log(list.map(line).join('\n') + '\n');
}
const phases = [...new Set(packages.filter(COUNTS).map(p => p.id[0]))];
console.log('Je Abschnitt: ' + phases.map(ph => {
  const all = packages.filter(p => p.id[0] === ph && COUNTS(p));
  return ph + ' ' + all.filter(p => p.status === 'fertig').length + '/' + all.length;
}).join('  '));
if (findings.length) console.log('\n' + findings.length + ' Unstimmigkeit(en): node docs/rebuild/plan.mjs --check');
