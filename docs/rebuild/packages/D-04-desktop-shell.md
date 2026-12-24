---
id: D-04
title: Shell aus den Modulen des Servers, „Heute"
phase: D
lane: desktop
repo: MatBizDesktop
size: M
depends: [D-02, K-13, K-18]
status: fertig
---

# D-04 · Shell aus den Modulen des Servers, „Heute"

## Ziel

Das Fenster bekommt seine Seitenleiste aus dem, was der Server nennt: Gruppen „Verkauf", „Ware", „Finanzen", darin die Einträge der
eingeschalteten Module. Ein ausgeschaltetes Modul hat keinen Eintrag, ein Modul ohne eigene Seite im Client öffnet seine Seite im
Browser. Dazu kommen die Startseite „Heute" und die Suche. Danach hängt jedes fachliche Paket nur noch seine Seiten in dieses Gerüst.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md` (Repo MatBiz), Abschnitte 4.1, 4.2, 5.5, 7.
- Pakete des Servers: K-16 (`GET me`: `modules` mit `id`, `name`, `area`, `icon`, `order`), K-11 (`GET /api/apps/v1/menu` → `MenuDto` mit
  `Top`, `Groups`, `Manage`; `MenuItemDto(Key, Title, Href, Icon, ModuleId, Badge, Children)`), K-18 (`GET /api/apps/v1/home?period=` →
  `HomeDto`, Arten von `TileDto`), K-17 (`GET /api/apps/v1/todos`), K-13 (`GET /api/apps/v1/search?q=`, Seite `/Open/{type}/{id}`).
- Mockups `docs/rebuild/mockups/08-desktop-windows.html` und `09-desktop-mac.html` (Maße im `<style>` oben: Titelleiste 68, Seitenleiste
  248, Einträge 34 hoch, Gruppentitel 12 px gedämpft, Zähler als Pille) und `01-heute.html` (Inhalt von „Heute" im Web).
- MatBillDesktop (`origin/dev`, nur lesend über `git -C ../ThixBill show origin/dev:<Pfad>`):
  - `src/MatBill/Controls/BillSidebar.cs` (von Hand gebaute Seitenleiste: `Navigate`, `AboutRequested`, `FoldChanged`, Fußzeilen, Schiene),
  - `src/MatBill/MainWindow.axaml(.cs)` (`ShowSection`, Verlauf `_history`, Seiten als `Lazy`, Tasten),
  - `src/MatBill/Pages/OverviewPage.cs` und `Controls/StatePill.cs` (`StatTile`, `Tone`), `Controls/OpenInMatBill.cs` (Knopf, der die
    Seite des Servers im Browser öffnet; Test `tests/MatBill.UiTests/OpenInMatBillTests.cs`), `Controls/PageFrame.cs`.
- MatDesign (`origin/dev`): `src/MatDesktop/Controls/MatNav.cs` (`OpenWidth` 248, `NarrowWidth` 210, `RailWidth` 68, `NarrowWindow` 900,
  `Foot`, `ItemInvoked`; kennt am 13.12.2026 keine Gruppen), `MatTitleBar.cs` (`MacTrafficLights` 92), `docs/DESKTOP.md` (Abschnitt 2).
  Paket U-05, falls fertig: `MatNavModel`, `MatNavSection`, `MatNavEntry`, `MatNav.Model`, `EntryInvoked`, `SetBadge`, `MatStatTile`.

## Umfang

1. **Modell der Navigation** in `src/MatBiz.Core/Business/Navigation.cs`: `NavEntry` (`Key`, `ModuleId`, `Area`, `Label`, `Icon`, `Right`,
   `Order`, `WebHref`, `OpensInBrowser`, `Badge`) und `NavModel.Build(me, menu)`. Das ist reine Logik ohne Avalonia und wird ohne Fenster
   getestet. Sichtbar ist ein Eintrag nur, wenn sein Modul in `me.modules` steht; Rechte und Reihenfolge kommen vom Server.
2. **Woher die Einträge kommen:** Beantwortet der Server `GET menu` (K-11), gilt dessen `MenuDto`: Gruppen, Einträge, Titel (schon in
   der Sprache der Person und mit den Begriffen der Branche) und Zähler; `Href` ist die Adresse im Web. `Top` und `Groups` werden
   gezeigt, `Manage` nicht (Module, Einstellungen und Verbindungen des Servers bleiben im Web). Antwortet `menu` mit 404, gilt der
   Rückfall: `me.modules` nach `area` und `order`, dazu die Tabelle `ClientModules` mit den Einträgen des Mockups: `contacts` → Kunden;
   `sales` → Angebote, Aufträge; `invoicing` → Rechnungen; `items` → Artikel; `stock` → Lager; `purchasing` → Einkauf; `channels` →
   Vertriebskanäle; `payments` → Zahlungen; `tax` → Steuer; `reports` → Auswertungen.
3. **Seiten anmelden:** `PageRegistry.Register(key, Func<Control> page)` in `src/MatBiz`; der Schlüssel ist `MenuItemDto.Key` bzw. der
   Schlüssel aus `ClientModules`. D-05 bis D-07 melden ihre Seiten an. Ein Eintrag ohne angemeldete Seite bekommt `OpensInBrowser`: Er
   trägt rechts das Zeichen für „extern" und öffnet `<Server><Href>` im Standardbrowser (Vorbild `OpenInMatBill`; ohne `Href` aus dem
   Menü `<Server>/<ModuleId>`, prüfen: ob jedes Modul unter seiner Id eine Startseite hat). So ist jedes eingeschaltete Modul erreichbar.
