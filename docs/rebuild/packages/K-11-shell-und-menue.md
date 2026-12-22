---
id: K-11
title: Shell und Menü aus den Modulen
phase: K
lane: server
repo: MatBiz
size: M
depends: [F-05, K-04, K-05]
status: fertig
---

# K-11 · Shell und Menü aus den Modulen

## Ziel

Das Menü entsteht als Daten aus den Manifesten der Module, die in der Firma eingeschaltet sind und für die der Angemeldete ein Recht hat,
geordnet nach den Bereichen Verkauf, Ware, Finanzen, Betrieb. Dazu kommen der Wechsel der Firma, die Suche in der Kopfzeile, das Menü
„Neu" und der Kontoblock am Fuß des Menüs, alles nach den Shell-Regeln von MatUi. Danach hat jede Seite ihren Rahmen, und ein
ausgeschaltetes Modul ist aus dem Menü verschwunden.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 (`Area`, Menü im Manifest), 4.2 und 6; Mockups `docs/rebuild/mockups/01-heute.html`
  und `02-module.html` (Menü mit Firma, Bereichen, Zählern; Kopfzeile mit Suche und „Neu").
- MatDesign, Stand `origin/dev`: `docs/ADOPTING.md`, Tabelle zur Shell (`SHELL-01` bis `SHELL-20`: Menü, Fuß mit Benutzer, Umschalter
  `SHELL-15`, Hauptaktion in der Kopfzeile `SHELL-17`, Suche `SHELL-20`), `docs/RAZOR.md` (`UiHtml`, `UiTexts`), `src/MatDesign.Core/RuleBook.cs`.
- Branch `gen2`: `src/MatBiz.Web/Layout/Shell.cs` (`ShellModel`, `ShellFactory.WorkMenuAsync`, `BadgesAsync`, `UserMenu`),
  `src/MatBiz.Sdk/Ui/Nav.cs` (`NavBadge`, `NavItem`, `NavGroup`, `NavSet`, `Navigation.ActiveHref`), `src/MatBiz.Web/Pages/Shared/_Layout.cshtml`,
  `_Menu.cshtml`, `_MenuSwitcher.cshtml`, `_MenuSwitchPopup.cshtml` (Firmenwechsel als Formular-Knöpfe), `src/MatBiz.Sdk/Contracts/Contracts.cs` (`IMenuBadge`).
- MatDo, Stand `origin/dev`: `src/MatDo/Pages/Shared/_Layout.cshtml` und `_Menu.cshtml` (Shell eines Hosts um eine Razor-Klassenbibliothek).
- Pakete F-05 (`_Layout`, MatUi als Paket), K-05 (Manifest, Zustand je Firma), K-04 (Rechte), K-02 (Firmen des Kontos).

## Umfang

1. **Menü als Daten** in `src/MatBiz.Kernel/Shell/`: `MenuService.BuildAsync(ct)` liefert für den Handelnden (`IBizHost.Actor`) ein
   `MenuDto` mit drei Teilen. `Top`: Einträge des Kerns über den Bereichen („Heute"). `Groups`: je Bereich eine Gruppe in der festen
   Reihenfolge Verkauf, Ware, Finanzen, Betrieb, darin die Einträge der eingeschalteten Module nach `Order`; eine Gruppe ohne sichtbaren
   Eintrag entfällt. `Manage`: die Verwaltung am Ende („Module", „Verbindungen", „Einstellungen"). Ein Eintrag erscheint nur, wenn sein
   Modul an ist und der Handelnde das Recht des Eintrags hat. Untermenüs gehen eine Ebene tief (`SHELL-13`); ein Elternteil ohne sichtbares
   Kind entfällt. Titel sind Textschlüssel und werden über den Textkatalog aufgelöst, damit K-06 Begriffe einer Branche darüberlegen kann.
   Reihenfolge und Titel der Bereiche fragt der Dienst über die Naht `IMenuAreas` ab; die Umsetzung dieses Pakets liefert die feste Folge.
2. **Einträge des Kerns:** `KernelMenuEntry(Key, TitleKey, Page, Icon, Permission, Place, Order)` mit `Place` = `Top` oder `Manage`,
   angemeldet über `services.AddKernelMenuEntry(…)`. Dieses Paket meldet an: „Heute" (`/Index`), „Module" (`/Settings/Modules`, Seite aus
   K-06), „Verbindungen" (`/Settings/Connections`, Seite aus F-05, ausgebaut in C-04), „Einstellungen" (`/Settings`, Seite aus K-09). Der Host
   blendet einen Kerneintrag aus, solange es seine Razor-Seite nicht gibt (`IActionDescriptorCollectionProvider`); so hängt die
   Reihenfolge der Pakete nicht am Menü. Spätere Pakete (K-17 „Aufgaben") melden ihren Eintrag selbst an.
3. **Zähler am Eintrag** (`SHELL-14`, Port von `IMenuBadge` und `NavBadge`): ein Modul meldet `IMenuBadge` an (`string Href`,
   `Task<MenuBadge?> GetAsync(ct)`); Zahl über 99 als `99+`, Ton nach Bedeutung, Text für Vorleseprogramme. Nur sichtbare Einträge werden
   gefragt, ein Zähler, der scheitert, fehlt einfach. Ergebnisse gelten 30 Sekunden je Person und Firma.
4. **Menü „Neu":** Den Beitrag `Create(TitleKey, Href, Icon, Permission, Order)` mit dem Typ `CreateEntry` hat K-05 im Manifest
   angelegt; dieses Paket zeichnet ihn. In der Kopfzeile steht als Hauptaktion ein Symbolknopf in der Akzentfarbe, als letztes Element von
   `mat-topbar__actions` (`SHELL-17`), der ein `mat-menu` mit den erlaubten Einträgen öffnet. Ohne Eintrag kein Knopf.
5. **Rahmen im Host** (`src/MatBiz/Pages/Shared/`, dort liegt das `_Layout` aus F-05): Partials
   `_Menu.cshtml` (Port, mit `mat-nav__group`, `mat-nav__item`, `is-active`, `aria-current`; ersetzt das `_Menu.cshtml` aus F-05 mit
   dem einen Eintrag „Start"), `_CompanySwitch.cshtml`, `_Topbar.cshtml`,
   `_UserBlock.cshtml` und `ShellModel`/`ShellFactory` in `src/MatBiz/Shell/`. Der aktive Eintrag ist der mit der längsten Adresse, die
   der Pfad der Seite ist oder ihm vorangeht (Port von `Navigation.ActiveHref`). Die Brotkrumen setzt die Seite; fehlt die Angabe,
   stehen Bereich und Eintrag da.
6. **Firmenwechsel** (`SHELL-15`): unter dem Logo der Name der Firma mit ihrer Branche als zweiter Zeile. Hat das Konto mehrere Firmen,
   ist das der Umschalter `mat-nav__switch`: ein `mat-menu` mit einem Formular-Knopf je Firma (`role="menuitemradio"`, die aktuelle
   angehakt), der per `POST` wechselt und auf „Heute" leitet. Die Liste kommt aus `CompanyMemberService.ChoicesAsync` (K-02), der
   Wechsel ist `POST /Company/Switch` (K-02; in Generation 2 `POST /Account/Switch`). Bei einer Firma steht nur der Name da.
7. **Suche in der Kopfzeile** (`SHELL-20`): `<div class="mat-topbar__search">` um ein `mat-search` in `<form role="search" action="/Search">`
   mit dem Feld `q`, nach den Brotkrumen und vor den Symbolen; unter 640 px ein Symbolknopf. Eine Suche, keine Befehlspalette: kein
   Tastenkürzel mit Strg oder Cmd. Das Feld erscheint erst, wenn es die Seite `/Search` gibt; Seite und Vorschläge baut K-13.
8. **Kontoblock am Fuß** (`SHELL-03` bis `SHELL-06`): Benutzer mit Initialen, Name und Rolle öffnet ein Menü („Mein Konto", „Sicherheit",
   „Abmelden" als Formular-Knopf zuletzt; Adressen aus K-03: `/Account/Profile`, `/Account/Security`, `POST /Account/Logout`), daneben
   der Knopf für hell, dunkel oder System mit `data-theme-save-url` (`POST /Account/Theme`), darunter `MatBiz <Version>`. Der Avatar in
   der Kopfzeile der Mockups wird nicht gebaut.
9. `MenuApi.Map(RouteGroupBuilder)` in `src/MatBiz.Web/Api/Kernel/MenuApi.cs`; Texte der Shell in
   `src/MatBiz/Resources/Texts/host.de.json` und `host.en.json` (Schlüssel beginnen mit `host.`).

### Dienste (Business)

- `MenuService`: `BuildAsync(ct)` → `MenuDto`; `CreateEntriesAsync(ct)` → Liste von `CreateEntryDto`.
- `IMenuBadge` und `MenuBadge(Text, Tone, Label)` mit `Count(n)` und `Dot()`; `MenuBadge.Sum(...)` für ein geschlossenes Elternteil.
- `MenuPaths.ActiveHref(MenuDto menu, string path)` als reine Funktion.
- DTOs in `src/MatBiz.Contracts/Shell/`: `MenuDto(Top, Groups, Manage)`, `MenuGroupDto(Area, Title, Items)`,
  `MenuItemDto(Key, Title, Href, Icon, ModuleId, Badge, Children)`, `MenuBadgeDto`, `CreateEntryDto(Title, Href, Icon, ModuleId)`.
- Dieses Paket legt keine Tabelle an.

### Schnittstellen

| | |
|---|---|
| Seiten | keine eigene; Partials des Rahmens für jede Seite |
| API | `GET /api/apps/v1/menu` → `MenuDto` (dasselbe Menü für den Client; `Href` ist die Adresse im Web) |
| Rechte | keine eigenen; jeder Eintrag trägt das Recht seines Moduls |
| Ereignisse | keine |
| Erweiterungspunkte | Menü und `Create(…)` im Manifest, `AddKernelMenuEntry`, `IMenuBadge`, `IMenuAreas` |

## Nicht im Umfang

- `_Layout`, MatUi-Dateien, CSP, Akzent: F-05. Anmeldeseiten ohne Menü (`mat-auth`): K-03.
- Die Seiten „Module" (K-06), „Einstellungen" (K-09), „Heute" mit Kacheln (K-18), „Verbindungen" (F-05, C-04).
- Ergebnisseite und Vorschläge der Suche: K-13. Glocke und „Aufgaben": K-17. Begriffe einer Branche: K-06.
- Toolbar, Tabelle, Pager der Listen: K-12. Seitenleiste des Desktop-Clients: D-04 (liest `GET me`, K-16).
- Vom Benutzer umsortierbares Menü und eigene Menülinks (Generation 1): kein Paket.

## Fertig, wenn

- [x] `MenuTests.The_menu_shows_only_modules_that_are_on_and_entries_the_person_may_see` (zwei Testmodule, eines aus; ein Recht fehlt).
- [x] `Groups_follow_the_order_of_the_areas_and_an_empty_group_is_left_out`; `A_parent_without_a_visible_child_is_left_out`.
- [x] `The_longest_matching_address_is_the_active_item` und `A_count_above_99_reads_99_plus` (reine Tests).
- [x] `A_core_entry_without_its_page_is_hidden` und `A_badge_that_fails_does_not_break_the_menu`.
- [x] `Every_icon_a_menu_names_is_in_the_sprite` (Port von `Every_icon_the_core_and_the_modules_name_is_in_the_sprite` aus
      `tests/MatBiz.Tests/Contracts/ContractTests.cs`, Branch `gen2`).
- [x] Ein Modul ausschalten: Sein Eintrag, sein Zähler und seine „Neu"-Einträge fehlen beim nächsten Seitenaufruf und in `GET menu`.
- [x] Ende zu Ende (Rahmen aus F-06) bei 1280 px und bei 390 px: Menü über den Burger öffnen, Firma wechseln (zwei Firmen in den
      Testdaten), „Neu" öffnen, abmelden; kein waagerechtes Rollen, der Kontoblock bleibt erreichbar.
- [x] Im Rahmen steht kein Inline-Style und keine feste Farbe; die Seite besteht mit der CSP aus F-05.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- **Mockup gegen MatUi:** Die Mockups zeichnen „Neu" als Knopf mit Text, den Avatar oben rechts und „Module, Verbindungen,
  Einstellungen" am Fuß. Gebaut wird nach MatUi: Hauptaktion als Symbolknopf (`SHELL-17`), Benutzer am Fuß des Menüs (`SHELL-03`), die
  drei Verwaltungseinträge als letzte Gruppe des Menüs darüber. Ein eigenes Menü „Administration" mit Umschalter wie in Generation 2
  gibt es nicht; der Umschalter gehört der Firma.
- `MenuService` liegt im Kern und kennt kein `HttpContext`. So zeichnet später MatCloud (X-01) dasselbe Menü in seinem eigenen Rahmen.
- Der Rahmen wird auf jeder Seite gebaut: keine Abfrage je Eintrag. Zustand der Module und Rechte kommen aus dem, was K-04 und K-05
  ohnehin je Anfrage halten.
- In Generation 2 teilten sich Module eine Gruppe über denselben Titel. Jetzt bestimmt allein `Area` die Gruppe; ein Modul kann keine
  eigene Gruppe erfinden.
- Das Mockup `11-branche-handwerk.html` zeigt einen Bereich „Baustellen" zwischen Verkauf und Ware. Das ist kein fünfter Bereich,
  sondern „Betrieb" mit dem Begriff und der Reihenfolge der Branche Handwerk; beides setzt K-06 über `IMenuAreas`.
- Welche Einträge ein Modul zeigt („Kunden" unter Verkauf für das Modul Kontakte), entscheidet sein Manifest im Modulpaket, nicht die Shell.

### Stand nach dem Bau (fertig)

- **Menü als Daten:** `MenuService`, `MenuPaths`, `MenuBadge`, `IMenuBadge`, `IMenuAreas`, `KernelMenuEntry` in `src/MatBiz.Kernel/Shell/`,
  DTOs in `src/MatBiz.Contracts/Shell/` (Contracts 0.15.0). `MenuItemDto` hat über die Vorgabe hinaus `Also`: weitere Adressen, für die
  ein Eintrag steht, wenn kein anderer passt. „Einstellungen" steht so auch für `/Company/…`; eigene Menüeinträge für `/Company`,
  `/Settings/Companies` oder `/Settings/Numbers` gibt es nicht, dorthin führt die Seite „Einstellungen" (K-09).
- **Kerneinträge:** `KernelMenuEntry` hat zusätzlich `Condition` (ein `IMenuCondition`) für das, was ein Recht nicht sagt:
  „Verbindungen" nur für Verwalter (`AdministratorsOnly`), „Einstellungen" nur, wenn die Seite „Einstellungen" dem Handelnden einen
  Eintrag zeigt (`AnySettings`). „Module" (`kernel.modules.manage`) erscheint, sobald K-06 `/Settings/Modules` bringt. Ob es eine Seite
  gibt, fragt der Kern über `IMenuPages`; der Host setzt `RazorMenuPages` (Razor-Seiten außerhalb der Areas) ein.
- **Texte:** Titel der Kerneinträge und Bereiche in `kernel.*.json` (`kernel.Menu.*`, `kernel.Area.*`), damit auch ein anderer Host sie
  hat; der Rahmen in `host.*.json`. Das Menü spricht die Sprache des Handelnden (`BizActor.Language`). Die Startseite heißt „Heute".
- **Zähler:** `services.AddMenuBadge<T>()` (scoped); `MenuBadgeCache` hält Antworten 30 s je Person, Firma und Adresse; der Ton steht im
  JSON als Text (`"Warn"`).
- **Firma:** Mehrere Firmen (oder noch keine gewählt): Umschalter `mat-nav__switch` unter dem Logo, Popup am Ende der Seite. Eine Firma:
  ihr Name als Zeile unter „MatBiz". Die zweite Zeile (`ShellModel.CompanyLine`, die Branche) ist leer, bis K-06 sie setzt; bis dahin steht
  dort „Firma wechseln". Firmen und Rollen liest der Rahmen nur für eine angemeldete Browser-Sitzung (der Wechsel lebt in ihrem Cookie);
  scheitert die Datenbank dabei, zeichnet er sich ohne sie (Warnung im Log).
- **Kontoblock:** Rolle unter dem Namen ist „Administrator", sonst die Rollen in der Firma (`PeopleService.OwnRolesAsync`, neu, ohne
  Recht: die eigenen), sonst die Adresse. „Abmelden" ist das Formular `#shell-logout`. Jede Seite im Rahmen trägt damit ein
  Antiforgery-Feld (PageKit-Test angepasst).
- **Suche:** Das Feld kommt, sobald es `/Search` gibt (`data-autocomplete data-results-url="/Search"`); `data-search-url` ergänzt K-13.
- **„Neu":** Das Beispielmodul meldet „Neue Notiz" an (Test und E2E). Seiten, die in `TopActions` schon einen Textknopf
  `mat-btn--primary` haben, zeigen ihn vor „Neu"; die Kopfzeilen-Aktionen der Listen ordnet K-12.
- **API:** `MenuApi.Map` (`GET /api/apps/v1/menu`) mountet K-16; die Tests mounten sie über einen Startfilter (`ShellApp`).
- **Brotkrumen** ohne Angabe der Seite: Bereich, Elternteil, Eintrag, dann der Titel, wenn die Seite unter dem Eintrag liegt.
- **E2E** `tests/e2e/flows/12-shell.mjs`: legt beim ersten Lauf als Verwalter die zweite Firma „Klangwerk Studio GmbH" an, wechselt hin
  und zurück (Klangwerk bleibt die zuletzt genutzte Firma der späteren Flows) und meldet Lena über den Kontoblock ab. Weil die Seite
  jetzt weitere `input[name="Id"]` (Firmenwechsel) trägt, sucht `30-events.mjs` das Feld nur in `main`.
- Für spätere Pakete: K-17 meldet „Aufgaben" mit `AddKernelMenuEntry` an (`MenuPlace.Top`), K-06 ersetzt `IMenuAreas`
  (`services.Replace`) und füllt `CompanyLine`, K-13 bringt `/Search`, K-18 die Seite „Heute".
