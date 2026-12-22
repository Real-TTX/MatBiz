---
id: P-16
title: MatUi-Korrekturen aus der Bildprüfung
phase: P
lane: matui
repo: MatDesign
size: M
depends: [K-11]
status: vorschlag
---

# P-16 · MatUi-Korrekturen aus der Bildprüfung

## Ziel

Was die Bildprüfung von MatBiz am 22.12.2026 an MatUi 0.18.1 gefunden hat, ist in MatUi behoben. Danach hebt MatBiz `MatUiVersion` an und
nimmt die Notlösungen weg, die unten bei den Punkten stehen.

## Warum

Diese Fehler zeigen sich in MatBiz, haben ihre Ursache aber im gemeinsamen Baukasten und treffen jede App, die dieselben Bausteine nimmt.
R-04 hat sie in MatBiz deshalb nicht überschrieben (kein eigenes CSS gegen MatUi), sondern hier gesammelt.

## Grober Umfang

Kopfleiste und Menü

- **Brotkrumen ohne Link** (`matui.shell.css`, `.mat-crumbs li`): Das `li` ist ein Flex-Kasten, darum wirkt `text-overflow: ellipsis` nicht auf
  seinen Text, und ein `li` ohne Link hat gar kein `overflow`. Lange Teile werden mitten im Buchstaben abgeschnitten oder laufen in den nächsten.
  Lösung: jeder Teil kürzt sich mit „…"; auf dem Handy reichen der letzte und der vorletzte. MatBiz setzt so lange
  `<span class="mat-text-truncate">` um den Text (`_Topbar.cshtml`).
- **Brotkrumen: die offene Seite zuerst** (`matui.shell.css`, `.mat-crumbs li`): Alle Teile schrumpfen im Verhältnis ihrer Länge. Auf 390 px bleiben
  154 px, dort steht „Personen und R… / Re…" und „Personen und … / Pers…": Der Bereich behält den Platz, die offene Seite ist nicht zu erkennen.
  Lösung: `.mat-crumbs li:last-child { flex-shrink: 0; max-width: calc(100% - 44px - var(--mat-space-2)); }`. Der Bereich davor gibt nach, die
  offene Seite bleibt ganz, solange sie passt. Die 44 px braucht der Link davor bei Finger-Bedienung (`min-width: 44px`), sonst läuft er in den
  letzten Teil. An einer Seite mit MatUi 0.18.1 gemessen: „Rechte", „Personen", „Sicherung" und „Webhooks" stehen dann ganz da.
- **Kopf der Seite** (`.mat-page__head`): Titel und Knöpfe brechen nicht um, der Titel darf auf null schrumpfen (`min-width: 0`); lange Wörter laufen
  dann unter die Knöpfe. Lösung: der Kopf bricht um. MatBiz setzt `mat-flex-wrap` (`_Layout.cshtml`).
- **Text-Knöpfe in `mat-topbar__actions`**: Die Regel SHELL-17 erlaubt nur Symbole, aber nichts hält Text-Knöpfe auf; auf 390 px schieben sie
  Glocke und „+" aus dem Bild. Lösung: in der Prüfung von MatUi melden oder auf dem Handy auf das Symbol kürzen.
- **Firmenumschalter** (`.mat-switcher__name`, `--mat-nav-w: 236px`): Ein Name wie „Klangwerk HiFi GmbH" passt nicht, weil Symbol, Pfeil und
  Abstände viel davon nehmen. Lösung: zwei Zeilen erlauben oder die Abstände verkleinern; `small` darf nicht umbrechen. MatBiz setzt `title`
  auf beide Zeilen und `mat-text-truncate` auf die zweite.

Listen, Karten und Tabellen

- **Liste direkt in einer Karte** (`.mat-itemlist`): Sie malt eckige Ecken über die runden der Karte und eine zweite Linie über deren Rand. Tabellen
  haben dafür schon eine Regel. Lösung: dieselbe für `.mat-card > .mat-itemlist`. MatBiz setzt `mat-overflow-hidden` auf die Karte.
- **Aktionen am Ende einer Zeile** (`.mat-item__aside:has(> .mat-btn--icon)`): Der kleinere Abstand rechts gilt auch, wenn hinter dem
  Symbol-Knopf noch ein Schalter steht; Schalter stehen dann nicht untereinander. Lösung: nur, wenn der Symbol-Knopf das letzte Kind ist. MatBiz
  legt eine `mat-row` dazwischen (`Modules.cshtml`).
- **Kopf und erste Spalte**: Der Titel einer Karte beginnt 10 px weiter rechts als die erste Spalte der Tabelle darin. Lösung: Randzellen einer
  Tabelle direkt in der Karte nehmen den Abstand des Kopfs.
- **Kästchen in einer Tabellenzelle** (`.mat-check`): Es richtet sich oben aus (`align-items: flex-start`) und steht darum höher als der Text seiner
  Zeile, am Rechner 5 px, ebenso in der Tabellenkarte auf dem Handy. Lösung: in einer Zelle wie in `.mat-card__head` mittig, ohne Mindesthöhe
  und ohne Abstand des Kästchens. MatBiz setzt `mat-items-center` (`Rights.cshtml`).
- **Pille als Link in einer Zelle** (Finger-Bedienung): `a.mat-pill` bekommt 13 px Luft oben und unten und verliert ihre Form. Lösung: Pillen
  von der Regel ausnehmen.