4. **Seitenleiste:** Mit U-05 in der MatDesktop-Kopie wird `NavModel` zu einem `MatNavModel` (`MatNavSection` je Bereich, `Bottom` mit
   „Verbindungen" und „Einstellungen") und `MatNav` zeichnet. Ohne U-05 entsteht `Controls/BizSidebar.cs` nach `BillSidebar.cs` mit
   derselben Gestalt: oben „Heute", „Aufgaben" (nur wenn das Menü den Eintrag nennt) und „Suche"; dann je Bereich ein Gruppentitel und seine
   Einträge mit Zähler; unten Linie, „Verbindungen", „Einstellungen", Linie, der Fuß (Zustandszeilen aus D-03, falls vorhanden, und
   „Version 0.1.0 · nightly", öffnet „Über") und der Knopf zum Einklappen. Der aktuelle Eintrag ist eine Tönung im Akzent, kein Balken.
   Schiene 68 mit Strg/⌘+B, 210 breit unter 900 px Fensterbreite; in der Schiene wird der Gruppentitel zur Linie und der Zähler zum Punkt.
5. **Seitenwechsel** in `MainWindow`: `Show(key)`, Verlauf mit „Zurück" (Alt+←, macOS ⌘+[), Seiten einmal bauen und behalten (`Lazy`), bei
   `Session.Changed` das Modell neu bauen. Verschwindet der Eintrag der offenen Seite (Modul ausgeschaltet, Firma gewechselt), geht das
   Fenster auf „Heute" und sagt in einer `InfoBar`, dass das Modul für diese Firma aus ist.
6. **„Heute"** (`Pages/TodayPage.cs` nach `OverviewPage.cs`): Kopf aus `HomeDto.Greeting` und `Date`, Umschalter Woche/Monat/Quartal/Jahr
   (`period`), Kacheln und die Liste „Zu erledigen" (`HomeDto.Todos`) mit einer Aktion je Zeile. `KpiTile` wird eine `StatTile` (Wert,
   Veränderung, Pille), `ListTile` eine kurze Tabelle, `MeterTile` Balkenzeilen; `ChartTile` zeigt bis zum Diagramm-Baustein in
   MatDesktop (X-07) nur Titel und die letzte Zahl der ersten Reihe. Die Werte kommen fertig formatiert vom Server; der Client rechnet nichts.
   Ein Klick führt zur angemeldeten Seite, sonst über `Href` in den Browser. Antwortet `home` mit 404, zeigt die Seite Begrüßung, Firma
   und die Schnellzugriffe der angemeldeten Seiten.
