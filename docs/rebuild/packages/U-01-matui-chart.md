---
id: U-01
title: MatUi: Diagramme `mat-chart`
phase: U
lane: matui
repo: MatDesign
size: M
depends: []
status: fertig
---

# U-01 · MatUi: Diagramme `mat-chart`

## Ziel

MatUi bekommt seinen ersten Diagramm-Baustein: Balken, Linie und Ring, als SVG vom eigenen Skript gezeichnet, ohne fremde Bibliothek und
nur aus Tokens gefärbt. Die Daten stehen als echte Tabelle im Markup; sie ist die Quelle der Zeichnung und zugleich die Fassung für
Screenreader und für Seiten ohne Skript. MatBiz braucht ihn für „Heute" (K-18) und die Auswertungen (W-05); beschlossen ist er für MatUi
schon länger, gebaut hat ihn noch niemand.

## Vorher lesen

- Dieses Paket ändert das Repo **MatDesign**, nicht MatBiz. Der Hauptordner `Development/MatDesign` ist veraltet (Branch
  `feature/matcloud`, MatUi 0.12.0): in einem eigenen Worktree von `origin/dev` arbeiten (Stand 13.12.2026: `631576c`, MatUi 0.18.1).
- `CLAUDE.md` von MatDesign ganz: „Build / run / test", in „Conventions" die Absätze „The toolkit", „Component properties" (`@prop`),
  „Touch targets", „Events (`CODE-13`)" und „Git" (Changelog, `tools/bump.js`). Dazu `docs/VERSIONING.md` und `docs/ADOPTING.md`.
- Regeln in `src/MatDesign.Core/RuleBook.cs`: `LIST-02` (eine Tabelle, die nur die Daten eines Diagramms trägt, ist keine Liste),
  `TABLE-01`, `TABLE-02`, `COLOR-01`, `COLOR-04`, `COLOR-06` (flach), `A11Y-05`, `A11Y-07`, `MOBILE-01`, `MOBILE-04`, `CODE-11` bis `CODE-13`, `CODE-15`.
- Nachbarn im Code: `src/MatUi/wwwroot/css/matui.controls.css` (Abschnitt „Stat" mit `.mat-stat` und `.mat-stats`: dahinter, vor
  „Timeline", kommt der neue Abschnitt), `src/MatUi/wwwroot/js/matui.js` (Kopf mit Attributen, Ereignissen und API; als Muster eines
  jungen Abschnitts `wizard` vor `init`), `src/MatDesign.Web/Services/ContentComponents.cs` (Eintrag `stat`), `ComponentCatalog.cs`
  (Eintrag `meter`, Liste `Order`), `WizardComponents.cs` und `tests/MatDesign.Tests/WizardTests.cs` (so sieht ein Test je Baustein aus).
- Zeichnung in MatBiz: `docs/rebuild/mockups/01-heute.html` (Karte „Umsatz netto": zwei Reihen je Monat, Vorjahr grau, laufender Monat
  heller, drei Hilfslinien, Legende im Kartenkopf) und `png/01-heute.png`. Die Klassen `mk-…` dort sind Zeichnung, keine Vorlage.

## Umfang

