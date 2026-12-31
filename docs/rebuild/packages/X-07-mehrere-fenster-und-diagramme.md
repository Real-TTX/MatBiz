---
id: X-07
title: Client: mehrere Fenster und Diagramme
phase: X
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-06]
status: fertig
---

# X-07 · Client: mehrere Fenster und Diagramme

## Ziel

Zwei Dinge, die der Client besser kann als der Browser (ARCHITECTURE 7), aber in D-04 und D-06 bewusst fehlen: Ein Beleg, ein Kontakt
oder eine Liste lässt sich in einem eigenen Fenster öffnen, etwa die Rechnung neben dem Auftrag auf dem zweiten Bildschirm. Und „Heute"
sowie die Auswertungen zeigen Diagramme statt nur der letzten Zahl.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitt 7; Pakete D-04 (Schritt 6: `ChartTile` zeigt nur Titel und letzte Zahl; „Mehrere
  Fenster … entstehen hier nicht"), D-06 (Belegseiten, Detailspalte), K-18 (`ChartTile(ChartType, Labels, Series)`: die Datenform,
  die der Server schickt), W-05 (Auswertungen).
- MatDesign, `origin/dev`: `src/MatDesktop/Controls/MatWindow.cs`, `src/MatDesktop/Windows/MatWindowPlacement.cs` (Lage eines Fensters
  merken). ThixSense, `origin/dev` (Vorlage, wird portiert): `src/ThixSense/Controls/LineChart.cs`, `ChartPaint.cs`, `ChartScale.cs`
  (gezeichnete Diagramme in Avalonia mit Farben aus der Datenpalette; ein `Sparkline.cs` gibt es dort nicht).

## Umfang (Ausblick)

1. **Diagramm-Baustein in MatDesktop** (dieses Paket, Repo MatDesign, Branch ab dessen `dev`): `MatChart` in `src/MatDesktop/Controls/`
   für Balken, Linie und Ring, portiert aus `LineChart`, `ChartPaint` und `ChartScale` von ThixSense; Datenform wie `ChartTile` aus
   K-18 (Art, Beschriftungen, Reihen), Farben nur aus Tokens, Tabelle als Vorlesefassung. Es hängt nicht am Web-Diagramm `mat-chart`
   (U-01). Danach holt MatBizDesktop die neue MatDesktop-Kopie; der Baustein entsteht nicht in MatBizDesktop.
2. **Diagramme im Client:** `ChartTile` auf „Heute" (D-04) zeichnet mit `MatChart`; eine Seite „Auswertungen" liest die Daten von W-05
   über die Client-API (prüfen: Endpunkte in W-05) und zeigt Diagramm und Tabelle. Der Client rechnet nichts; die Zahlen kommen fertig.
3. **Mehrere Fenster:** „In neuem Fenster öffnen" (Kontextmenü, Strg/⌘+Klick, Strg/⌘+Umschalt+O) für Beleg, Kontakt, Artikel und Liste.
   Ein Nebenfenster ist ein `MatWindow` mit derselben Seite ohne Seitenleiste, teilt `Session`, Cache und Abgleich mit dem Hauptfenster
   und merkt seine Lage je Art über `MatWindowPlacement`. Beim Wechsel der Firma oder beim Trennen schließen sich die Nebenfenster.
   Dasselbe Objekt öffnet höchstens ein Fenster; ein zweiter Aufruf holt es nach vorn.
4. **Bearbeiten in zwei Fenstern:** Ein Entwurf, der in einem Fenster offen ist, ist im anderen nur lesbar; speichern gilt mit `revision`
   wie bisher (409 zeigt den Stand des Servers).

## Nicht im Umfang

- Diagramme im Web: U-01, K-18, W-05. Druck und Etiketten: D-08. Entwürfe ohne Netz: D-09.
- Fenster für Seiten, die der Client nicht hat: Sie öffnen weiter den Browser (D-04).

## Fertig, wenn (Ausblick)

- [ ] `MatChart` liegt in MatDesktop mit Tests; ein Test zeichnet ein `ChartTile` aus K-18 (Balken, Linie, Ring) und liest die Tabelle.
- [ ] UI-Tests: ein Beleg öffnet sich in einem zweiten Fenster, ein zweiter Aufruf öffnet kein drittes, Firmenwechsel schließt beide
      Nebenfenster, die Lage bleibt über einen Neustart.
- [ ] Bilder von „Heute" mit Diagramm und eines Nebenfensters, hell und dunkel; Build ohne Warnung, `--self-test` grün.

## Hinweise

- Vor dem Bau wird dieses Paket ausgeschrieben (60 bis 140 Zeilen); der Baustein für MatDesktop bleibt Teil davon (Schritt 1).
  Der Stand in MatDesign wird als eigener Commit dort geführt, der Status dieses Pakets in MatBiz `next`.
- Unter macOS gehören Nebenfenster ins Menü „Fenster" von `MatAppMenu` (prüfen: ob MatDesktop das schon kann).
- Die Datenpalette ist eine Sache von MatDesign (Tokens), nicht von MatBiz: keine Farbe in diesem Repo.