7. **„Aufgaben"** ist ein Eintrag aus `MenuDto.Top` (K-17 meldet ihn an) mit dem Zähler des Servers. Eine eigene Seite bekommt er hier
   nicht: Er öffnet `<Server>/todos` im Browser. Auf „Heute" lässt sich ein Punkt mit „Erledigt" schließen (`POST todos/{id}/close`).
8. **Suche** (`Pages/SearchPage.cs`): ein Feld, Treffer in Gruppen je Art, Eingabe öffnet den ersten Treffer. Online fragt sie
   `GET search?q=` (`SearchResultDto` mit `Groups`); ohne Netz oder bei 404 nimmt sie `Cache.Search` aus D-03, falls vorhanden. Ein Treffer
   ohne Seite im Client öffnet `<Server>/Open/<type>/<id>`. Strg/⌘+F setzt den Fokus ins Feld. Treffer sind Datensätze, keine Befehle.
9. **macOS:** `MatAppMenu` bleibt wie in D-01; die Marke beginnt nach 92 px, es gibt keine Fensterknöpfe. Tastenkürzel nennen ⌘ statt Strg.
10. `Snapshot`: Hauptfenster „Heute" aus `SampleCompany` (D-02; Firma Klangwerk HiFi GmbH, Module wie im Mockup), einmal mit Schiene,
    einmal mit nur zwei Modulen, die Suche mit Treffern; je hell und dunkel. `SampleCompany` und `FakeMatBiz` bekommen dafür `menu`,
    `home`, `todos/{id}/close` und `search`; jeder dieser Endpunkte lässt sich im Fake abschalten (404), um den Rückfall zu prüfen.

### Dienste (Business)

- `NavModel.Build(me, menu)` → Bereiche mit `NavEntry`; `ShellService`: `MenuAsync()`, `HomeAsync(period)`, `CloseTodoAsync(id)`,
  `SearchAsync(text)`, `WebUrlOf(href)`, `WebUrlOf(type, id)`. Die DTOs sind die aus `MatBiz.Contracts`.

### Schnittstellen

| | |
|---|---|
| Seiten | „Heute", „Suche", dazu die Plätze für alle angemeldeten Seiten |
| API (genutzt) | `GET /api/apps/v1/me`, `GET menu`, `GET home?period=`, `POST todos/{id}/close`, `GET search?q=` |
| Tasten | Strg/⌘+B Seitenleiste einklappen · Strg/⌘+F Suche · Alt+← zurück · Strg/⌘+, Einstellungen (macOS über das Programmmenü) |
| Für spätere Pakete | `PageRegistry.Register`, `NavEntry.Badge` (`Func<int?>`), `MainWindow.Show(key)`, `Ui.MainOf(control)` |

## Nicht im Umfang

