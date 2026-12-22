---
id: P-13
title: Rechte-Matrix bei 390 px eine Rolle je Abschnitt
phase: P
lane: server
repo: MatBiz
size: S
depends: [K-04]
status: vorschlag
---

# P-13 · Rechte-Matrix bei 390 px eine Rolle je Abschnitt

## Ziel

K-04 wollte die Matrix der Rechte (`/Company/Rights`) bei 390 px als einen Abschnitt je Rolle zeigen. Gebaut ist eine Matrix, die MatUi
unter 720 px als Karten je Recht zeichnet (eine beschriftete Checkbox je Rolle): bedienbar, aber nicht je Rolle. Für die zweite Anordnung
fehlt ein Gegenstück zu `.mat-hide-sm` („nur schmal zeigen"): `app.css` darf nur die eine Zeile des Akzents enthalten
(`LayoutTests.The_accent_is_one_line`), Inline-Stil verbietet die CSP, und MatBiz.Web hat keine eigenen statischen Dateien.

## Vorher lesen

- `src/MatBiz.Web/Pages/Company/Rights.cshtml(.cs)`, `tests/e2e/flows/15-rights.mjs` (K-04).
- MatDesign `src/MatUi`: `.mat-hide-sm` in `matui.base.css` (720 px), die Karten der `mat-table` in `matui.lists.css`.

## Umfang

1. MatUi bekommt `.mat-only-sm` (sichtbar nur bis 720 px, das Gegenstück zu `.mat-hide-sm`), mit Regel und Changelog in MatDesign; die
   MatUi-Version, die es bringt, wird in MatBiz eingezogen (`MatUiVersion`).
2. `/Company/Rights` zeigt dann zwei Formulare derselben Daten: breit die Matrix in `.mat-hide-sm`, schmal in `.mat-only-sm` je Rolle einen
   Abschnitt mit den Rechten nach Modul und „Auf Standard zurücksetzen". Jedes Formular schickt nur seine eigenen Häkchen.
3. Der Flow `15-rights.mjs` nimmt bei 390 px den Abschnitt „Mitarbeit".

## Nicht im Umfang

- Rechte, Rollen und ihre Dienste: K-04.

## Fertig, wenn

- [ ] Bei 390 px zeigt `/Company/Rights` je Rolle einen Abschnitt, bei 1360 px die Matrix; der Flow prüft beide.
