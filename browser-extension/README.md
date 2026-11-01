# MatBiz – Browser-Erweiterung

Die Erweiterung bedient die Vertriebskanäle **ohne API**: Kleinanzeigen, Audio-Markt und HiFi-Forum. Shopify und eBay gleicht
MatBiz selbst ab.

Was sie tut:

- zeigt pro Kanal, was zu tun ist: **Beenden**, **Einstellen**, **Ändern** (aus `GET /api/v1/channels/tasks`),
- füllt das Anzeigenformular der Seite mit Titel, Preis, Beschreibung und Bildern aus MatBiz,
- meldet an MatBiz zurück: *ist online*, *ist geändert*, *ist gelöscht*, *verkauft*,
- legt neue Angebote an („Artikel anbieten“),
- kopiert Titel und Text (für das HiFi-Forum auch als BBCode) in die Zwischenablage.

**Abgeschickt wird immer von Ihnen.** Die Erweiterung klickt nie auf „Anzeige aufgeben“, „Speichern“ oder „Antworten“.

## Installation

1. In Chrome (oder Edge) `chrome://extensions` öffnen.
2. Oben rechts den **Entwicklermodus** einschalten.
3. **Entpackte Erweiterung laden** und den Ordner `browser-extension` auswählen.
4. Das MatBiz-Symbol an die Symbolleiste anheften (Puzzle-Symbol › Stecknadel).

Nach einem Update des Ordners in `chrome://extensions` bei MatBiz auf „Neu laden“ klicken.

## Einrichtung

1. In MatBiz unter **Administration › API-Schlüssel** einen Schlüssel anlegen mit den Rechten
   `channels.read`, `channels.write` und `products.read`. Der Schlüssel beginnt mit `mbk_`.
2. In der Erweiterung **Einstellungen** öffnen (Rechtsklick auf das Symbol › Optionen, oder im Popup unten).
3. MatBiz-Adresse eintragen (z. B. `https://matbiz.example.de`, lokal auch `http://localhost:2501`) und den Schlüssel.
4. **Verbindung prüfen** klicken. Chrome fragt einmal, ob die Erweiterung auf diese Adresse zugreifen darf – erlauben.
   Danach erscheinen die Vertriebskanäle aus MatBiz.

Unverschlüsseltes `http` geht nur im eigenen Netz (`localhost`, `192.168.…`, `10.…`, `*.local`); über das Internet bitte `https` verwenden.

In MatBiz muss der jeweilige Kanal eingeschaltet sein (Modul „Vertriebskanäle“).

## Täglicher Ablauf

1. Seite des Kanals öffnen (z. B. Kleinanzeigen) und auf das MatBiz-Symbol klicken. Der Kanal wird an der Adresse des
   Tabs erkannt; auf anderen Seiten zeigt das Popup die Aufgaben aller drei Kanäle, oben lässt sich der Kanal wählen.
2. **Beenden** (steht oben, weil verkaufte Einzelstücke zuerst offline müssen): „Anzeige öffnen“, auf der Seite löschen,
   dann „Ist gelöscht“.
3. **Einstellen**: auf der Seite „Anzeige aufgeben“ die Kategorie wählen, dann im Popup „Formular ausfüllen“. Titel,
   Preis, Beschreibung und Bilder werden eingetragen. Alles prüfen, selbst absenden. Auf der Seite der fertigen Anzeige
   „Ist online“ klicken – Adresse und Anzeigen-Nummer sind dann schon eingetragen – und „Online melden“.
4. **Ändern**: die Bearbeiten-Seite der Anzeige öffnen, „Formular ausfüllen“ (ohne Bilder), prüfen, speichern, dann
   „Ist geändert“.
5. **Verkauft melden**: aktive Anzeige suchen, „Verkauft“, Preis prüfen, optional Käufer, „Verkauf melden“. MatBiz beendet
   die übrigen Angebote des Artikels und legt einen Auftrag an.
6. **Artikel anbieten**: Artikel suchen und „Auf … anbieten“. Das Angebot erscheint danach unter „Einstellen“.

„Text kopieren“ funktioniert immer, auch wenn das Ausfüllen auf einer Seite nicht klappt.

### Was je Seite ausgefüllt wird

| Seite | Titel | Preis | Beschreibung | Bilder |
| --- | --- | --- | --- | --- |
| Kleinanzeigen | max. 65 Zeichen, zuletzt gesetzt | ganze Euro, Preisart Festpreis | Text, max. 4000 Zeichen | bis 20, nur beim Einstellen |
| Audio-Markt | Felder werden anhand ihrer Beschriftung gesucht | mit Cent | Text | wenn ein Bild-Upload gefunden wird |
| HiFi-Forum | Thementitel | steht im Text | BBCode (`[b]`, `[list]`) | **von Hand** im Forum hochladen |

Die Kategorie wählen Sie auf der Seite selbst; ist in MatBiz eine Kanal-Kategorie hinterlegt, zeigt das Popup sie an.

## Datenschutz

- Adresse und API-Schlüssel liegen nur im lokalen Speicher des Browsers (`chrome.storage.local`), nicht in der Cloud-Synchronisierung.
- Die Erweiterung spricht nur mit der eingetragenen MatBiz-Adresse und mit www.kleinanzeigen.de, www.audio-markt.de und
  www.hifi-forum.de. Es gibt keine Statistik, kein Tracking und keinen nachgeladenen Code.
- Nur der Hintergrunddienst der Erweiterung ruft MatBiz auf; die Skripte auf den Seiten sehen den Schlüssel nie und
  erhalten nur die Anzeigendaten, die Sie mit „Formular ausfüllen“ schicken.

## Grenzen

- Die Formulare der Seiten können sich jederzeit ändern. Für Kleinanzeigen sind die Felder bekannt (Stand 2026); fehlt
  eines, sucht die Erweiterung das Feld anhand von Name, Platzhalter und Beschriftung. Für Audio-Markt und HiFi-Forum
  wird immer so gesucht. Das Popup meldet, was ausgefüllt wurde und was von Hand nötig ist.
- Kategorie, Versand, Kontaktdaten und weitere Merkmale der Seiten werden nicht ausgefüllt.
- Sie schicken jedes Formular selbst ab.
- Im HiFi-Forum müssen Bilder von Hand hochgeladen werden (die Bilder in MatBiz sind nur mit Schlüssel abrufbar).

## Entwicklung

Reines JavaScript ohne Build und ohne Abhängigkeiten.

```
node tools/make-icons.js   # erzeugt icons/icon16|32|48|128.png
node tools/check.js        # prüft Manifest, Dateien, Syntax, kein eval/Inline-Skript
```

| Datei | Aufgabe |
| --- | --- |
| `manifest.json` | Manifest V3 |
| `background.js` | einziger Ort mit API-Aufrufen (Nachrichten `api` und `images`) |
| `popup.*` | Aufgabenliste, Ausfüllen, Rückmeldungen |
| `options.*` | Adresse, Schlüssel, Zugriffserlaubnis, Verbindungstest |
| `shared/format.js` | Kanäle, Preisformat, BBCode, Anzeigen-Nummer aus der Adresse |
| `content/common.js` | Werte setzen (auch in React-Formularen), Dateien anhängen, Feldsuche, Hinweis auf der Seite |
| `content/*.js` | Ausfüllen je Seite |