- Listen- und Formularseiten: D-05 (Kontakte, Artikel), D-06 (Belege), D-07 (Lager, Einkauf). Eigene Zähler füllen diese Pakete.
- Seiten für Zahlungen, Steuer, Auswertungen, Vertriebskanäle und die Erweiterungen: kein Paket in diesem Abschnitt; sie öffnen im Browser
  (eine Seite „Auswertungen" im Client bringt später X-07).
- Module ein- und ausschalten, Branche wählen: nur im Web (K-05, K-06). Der Client zeigt den Zustand, er ändert ihn nicht.
- Navigation mit Gruppen, Seitenrahmen und Kennzahl-Kachel als Bausteine von MatDesktop: U-05. Diagramme im Client
  (`MatChart` in MatDesktop, `ChartTile` als Diagramm, eine Seite „Auswertungen"): X-07.
- Geräte-Anmeldung: D-02. Zustand „ohne Netz": D-03. Hinweise am Bildschirmrand bei neuen Benachrichtigungen: D-08.
- Mehrere Fenster (ARCHITECTURE 7): X-07; sie entstehen hier nicht.

## Fertig, wenn

- [ ] `NavigationTests.The_sidebar_shows_exactly_the_enabled_modules_in_their_groups`: `me` und `menu` des Mockups ergeben Verkauf
      (Kunden, Angebote, Aufträge, Rechnungen), Ware (Artikel, Lager, Einkauf, Vertriebskanäle), Finanzen (Zahlungen, Steuer, Auswertungen).
- [ ] `NavigationTests.Without_the_menu_endpoint_the_modules_of_me_build_the_same_sidebar` (Rückfall über `ClientModules`).
- [ ] `NavigationTests.A_module_that_is_off_has_no_entry_and_an_empty_group_no_title`.
- [ ] `NavigationTests.A_module_without_a_page_in_the_client_opens_in_the_browser` (die Adresse ist `<Server><Href>`, kein Test startet
      einen Browser).
- [ ] UI-Test `Switching_the_company_rebuilds_the_sidebar_and_leaves_a_page_that_is_gone`.
- [ ] UI-Test `The_rail_keeps_every_entry_reachable`: 68 breit, Einträge mit Tooltip, kein Gruppentitel; unter 900 px ist sie 210 breit.
- [ ] UI-Test `Today_greets_and_lists_what_needs_doing` und `Today_without_the_endpoint_shows_no_empty_cards`.
- [ ] UI-Test `A_todo_is_closed_on_today_and_leaves_the_list`.
- [ ] UI-Test `The_search_finds_records_and_enter_opens_the_first_hit`; ohne Treffer steht ein Satz da, keine leere Fläche.
- [ ] `No_window_writes_a_colour_of_its_own` ist grün; alle Texte der Oberfläche sind deutsch in Satzschreibung, keine Befehlspalette.
- [ ] Neue Bilder in `docs/images` (hell und dunkel), `--self-test` öffnet jedes Fenster, Build ohne Warnung, `CLAUDE.md` nachgeführt.

## Hinweise

- Der Server bestimmt, **was** sichtbar ist; der Client hat trotzdem Code je Modul (seine Seiten). `NavModel` ist die eine Stelle, die
  beides zusammenführt. Keine Seite prüft selbst, ob ihr Modul an ist; sie fragt `Session.Can` und `Session.Has` für einzelne Funktionen.
- Dieses Paket hängt an D-02 (und damit an K-16), an K-13 (`search`) und an K-18 (`home`); beide Endpunkte sind also da. `menu` (K-11)
  und `todos` (K-17) stehen nicht in `depends`; antwortet ein Server sie mit 404 (ältere Version), gilt der beschriebene Rückfall. Eine
  eigene Seite „Aufgaben" im Client ist ein späterer Vorschlag.
- Ein Steuerelement darf in Avalonia nur einen Elternteil haben: Einträge und Gruppen einmal bauen und die Sichtbarkeit schalten, wenn
  sich das Modell ändert, oder die Liste ganz neu bauen; nie dasselbe Objekt in zwei Panels hängen.
- Die Mockups zeichnen im Client keine Suche. Sie ist hier ein Eintrag der Seitenleiste mit eigener Seite, damit sie auch in der Schiene
  erreichbar ist und die Titelleiste der Firmenwahl gehört.
- `--snapshot` zeigt unter macOS keine Ampel; das Bild `mockups/png/09-desktop-mac.png` ist die Vorgabe für die Abstände.
- Laufen D-03 und D-04 gleichzeitig, fassen beide den Fuß der Seitenleiste an: D-03 liefert das Steuerelement `SyncStateRows`, dieses
  Paket den Platz dafür (`Foot`). Wer später zusammenführt, behält beide.

## Umsetzung

- **Menü:** `NavModel.Build(me, menu, hasPage)` baut die Einträge aus `GET menu`, ohne den Endpunkt aus `me.modules` und der Tabelle
  `ClientModules` mit denselben Schlüsseln, Symbolen und Adressen. Was nicht in `me.modules` steht, erscheint nicht. Das letzte Menü liegt
  im Cache, ein Start ohne Server zeigt es wieder. Nur ein 404 mit dem Fehlercode von MatBiz gilt als „gibt es hier nicht“; bei jedem anderen
  bleiben Menü und Zahlen stehen.
- **Seiten:** `PageRegistry.Register(key, page, badge…)` für einen Eintrag, `RegisterRecord(type, key, page)` für einen Datensatz. Ohne Seite
  öffnet sich der Browser. Das Fenster baut eine Seite einmal und behält sie bis zum Wechsel der Firma. Fehlt die offene Seite in der neuen
  Firma, geht das Fenster auf „Heute“ und sagt: „‚Lager‘ steht dir in … nicht zur Verfügung.“ Ob das Modul aus ist oder ein Recht fehlt,
  unterscheidet der Client nicht. Kennt er das Menü der Firma noch nicht, wartet er darauf.
- **Browser:** Hat die Person mehrere Firmen, öffnet der Client `<Server>/Company/Open/<Firma>?returnUrl=<Pfad>`, damit die Seite in seiner
  Firma aufgeht; bei einer Firma bleibt es `<Server><Href>`. Die Adresse ist mit diesem Paket am Server dazugekommen. Ein Aufruf, den eine fremde
  Website auslöst (`Sec-Fetch-Site: cross-site`), wechselt nichts und führt auf „/“.
- **„Heute“ und „Suche“** fragen über `ShellService`; `AnswerState` trennt „gibt es dort nicht“, „nicht erreicht“ und „gehört zur Firma
  davor“. Unbekannte Kacheln werden ausgelassen, Diagramme zeigen bis X-07 ihren letzten Wert. Die Suche fragt `GET search?q=…&perType=50`; ab
  50 Treffern einer Art steht „50+“. „Keine Treffer“ steht nur da, wenn der Server oder ohne Netz der Cache das geantwortet hat; sonst sagt ein Satz,
  dass der Server nicht antwortet, und Enter oder die wiederkehrende Verbindung fragt neu. Aufgaben listet die Suche nicht.
- **„Erledigt“** geht über `Records` und nur mit Verbindung. `RecordPaths` hat dafür `Actions`: Belege haben `actions/`, Aufgaben nichts. Ein zweiter
  Druck innerhalb der Doppelklickzeit und ein gehaltenes Enter schließen keinen weiteren Punkt.
- **Abweichungen:** kleinste Fensterbreite 860 statt 960, sonst wäre das 210 px breite Menü nie zu sehen. Das Zeichen „extern“ setzt der
  Client selbst in den Eintrag, MatDesktop hat dafür noch keine Eigenschaft. „Aufgaben“ öffnet `/Todos`, die Adresse aus dem Menü.
- **Offen:** Die Schlüssel von `channels` und `tax` sind angenommen, bis der Server diese Module hat.
  Führt die Anmeldung im Browser über MatIdentity auf einer fremden Domain, kommt der Rückweg als `cross-site` an und endet auf „/“.
- **Für D-05 bis D-07:** Schlüssel `contacts.Menu.Customers`, `items.Menu.Items`, `sales.Menu.Quotes`, `invoicing.Menu.Invoices`,
  `stock.Menu.Stock`, `purchasing.Menu.Orders`. Belege nutzen den Vorgabewert `actions/`, andere Datensätze `Actions: ""`.

## Nachtrag

Korrekturen nach der zweiten Durchsicht, Branch `wp/D-04-nachtrag` in beiden Repos.

**Client**

- **Enter in der Suche** fragt den Server auch dann, wenn der Abgleich ihn für weg hält (`ShellService.SearchAsync(…, isAsked: true)`), wie es der Satz
  auf der Seite sagt. Hat der Computer selbst Treffer, öffnet Enter den ersten davon, ohne zu warten. Antwortet der Server, erfährt es der Abgleich sofort.
  Beim Tippen bleibt es dabei: Ein Server, der weg ist, wird nicht gefragt.
- **Zweiter Druck auf „Erledigt“:** Gesperrt sind nur noch die Punkte, die gerade nachgerückt sind, und nur für die Zeit eines Doppelklicks ab dem
  Nachrücken. Ein ignorierter Druck verlängert die Sperre nicht, ein Druck auf eine andere Zeile zählt immer.
- **Menü nach dem Wechsel der Firma:** Das gemerkte Menü gilt nicht mehr als Antwort des Servers. „… steht dir nicht zur Verfügung“ kommt erst, wenn der
  Server geantwortet hat oder nicht erreichbar ist; im zweiten Fall gilt das gemerkte Menü.
- **Tastatur:** Geht ein „Erledigt“ mit dem Fokus aus (Aufruf unterwegs, Server weg), kommt der Fokus zum Knopf desselben Punkts zurück, sobald er
  wieder an ist. Wer inzwischen woanders ist, bleibt dort.

**Server**

- **Ein Formular gehört zu seiner Firma** (`src/MatBiz/Platform/FormCompany.cs`). Die Firma steckt im Antiforgery-Token
  (`IAntiforgeryAdditionalDataProvider`), den jedes POST-Formular und jedes Skript ohnehin mitschickt; keine Seite und kein Skript tut etwas dafür. Die
  Middleware `FormCompanyGuard` vergleicht sie vor den Sperren für Modul und Recht mit der Firma der Anfrage. Passt sie nicht, wird nichts gespeichert:
  Seite `/OtherCompany` mit 409, ein Satz mit dem Namen der Firma und ein Knopf. Skripte (`Accept: application/json`) bekommen `409 other_company`,
  der Belegkopf zeigt den Satz als Meldung.
- **Eingaben bleiben erhalten:** Die Seite trägt alle Felder verborgen weiter. Der Knopf schickt sie an `/Company/Resume`, das die Firma wechselt und mit
  307 an die ursprüngliche Adresse weiterreicht; dort wird gespeichert wie sonst. „Zurück“ im Browser taugt dafür nicht, weil die Seiten `no-store` sind.
  Dateien kann kein Browser noch einmal schicken: Die Seite nennt die fehlende Datei am Feld und behält den Rest. Eine Seite mit einer
  **freiwilligen** Datei muss das selbst sagen, sonst speichert sie ohne sie; heute gibt es keine.
- **Alte Tabs** (Token ohne Firma, vor dem Update geöffnet): Wer nur eine Firma hat, merkt nichts. Bei mehreren fragt die Seite, ob es in der offenen Firma
  weitergehen soll; die Eingaben bleiben auch dann erhalten. Das ist harmlos und verhindert genau den Fehler, um den es geht.
- **Ohne Firma** arbeiten Anmeldung, Konto, Einrichtung, Firmenwechsel, öffentliche Freigaben, Sicherung, Verbindungen, Firmen- und
  Benutzerverwaltung und Sicherheit
  (Liste `FormCompanyGuard.WithoutCompany`). API-Aufrufe mit Schlüssel haben kein Token und bleiben, wie sie sind.
- **Service Worker:** Bei `/Company/Open` löscht er die behaltenen Seiten erst, wenn der Server umgeleitet hat. Ohne Netz kommt `/Offline`, die Seiten bleiben.
  Ob die Firma dabei wirklich gewechselt hat, sieht er nicht; er löscht auch, wenn sie schon offen war.
- **`/Company/Open` hinterlässt keine Spur:** Der Merker „zuletzt benutzt“ steht nicht mehr im Protokoll und nicht im Änderungsfeed. Ist die Firma schon offen,
  wird gar nichts geschrieben.
- **NUL-Zeichen** in Abfrage oder Formularfeld (`q=%00`) ergeben 400 statt 500, bei der API `invalid_value` (`src/MatBiz.Web/Hosting/NulGuard.cs`).
  Ein `\u0000` im JSON-Körper ist davon nicht erfasst.