- **Zeile mit Link in `mat-kv`** (Handy): `dt` und `dd` bekommen beide die Höhe für 44 px, auch wenn sie untereinander stehen; es bleibt ein Loch.
  Lösung: unter 600 px nur das `dd`.
- **Dichtes Tagesraster**: `mat-table--compact` verkleinert nur den Abstand oben und unten. Ein Monat mit 31 Tagen passt nicht auf 1360 px und
  zeigt nicht, dass er sich schieben lässt. Lösung: eine Variante mit 4 px Seitenabstand und fester erster Spalte. MatBiz braucht sie nicht
  mehr: Die Abwesenheiten stehen seit R-05 im Kalender von MatUi (`mat-schedule`).
- **Gefüllte Knöpfe in `mat-table__actions`** (Handy): Der Rand links ist um 12 px zurückgezogen, damit Symbol-Knöpfe mit dem Text der Karte
  beginnen. „Genehmigen" und „Ablehnen" (`mat-btn--primary`, `mat-btn--secondary`) stehen dadurch 12 px zu weit links. Lösung: nur zurückziehen,
  wenn der erste Knopf `mat-btn--ghost` ist.
- **`mat-col-2` auf sehr schmalen Geräten**: Unter 340 px hat das Raster eine Spalte, eine breite Kachel erzwingt trotzdem zwei.

Reiter, Meldungen und Felder

- **Aktiver Reiter** (`.mat-tabs`): Die Leiste lässt sich schieben, aber der offene Reiter wird nicht ins Bild geholt. Lösung: beim Start den
  aktiven Reiter in die Mitte schieben und den Rand ausblenden, an dem es weitergeht.
- **Meldung nach dem Speichern** (Handy): `.mat-toasts` liegt unter der Kopfleiste und verdeckt den Titel der Seite. Lösung: die Kopfleiste
  überdecken oder die Seite nach unten schieben.
- **Knopf, der wie ein Link aussieht** (fehlt): Der Titel einer Belegzeile ist ein Knopf (er speichert erst den Kopf), soll aber aussehen wie der
  Link einer Liste: Farbe `--mat-accent-text`, ohne Rand und Innenabstand, bündig mit dem Text darunter, auf dem Handy der Titel der Karte.
  `mat-btn--ghost` ist grau und eingerückt, eine Klasse `mat-link` gibt es nicht. Lösung: `mat-link` für `a` und `button` gleich, auf dem Handy
  in `mat-table__primary` wie dessen Link (Farbe des Titels, die Karte als Fläche). MatBiz hat bis dahin drei Zeilen in `app.css` (`.biz-link`,
  V-05); sie gehen, sobald MatUi das kann.
- **Auswahlfeld mit X** (`.mat-picker__clear`, Handy): Der Text der Auswahl (ein Artikel mit Nummer) läuft unter das X. `.mat-picker__value`
  hält mit `padding-right` Platz frei, schneidet aber erst am Rand des Innenabstands ab, und die Auslassungspunkte greifen in einem Flex-Kasten
  nicht auf den Text der Kinder. Lösung: `margin-right` statt `padding-right` (oder die Kinder mit `min-width: 0`, `overflow: hidden`,
  `text-overflow: ellipsis`).
- **Dateifeld** (`mat-field kind="file"`): Es schreibt immer `data-paste`; bei einer Sicherung steht dann „ein Bild lässt sich auch einfügen".
  Lösung: nur, wenn `accept` Bilder zulässt oder fehlt; dazu ein Text statt der Liste der Endungen. MatBiz schreibt das eine Feld von Hand
  (`Backup/Restore/Index.cshtml`).

Kalender (`mat-schedule`, seit R-05 die Abwesenheiten in `Areas/staff/Pages/Absences/Index.cshtml`)

- **Ein Tag ohne Tagesansicht**: Ein Klick auf einen Tag öffnet immer die Ansicht `day`. Steht sie nicht in `data-views`, passiert nichts.
  Lösung: dann die Liste (`agenda`) ab diesem Tag öffnen. MatBiz fängt den Klick so lange in `staff.js` ab.
- **Eigene Wörter je Kalender**: Die Texte (`data-sch-…`) liest das Skript nur an `<html>`; ein Kalender für Abwesenheiten heißt sonst „Termine".
  Lösung: zuerst am Kalender selbst lesen. MatBiz kopiert sie in `staff.js` auf `<html>`.
- **Drei Zeilen je Tag**: In der Monatsansicht stehen höchstens drei Einträge, der Rest hinter „+2". Lösung: die Zahl einstellbar machen.
- **„Tag 1 von 3" bricht um** (Handy, Liste und Tag): Die Spalte der Uhrzeit ist zu schmal für einen Eintrag über mehrere Tage. Lösung:
  `white-space: nowrap` und die Spalte so breit wie ihr Text.
- **„Wählen Sie"**: Der Hinweis der Jahresansicht (`yearHint`) siezt, der Rest des Bausteins duzt oder umgeht es.
- **Ein Tag ohne Uhrzeit**: `UiDates` schreibt nur Zeitpunkte; für ein `DateOnly` hat MatBiz eigene Funktionen (`StaffPaths.Day`).
  Lösung: `UiDates.Day(DateOnly)` in der Sprache der Seite.

## Abhängigkeiten

K-11 (der Rahmen von MatBiz, an dem man die Punkte sieht). Kein anderes Paket wartet darauf.

## Offene Fragen

- **Entscheidung des Inhabers:** Die Änderungen treffen jede App mit MatUi. Alle Apps gleich anheben oder erst MatBiz?