1. **Markup festlegen.** Ein Diagramm ist `<figure class="mat-chart" data-chart="bar|line|ring">` mit `figcaption.mat-chart__title`
   (darf `mat-sr-only` sein, wenn die Karte schon eine Überschrift hat) und genau einer Tabelle `table.mat-table.mat-chart__data`: erste
   Spalte die Kategorie (`th scope="row"`), danach je Datenreihe eine Spalte (`th scope="col"` im Kopf ist der Name der Reihe). Jede Zelle
   trägt `data-label` (`TABLE-02`), den lesbaren Text, den die App formatiert („48.920,00 €"), und die Zahl in `data-value`
   (invariant, Punkt als Dezimalzeichen). Ohne Skript bleibt die Tabelle sichtbar.
2. **Zeichnen im Skript** (neuer Abschnitt `chart` in `matui.js` vor `init`, gestartet mit der Seite und von `MatUi.refresh` gefunden):
   liest die Tabelle, legt davor `svg.mat-chart__plot` (`aria-hidden="true"`, `focusable="false"`) und die Legende
   `ul.mat-chart__legend` an, setzt `is-ready` und macht die Tabelle zu `mat-sr-only` (nicht `display: none`). Geometrie steht in
   SVG-Attributen (`x`, `y`, `width`, `height`, `d`), nie in `style`; Farbe kommt nur über Klassen.
3. **Balken** (`bar`): gruppiert bis vier Reihen, mit `data-stacked` gestapelt; „schöne" Achsenschritte (1, 2, 5 × 10ⁿ), drei bis fünf
   Hilfslinien, Nulllinie, negative Werte nach unten (Gutschriften). Eine Zeile mit `data-partial` (laufender Zeitraum) wird in der
   Tönung gezeichnet und in der Legende als Wort genannt.
4. **Linie** (`line`): eine bis vier Reihen als Linienzug mit Punkten, optional `data-area` (Fläche in der Tönung der Reihe, kein Verlauf).
5. **Ring** (`ring`): eine Reihe, höchstens sechs Segmente (mehr fasst das Skript nicht zusammen: es zeichnet nicht und lässt die
   Tabelle stehen), in der Mitte der Text der Fußzeile der Tabelle (`tfoot`, z. B. die Summe), Legende mit Wert und Anteil daneben, auf
   dem Telefon darunter.
6. **Werte ablesen:** Zeiger über einer Kategorie und, wenn `svg` den Fokus hat (`tabindex="0"`, `role="group"` mit dem Titel als Namen;
   dann ohne `aria-hidden`, prüfen: was Screenreader mit Tabelle und Gruppe zugleich tun), die Pfeiltasten wählen eine Kategorie; ihre
   Werte stehen in einer festen Zeile `p.mat-chart__readout` unter der Zeichnung (`aria-live="polite"`), nicht in einem schwebenden Tipp.
   Ein Knopf `button.mat-chart__toggle` (`aria-pressed`) zeigt statt der Zeichnung die Tabelle.
7. **Stil** in `matui.controls.css` hinter `.mat-stats`: Reihe 1 `var(--mat-accent)`, Reihe 2 `var(--mat-border-strong)` (Vergleich),
   Reihe 3 `var(--mat-info)`, Reihe 4 `var(--mat-warning)`; Ringsegmente dieselben vier plus zwei Mischungen aus Akzent und Fläche
   (`color-mix` aus Tokens, wie `.mat-steps li.is-done`). Achsentext `--mat-text-muted` in `--mat-fs-xs`, Linien `--mat-border`.
   Keine Schatten, keine Verläufe, Balkenecken `--mat-radius-xs`. Übergänge nur unter `prefers-reduced-motion: no-preference`.
8. **Schmal:** bei 390 px dünnt das Skript die Beschriftung der x-Achse aus (jede zweite, dritte …, erste und letzte bleiben), die
   Legende bricht um, nichts läuft seitlich heraus (`ResizeObserver`, neu zeichnen ohne Flackern).
9. **Katalog, Beispielseite, Muster:** Eintrag `chart` in `ContentComponents.cs` (Gruppe „Content"; seine Id in der Liste `Order`
   von `ComponentCatalog.cs` hinter `meter`) mit mindestens vier Beispielen (Balken zwei Reihen mit laufendem Monat, gestapelt,
   Linie, Ring) und den Regeln, denen er folgt; eine Marke in
   `ContextPages.cs` (Gruppe „Content", Ansicht `dashboard`) und das Diagramm in der Ansicht `dashboard` von `Pages/Preview.cshtml`;
   ein Satz im Muster `dashboard` von `PatternCatalog.cs`.
10. **Regel und Niederschrift:** neue Regel im Bereich TABLE (nächste freie Nummer, heute `TABLE-06`, Quelle `Design`, Stufe Should):
    ein Diagramm wird aus seiner Tabelle gezeichnet, die Tabelle bleibt lesbar, Farbe trägt die Aussage nie allein, höchstens vier Reihen
    oder sechs Segmente. Zeile in `RuleChangeEntries.cs` am Ende (`node tools/rule-hash.js TABLE-06 "…" --kind Added` druckt sie),
    Kopf von `matui.js`, Tabelle 3b in `docs/ADOPTING.md`, Zeile unter `## [Unreleased]` → „Added" in `CHANGELOG.md`, Zeile in der
    Karte von `CLAUDE.md` – alles im selben Commit (`CODE-15`).

### Schnittstellen

| | |
|---|---|
| Klassen | `mat-chart`, `mat-chart--sm`, `mat-chart__title`, `__data`, `__plot`, `__legend`, `__key`, `__readout`, `__toggle`; im SVG `mat-chart__grid`, `__axis`, `__bar`, `__line`, `__dot`, `__area`, `__seg`; Zustände `is-ready`, `is-table`, `is-partial`, `is-current` |
| Reihenfarbe | Attribut `data-series="1…6"` am gezeichneten Teil und am Legendenpunkt (kein Klassenname aus Teilen, siehe Hinweise) |
| Attribute | `data-chart`, `data-stacked`, `data-area`, `data-partial` (an `tr`), `data-value` (an `td`), `data-unit` (Text hinter Achsenwerten), `data-chart-max` (feste Obergrenze, z. B. 100 für Prozent) |
| Skript-API | `MatUi.chart.init(root)`, `MatUi.chart.refresh(figure)` (nach geänderter Tabelle), `MatUi.chart.table(figure, on)` |
| Ereignis | `mat:chart-select` an `figure` (bubbles; `detail`: `index`, `label`, `values`) |
| Texte | Tabelle `CH_TEXT` (en, de): „Als Tabelle zeigen", „Als Diagramm zeigen", „laufend", „{0}: {1}"; überschreibbar mit `data-ch-<name>` an `<html>` (`CODE-11`) |
| Eigenschaften | `--mat-chart-height` (Vorgabe 220 px), `--mat-chart-bar-gap`; je eine `@prop`-Zeile über der Regel, Gruppe `chart` in `ComponentProperties.Components` |

## Nicht im Umfang

- Die Karte „Umsatz netto" und die Kacheln in MatBiz: K-18. Auswertungen: W-05. Beide nehmen bis dahin `mat-stat` und `mat-meter`.
- Ein Razor-Helfer (`<mat-chart>`) in `src/MatUi/Razor`: erst, wenn zwei Apps dasselbe Markup schreiben (docs/RAZOR.md, „Generic first").
- Druckregeln für das Diagramm: U-03 (`@media print`). Diagramme im Desktop-Client (Avalonia): kein Paket dieses Plans; D-04 zeigt Zahlen.
- Weitere Arten (Streuung, Karte, Wasserfall), Zoom, Export als Bild: bewusst nicht.
- Die neue MatUi-Version in MatBiz einbinden: Sache des Pakets, das den Baustein zuerst nutzt (K-18).

## Fertig, wenn

- [ ] Neuer Test `ChartTests` (xunit, `tests/MatDesign.Tests`): der Katalog hat `chart` in „Content" mit seiner Regel; jedes Beispiel ist
      eine `figure` mit genau einer Tabelle, `data-label` und `data-value` in jeder Zelle; `CH_TEXT` hat jeden Text in beiden Sprachen;
      das Skript ist im Kopf dokumentiert und baut keinen Namen aus Teilen; das CSS zeichnet flach und nur aus Tokens.
- [ ] `ToolkitCssTests`, `MarkupContractTests`, `ScriptTests` (neue API-Mitglieder in den Kopf und in die Daten des Tests),
      `ScriptEventsTests`, `ComponentPropertiesTests`, `RuleBookTests`, `RuleChangesTests`, `ComponentPageTests` und `BlankNeutralityTests` sind grün.
- [ ] Browser-Prüfung: neuer Block „Chart" in `tests/e2e/run.js`: Balken haben die Höhe ihrer Werte (zwei Stichproben gegen
      `data-value`), ein negativer Wert liegt unter der Nulllinie, Pfeiltasten ändern `mat-chart__readout`, der Knopf zeigt die Tabelle,
      ohne JavaScript ist die Tabelle sichtbar, bei 390 px läuft nichts seitlich heraus, hell und dunkel je ein Bild angesehen.
- [ ] `node tests/e2e/touch-audit.js <url>` meldet für den Knopf und die Legende nichts außerhalb der Erlaubnisliste (`MOBILE-04`).
- [ ] Der Look `airy` und die Farbschemata `paper`, `contrast`, `oled` zeigen das Diagramm lesbar (`/Preview?view=dashboard&look=airy`).
- [ ] `dotnet build MatDesign.slnx` ohne Warnung, `dotnet test` grün; `CHANGELOG.md` hat die Zeile unter „Unreleased".
- [ ] `node tools/desktop.js` läuft ohne Änderung durch (es ist kein Basis-Token dazugekommen).

## Hinweise

- **Keine Namen aus Teilen.** Der White-Label-Umbenenner (`CODE-09`) findet Klassen, Attribute und Ereignisse nur als ganze Wörter;
  `'mat-chart__bar--' + n` fällt durch die Tests. Darum die Reihe als `data-series`, die Klassen ausgeschrieben.
- **Farben:** `ToolkitCssTests.Colours_live_in_the_tokens_only` verbietet wörtliche Farben in `matui.controls.css`. Reicht die Auswahl
  aus vorhandenen Tokens nicht, sind neue Tokens (`--mat-chart-1` …) die Alternative; dann verlangen `matui.tokens.css` (hell und zweimal
  dunkel), `BrandTokens`, `tools/desktop.js` (hält bei einem neuen Basis-Token an) und die Kontrastprüfungen Nacharbeit. Erst ohne versuchen.
- Der Platz „vor `init`" liegt in den Ausschnitten, die `FileUploadTests`, `SearchControlTests`, `WizardTests` und `AppMenuTests` aus
  `matui.js` lesen (jeweils bis zur Überschrift `init`). Dort sind verboten: `/*`, `.style.`, `innerHTML`, `insertAdjacentHTML`,
  `outerHTML`, `'*'`. Also Kommentare mit `//`, Elemente mit `createElementNS`; danach die ganze Testreihe laufen lassen.
- Die Browser-Prüfungen laufen gegen eine nativ gestartete Seite (`MATDESIGN_DATA=<leerer Ordner> dotnet run --project
  src/MatDesign.Web --no-build --urls http://localhost:8189`, dann `node tests/e2e/run.js http://localhost:8189`; `run.js` richtet
  dabei das Studio ein), nicht gegen Docker Desktop auf dem Entwicklungsrechner; Playwright nur mit der eigenen Headless-Shell.
- **Version:** Branch `wp/U-01-matui-chart` von `origin/dev`, zusammenführen nach `dev`. U-01 bis U-04 schreiben nur ihre Zeile unter
  „Unreleased"; die Nummer macht `node tools/bump.js minor` (nie von Hand), Commit `MatUi <Version>`. Der erste Push mit der neuen
  Nummer veröffentlicht das NuGet-Paket und setzt das Tag `matui-v<Version>` (`.github/workflows/matui-package.yml`): Das ist eine
  Veröffentlichung und braucht ein Ja des Inhabers. Den `status` im Kopf dieser Datei führt das Repo MatBiz (Branch `next`).
- Entscheidung des Inhabers (README des Neubaus, Entscheidung 5): neue Bausteine in MatUi. Der Plan rechnet mit Ja.
- Commits unter dem Namen des Inhabers, ohne Zusatzzeilen.

## Umsetzung

- Fertig am 23.12.2026 mit MatUi 0.20.0 (MatDesign `dev`, 17e94ee).
