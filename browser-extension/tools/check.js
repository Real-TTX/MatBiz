// Self-check for the extension (no dependencies): manifest, referenced files, HTML without inline code,
// syntax of every .js file, no eval / new Function / remote scripts.
// Usage: node tools/check.js
"use strict";

const fs = require("node:fs");
const path = require("node:path");
const { spawnSync } = require("node:child_process");

const root = path.join(__dirname, "..");
const problems = [];
const ok = [];

const rel = (p) => path.relative(root, p).split(path.sep).join("/");
const exists = (p) => fs.existsSync(path.join(root, p));

function walk(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) walk(full, out);
    else out.push(full);
  }
  return out;
}

// 1. manifest.json
let manifest;
try {
  manifest = JSON.parse(fs.readFileSync(path.join(root, "manifest.json"), "utf8"));
  ok.push("manifest.json ist gültiges JSON");
} catch (e) {
  problems.push(`manifest.json: ${e.message}`);
}

const referenced = new Set();
if (manifest) {
  if (manifest.manifest_version !== 3) problems.push("manifest_version muss 3 sein");
  if (manifest.background && manifest.background.service_worker) referenced.add(manifest.background.service_worker);
  if (manifest.action && manifest.action.default_popup) referenced.add(manifest.action.default_popup);
  if (manifest.options_page) referenced.add(manifest.options_page);
  Object.values(manifest.icons || {}).forEach((f) => referenced.add(f));
  Object.values((manifest.action && manifest.action.default_icon) || {}).forEach((f) => referenced.add(f));
  for (const cs of manifest.content_scripts || []) {
    (cs.js || []).forEach((f) => referenced.add(f));
    (cs.css || []).forEach((f) => referenced.add(f));
  }
}

// 2. HTML pages: referenced scripts/styles, no inline scripts or handlers, no remote resources.
for (const file of [...referenced].filter((f) => f.endsWith(".html"))) {
  if (!exists(file)) continue;
  const html = fs.readFileSync(path.join(root, file), "utf8");
  for (const m of html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi)) {
    const src = /\bsrc="([^"]+)"/i.exec(m[1]);
    if (!src) problems.push(`${file}: Inline-Skript gefunden`);
    else if (m[2].trim()) problems.push(`${file}: Skript mit src und Inhalt`);
    else referenced.add(path.posix.join(path.posix.dirname(file), src[1]));
  }
  for (const m of html.matchAll(/<link\b[^>]*\bhref="([^"]+)"/gi)) referenced.add(path.posix.join(path.posix.dirname(file), m[1]));
  if (/\son[a-z]+\s*=/i.test(html)) problems.push(`${file}: Inline-Event-Handler (on…=) gefunden`);
  if (/(src|href)="(https?:)?\/\//i.test(html)) problems.push(`${file}: externe Ressource referenziert`);
}

for (const file of referenced) {
  if (exists(file)) ok.push(`vorhanden: ${file}`);
  else problems.push(`fehlt: ${file}`);
}

// 3. Syntax of all extension .js files (and the tools themselves) plus forbidden constructs.
const jsFiles = walk(root).filter((f) => f.endsWith(".js"));
for (const file of jsFiles) {
  const result = spawnSync(process.execPath, ["--check", file], { encoding: "utf8" });
  if (result.status === 0) ok.push(`Syntax ok: ${rel(file)}`);
  else problems.push(`Syntaxfehler in ${rel(file)}:\n${(result.stderr || "").trim()}`);
  if (rel(file).startsWith("tools/")) continue;
  const source = fs.readFileSync(file, "utf8");
  if (/\beval\s*\(/.test(source)) problems.push(`${rel(file)}: eval verwendet`);
  if (/\bnew\s+Function\s*\(/.test(source)) problems.push(`${rel(file)}: new Function verwendet`);
  if (/\bimportScripts\s*\(|import\s*\(\s*["']https?:/.test(source)) problems.push(`${rel(file)}: lädt fremden Code`);
  if (/\.innerHTML\s*=/.test(source)) problems.push(`${rel(file)}: innerHTML-Zuweisung`);
}

// 4. Icons are PNGs.
for (const file of [...referenced].filter((f) => f.endsWith(".png"))) {
  if (!exists(file)) continue;
  const head = fs.readFileSync(path.join(root, file)).subarray(0, 8);
  if (head.toString("hex") !== "89504e470d0a1a0a") problems.push(`${file}: keine PNG-Datei`);
}

for (const line of ok) console.log("  ok   " + line);
for (const line of problems) console.log("  FEHLER " + line);
console.log(problems.length ? `\n${problems.length} Problem(e) gefunden.` : `\nAlles in Ordnung (${ok.length} Prüfungen).`);
process.exit(problems.length ? 1 : 0);
