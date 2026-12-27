---
id: C-06
title: Assistent über MatAi
phase: C
lane: server
repo: MatBiz
size: M
depends: [K-09, V-05, W-04, C-04]
status: in-arbeit
---

# C-06 · Assistent über MatAi

## Ziel

Die Erweiterung `assistant` nimmt Schreibarbeit ab, wenn die Installation mit MatAi oder einem anderen OpenAI-kompatiblen Dienst
verbunden ist (Fähigkeit `ai.openai`): Sie schlägt Texte für Angebote, Belege und Artikel vor und liest aus einer eingehenden Rechnung
ohne E-Rechnungsdaten die Felder heraus. Alles ist ein **Vorschlag**: Gespeichert wird erst, wenn ein Mensch übernimmt und selbst
speichert, und jede Übernahme steht im Audit-Log. Ohne Bindung ist vom Assistenten nichts zu sehen.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.4 und 9 (KI: immer nur Vorschlag); Mockup
  `docs/rebuild/mockups/07-verbindungen.html` (Karte MatAi: „Eingangsrechnungen lesen und vorbelegen", „Texte für Angebote und
  Mahnungen", „Immer nur ein Vorschlag, du bestätigst").
- Repo `MatDesign`, Stand `origin/dev`: `docs/PLATFORM.md`, Abschnitte „Capabilities" (Tabelle, Zeile `ai.openai`) und
  „`ai.openai` (version 1)" (virtuelle Modelle `default`, `fast`, `smart`, `vision`; Werte `MATAI_URL`, `MATAI_KEY`, `MATAI_MODEL`;
  Kopfzeile `X-MatAi-Tags`); `src/MatPlatform/MatBindings.cs` (`GetAsync`, `MatBinding`), `src/MatPlatform/MatCapabilities.cs`
  (`AiOpenAi`, Werte `url`, `key`, `model`).
- Repo `MatRoom`, Stand `origin/dev` (Vorlage für den Aufruf): `src/MatRoom/Services/Ai/ChatCompletionsClient.cs`,
  `Services/Ai/LenientJson.cs`, `Services/Ai/AiService.cs` (`RelayAsync`, `IsAvailableAsync`: so wird die Bindung gelesen, der Schlüssel
  nie geloggt), Test `tests/MatRoom.Tests/PlatformTests.cs`.
- Pakete V-05 (Beleg-Editor: Kopftext, Fußtext, Positionstext), V-02 (Artikelbeschreibung), W-04 (`IInvoiceRecognizer`,
  `ReadInvoiceDto`, Schritte 2 und 10), K-09 (Einstellungen), K-14 (Audit), K-15 (Dateien), C-04 (`IConnectionCard`).

## Umfang

1. **Naht zum Modell.** `IAiGateway` in `MatBiz.Kernel/Ai`: `IsAvailableAsync()` und `CompleteAsync(AiRequest)` mit `AiRequest`
   (virtuelles Modell, Systemtext, Nachrichten, optional Bilder, Höchstzahl Token, Zeitlimit, Marke für `X-MatAi-Tags`) und `AiResponse`
   (Text, Modell, verbrauchte Token). Die Umsetzung `MatAiGateway` liegt im Host, liest `MatBindings.GetAsync("ai.openai")` (Variablen,
   sonst von Hand unter „Verbindungen" eingetragen) und ruft `POST {url}/chat/completions` über den benannten `HttpClient`
   `MatBiz.Ai`. Der Schlüssel erscheint in keinem Log und keiner Antwort (Muster: `AiService.RelayAsync` ersetzt ihn vor dem Loggen durch `***`).
   Ohne Bindung liefert `IsAvailableAsync` falsch; kein Modul sieht MatPlatform.
2. **Modul.** Projekt `src/Modules/MatBiz.Assistant` mit `Models/`, `Data/` (internal: `AssistantDbContext : BizDbContext`, Schema
   `assistant`), `Business/` und `AssistantModule : IBizModule` (`Id = "assistant"`, `Tier = Extension`, `Area` „Betrieb", `Requires = []`,
   `Uses = [items, sales, invoicing, purchasing, payments]`, Features `assistant.texts`, `assistant.documents`). Die Features erscheinen
   in `GET me` nur, wenn das Modul an **und** `IAiGateway` verfügbar ist: bedingte Features aus K-05
   (`Feature<TCondition>(name)` mit `IFeatureCondition.IsAvailableAsync`), die K-16 beim Zusammenstellen von `features` fragt.
3. **Textvorschläge.** `AssistantService.SuggestTextAsync(TextSuggestionInput)` für fünf Arten: Einleitung und Schlusstext eines Belegs,
   Text einer Position, Beschreibung eines Artikels, Text einer Mahnung. Der Aufrufer übergibt, was auf dem Bildschirm steht (Belegart,
   Sprache des Kontakts, Positionen mit Bezeichnung und Menge, bisheriger Text); der Dienst liest nichts aus anderen Modulen nach.
   Anrede, Ton und eigene Hinweise der Firma kommen aus den Einstellungen. Die Vorlagen der Anweisungen liegen als Textdateien im Modul
   (`Prompts/*.de.txt`, `*.en.txt`), nicht im Code.
4. **Einbau in den Editor.** Vertrag `ITextSuggester` in `MatBiz.Contracts/Assistant` (`IsAvailableAsync()`,
   `SuggestAsync(input)`); der Kern liefert die leere Umsetzung. Der Beleg-Editor (V-05) und das Artikelformular (V-02, wenn fertig)
   zeigen neben den genannten Textfeldern den Knopf „Text vorschlagen", wenn der Vertrag verfügbar ist. Der Vorschlag erscheint unter
   dem Feld als Kasten mit „Übernehmen" und „Verwerfen"; „Übernehmen" setzt nur den Wert des Feldes im Formular. Der Beleg ist danach
   ungespeichert wie nach jeder Eingabe. Ohne JavaScript führt der Knopf auf dieselbe Seite mit dem Vorschlag (Formular-Post).
5. **Belege erkennen.** `AiInvoiceRecognizer` setzt `IInvoiceRecognizer` aus W-04 um und greift nur, wenn der eingebaute Leser keine
   E-Rechnungsdaten findet: Text der ersten drei Seiten (PdfPig) oder, bei JPEG und PNG, das Bild an das virtuelle Modell `vision`. Die
   Antwort wird als JSON nach festem Schema verlangt, nachsichtig gelesen (`LenientJson`) und ergibt ein `ReadInvoiceDto` mit
   `Exact = false`. Beträge und Steuer rechnet MatBiz neu (Steuer-Engine); weicht die Summe des Modells ab, steht das als Hinweis am
   Entwurf. Eine unbrauchbare Antwort ist kein Fehler: Der Entwurf bleibt leer wie ohne Assistent. `IInvoiceRecognizer` und
   `ReadInvoiceDto` kommen aus W-04 (`MatBiz.Contracts/Purchasing`), das im Kopf steht.
6. **Protokoll.** Jeder Vorschlag ist eine Zeile `assistant.Proposal`. „Übernehmen" und „Verwerfen" setzen den Zustand; beim Übernehmen
   entsteht ein Audit-Eintrag am Zieldatensatz (`IAuditLog.WriteAsync("assistant.proposal.accepted", record, summary)` aus K-14, mit
   Person und Modell) und das Ereignis `assistant.proposal.accepted`. Die Seite `/assistant` zeigt den Verlauf mit Filter nach Art und Person.
7. **Grenzen.** Tageslimit je Person (`assistant.dailyLimitPerPerson`), Zeitlimit 60 Sekunden, höchstens 20 000 Zeichen Eingabe. 429,
   Zeitüberschreitung und ein nicht erreichbarer Dienst ergeben eine `BizException` (`assistant_limit`, `assistant_unreachable`,
   `assistant_failed`) mit einem Satz am Knopf; das Formular arbeitet weiter.
8. **Karte „MatAi"** auf der Seite „Verbindungen" über `IConnectionCard` (C-04): verbunden oder nicht, Modell, drei Zeilen wie im Mockup,
   „Prüfen" ruft eine Mini-Anfrage. C-04 steht nicht im Kopf: Ist es beim Bau noch nicht in `next`, entfällt die Karte hier und wird als
   Vorschlag notiert (C-10 baut nur die Karten des Kerns).
9. Seiten, API, Texte (`Resources/Texts/assistant.de.json`, `.en.json`), Tests mit einem `FakeMatAi` (`HttpMessageHandler` für den
   benannten Client, antwortet wie `/v1/chat/completions`, merkt sich Anfragen, kann 429, Zeitüberschreitung und kaputtes JSON liefern).

### Daten

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Proposal` | `Kind` (DocumentIntro, DocumentClosing, LineText, ItemDescription, DunningText, IncomingInvoice), `TargetType`, `TargetId` (uuid, ohne Fremdschlüssel), `PersonId`, `Model`, `TokensIn`, `TokensOut`, `Text` oder `Result` (jsonb), `Status` (Proposed, Accepted, Discarded), `DecidedAt` | wird nach der Entscheidung nicht mehr geändert; Aufbewahrung nach `assistant.keepDays` |

Die Eingabe an das Modell wird nicht gespeichert, nur ihr Hash und ihre Länge.

### Dienste (Business)

- `AssistantService`: `StatusAsync()`, `SuggestTextAsync(TextSuggestionInput)`, `RecognizeAsync(fileName, content)`, `AcceptAsync(proposalId)`,
  `DiscardAsync(proposalId)`, `ProposalsAsync(ProposalQuery)`.
- `ITextSuggester`, `IInvoiceRecognizer` (Verträge für andere Module); `IAiGateway` (Kern, Umsetzung im Host).
- DTOs in `MatBiz.Contracts/Assistant`: `AssistantStatusDto`, `TextSuggestionInput`, `TextSuggestionDto`, `ProposalDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/assistant` (Verlauf), `/assistant/Settings` (Formular aus den erklärten Einstellungen, dazu der Satz, welche Daten das Haus verlassen) |
| API | unter `/api/apps/v1/assistant`: `GET status`, `POST suggestions/text`, `POST suggestions/document`, `GET proposals`, `POST proposals/{id}/accept`, `POST proposals/{id}/discard` |
| Rechte | `assistant.use`, `assistant.manage` |
| Ereignisse | veröffentlicht `assistant.proposal.accepted` |
| Einstellungen | je Firma: `assistant.texts` (an), `assistant.documents` (an), `assistant.model` (leer = Modell der Bindung), `assistant.tone` (`sachlich`, `freundlich`), `assistant.address` (`Sie`, `du`), `assistant.instructions`, `assistant.dailyLimitPerPerson` (100), `assistant.keepDays` (365) |
| Erweiterungspunkte | `ITextSuggester`, `IInvoiceRecognizer` (Umsetzung `AiInvoiceRecognizer`), `IConnectionCard` „MatAi" |

## Nicht im Umfang

- `ai.openai` im Plattform-Manifest (`consumes`, optional): C-01. Die Bindung selbst (Variablen, Formular unter „Verbindungen"): F-05.
- Eingangsrechnungen erfassen, prüfen, freigeben; der eingebaute Leser und InvoiceMesh: W-04.
- Texterkennung für gescannte PDF ohne Textebene: nicht hier; solche Dateien gehen über MatPaper (C-07) oder bleiben Handarbeit.
- Mahntexte versenden: V-10. Regeln, die etwas von selbst auslösen: E-14. Der Assistent handelt nie von selbst.
- Ein MCP-Server für die Agenten von MatAi (`ai.tools`): kein Paket im Plan; bei Bedarf als `status: vorschlag`.
- Chat, Auswertungen in freier Sprache, eigene Modelle je Person: nicht geplant.

## Fertig, wenn

- [x] Test `Without_a_binding_nothing_of_the_assistant_shows`: Modul an, keine Bindung: kein Knopf im Editor, keine Features in
      `GET me`, `POST suggestions/text` antwortet `409` mit `assistant_not_connected`.
- [x] Test `A_suggestion_is_a_proposal_and_saves_nothing`: nach dem Vorschlag ist der Beleg in der Datenbank unverändert (`Revision` gleich).
- [x] Test `An_accepted_proposal_is_in_the_audit_log_with_person_and_model` und `A_discarded_proposal_leaves_no_trace_on_the_record`.
- [x] Test `The_key_is_never_logged_stored_or_answered` (Log, `Proposal`, API, Seite „Verbindungen").
- [x] Test `A_scanned_invoice_becomes_a_guess_and_its_sums_are_computed_by_MatBiz` (der Fake liefert eine falsche Summe; der Entwurf
      trägt die berechnete und den Hinweis) und `A_broken_answer_of_the_model_is_no_error`.
- [x] Test `An_e_invoice_never_goes_to_the_model` (XML vorhanden: der Fake sieht keine Anfrage).
- [x] Test `The_daily_limit_and_a_timeout_say_so_and_the_form_keeps_working`.
- [x] Vertragstest: die Endpunkte unter `/api/apps/v1/assistant` stehen in `tests/contracts`. Modul aus: Seiten 404, API 404
      `module_off`, `ITextSuggester` liefert „nicht verfügbar".
- [x] Ende zu Ende (Playwright, Rahmen aus F-06, App gestartet mit `MATAI_URL` auf einen kleinen Fake-Dienst des Testrahmens): Angebot
      öffnen, „Text vorschlagen", „Übernehmen", speichern; der Text steht im Angebot und im Verlauf; bei 390 px bedienbar.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Der Vorschlag darf nie mehr als ein Feld im offenen Formular füllen. Kein Dienst des Assistenten ruft einen schreibenden Dienst eines
  anderen Moduls; das hält ARCHITECTURE 9 („ein Mensch bestätigt") ohne weitere Regel ein.
- An das Modell geht nur, was der Aufrufer übergibt. Die Einstellungsseite sagt in einem Satz, welche Daten das sind (Belegtexte,
  Artikelbezeichnungen, bei „Belege erkennen" der Inhalt der Datei) und wohin sie gehen (Adresse der Bindung). Rechtliche Aussagen dazu
  stehen nicht im Bericht 09; das Paket trifft keine.
- MatAi kennt virtuelle Modelle; MatBiz fragt nie nach einem Anbieter. `assistant.model` ist nur für Dienste gedacht, die keine
  virtuellen Modelle haben (eigener OpenAI-kompatibler Dienst, Ollama).
- Mehrere Firmen einer Installation teilen sich die eine Bindung; Einstellungen und Protokoll sind je Firma.
- W-04 steht im Kopf; K-14 und K-15 sind über V-05 (M1) fertig. Schritt 5 nimmt die Datei trotzdem als Strom entgegen, nicht als
  abgelegte Datei, und das Audit läuft über `IAuditLog` aus K-14.

## Umsetzung (25.12.2026)

- **Contracts** 0.68.0: Ordner `Assistant` (`ITextSuggester` mit `SuggestAsync`, `AcceptAsync`, `DiscardAsync`, DTOs, Rechte, Features, Fehler), `AiConnectionDto`,
  `MenuEntry.Feature` (Eintrag nur, solange das Feature da ist).
- **Kern**, Ordner `Ai`: `IAiGateway` (dazu `ServiceAsync`: Host und Modell für Karte und Einstellungen), `AiConnectionService` mit den Einstellungen `ai.address`,
  `ai.key` (Geheimnis), `ai.model` je Installation, `NullTextSuggester`. `IInvoiceFileReader.TextAsync` liest den Text der ersten Seiten eines PDF im selben Kindprozess
  wie W-04. `InvoiceTerms.Signed` ist aus dem Einkauf in den Kern gewandert, weil beide Erkennungen es brauchen.
- **Host:** `MatAiGateway` mit dem Client `MatBiz.Ai` (keine Umleitung, keine Cookies, höchstens 2 MB Antwort, keine Protokollzeilen des Clients, 60 Sekunden), `MatAiCard`.
  Lehnt ein Modell `response_format` oder `max_tokens` ab, wird einmal ohne beides gefragt.
- **Modul** `MatBiz.Assistant`: `AssistantService`, `TextSuggester`, `AiInvoiceRecognizer` (`Order` 20, nach InvoiceMesh), `ProposalCleanup` (täglich), drei bedingte Features.
- **Web:** Seite `/Settings/Connections/MatAi`, `/assistant`, `/assistant/Settings`, API, Teilansicht `_TextSuggestion` mit `assistant.js` an Einleitung und Schlusstext, an der
  Position (Beschreibung oder Textzeile), am Artikel und an der Mahnstufe. Ohne Script kommt dieselbe Seite mit dem Vorschlag und allem Getippten wieder.
- **Was das Haus verlässt:** bei Texten Belegart, Betreff, Bezeichnung, Menge und Einheit der Positionen und der Text im Feld, dazu die eigenen Hinweise der Firma; kein Kontakt,
  kein Preis (`TextSuggestionInput` hat dafür kein Feld). Bei Rechnungen der Text des PDF (höchstens 20 000 Zeichen) oder das Bild ohne seine Zusatzdaten (Ort, Zeit, Gerät).
- **Die Antwort ist fremder Text:** Texte ohne HTML, Formatierung, Gedanken und unsichtbare Zeichen, höchstens 2000 Zeichen, abgeschnittene nur in ganzen Sätzen. Bei Rechnungen
  Grenzen für jeden Wert; USt-IdNr. und IBAN werden geprüft; Eigenes ist nie der Lieferant; bei PDF müssen Nummer, USt-IdNr., Steuernummer, IBAN, BIC, E-Mail und Bezüge im Text
  der Datei stehen, sonst fallen sie weg.

### Entscheidungen

- **Verbindung von Hand.** `ai.openai` lässt sich in MatPlatform 2.7.0 nur über Variablen binden. MatBiz hat deshalb ein eigenes Formular; Variablen gehen vor und stehen dort nur
  zum Lesen. Ein Schlüssel ist von Hand freiwillig (Ollama), und ein gespeicherter geht nie an einen anderen Server. „Speichern" prüft gleich einmal.
- **Modell:** `assistant.model`, sonst `vision` für Bilder, sonst das der Verbindung, sonst `default`.
- **Nur eine Person fragt.** Ohne handelnde Person (Hintergrund) ist der Erkenner nicht da. Annehmen und verwerfen kann nur, wer gefragt hat.
- **Verlauf:** mit `assistant.use` die eigenen Vorschläge, mit `assistant.manage` alle, weil darin Rechnungsdaten stehen können.
- **Tageslimit:** zählt jede beantwortete Anfrage, auch eine unbrauchbare, und die gerade laufenden mit. Unbrauchbares steht als „Verworfen" ohne Inhalt im Verlauf.
- **Von selbst an ist das Modul nirgends.** Als Erweiterung ist es in einer neuen Firma aus, und keine Branche schaltet es ein: Ohne Verbindung tut es nichts, also
  verspricht die Einrichtung es nicht. Eine Branche darf es empfehlen (B-02, B-03). Die Musterbranche der Entwicklung nannte `assistant` als Beispiel für ein Modul, das es
  noch nicht gibt; dort steht jetzt `nothere`, das nie eines wird.
- **Status der API:** `assistant_not_connected`, `assistant_off`, `assistant_decided` 409, `assistant_limit` 429, `assistant_unreachable` und `assistant_failed` 422.

### Nach der Durchsicht (27.12.2026)

- **Was nicht bekannt ist, bleibt offen und steht als Hinweis am Entwurf.** Die Antwort nennt, warum keine Steuer ausgewiesen ist (Reverse-Charge, EU-Lieferung, Ausfuhr,
  Kleinunternehmer, befreit), mit dem Satz der Rechnung; der muss im PDF stehen. Fehlt der Grund, gilt der Steuerfall, den der Kontakt vorschlägt, sonst „ohne Vorsteuer",
  dazu `exemption_reason_missing`. Ein Satz, der nur an den Summen steht, gilt für die Positionen; bei mehreren stehen die Beträge je Satz statt der Positionen. Preise mit
  Steuer werden herausgerechnet, wenn die Rechnung es sagt oder die Positionen genau den Bruttobetrag ergeben.
  Nennt ein Lieferant aus dem Ausland „steuerfrei" oder „Ausfuhr", bleibt der Steuerfall, den der Kontakt vorschlägt, und der Entwurf sagt es immer (`foreign_untaxed`).
- **Was MatBiz selbst gelesen hat, ergänzt die Antwort des Assistenten** (`InvoiceTerms.Completed`): Es füllt, was sie auslässt; Skonto nur, wenn sie keines nennt. Eine andere
  Summe im Text gilt nur, wenn Netto und Steuer der Antwort nicht ihren Bruttobetrag ergeben. InvoiceMesh liest die ganze Datei und wird nicht ergänzt; seine Entwürfe und die
  von MatBiz allein sind wie vor diesem Paket (`ReaderDraftTests`), dazu kommen Hinweise. Zwei Ausnahmen: der Steuerfall bei „steuerfrei" aus dem Ausland (oben), und
  „30 Tage netto" zählt nicht mehr als Skontofrist; ohne eigene Frist gibt es kein Skonto. Auch Summen, Name und Anschrift müssen im Text eines PDF stehen.
- **Lange Rechnungen:** weiterhin drei Seiten und 20 000 Zeichen. Der Entwurf sagt es (`read_partly`) und verlangt die Summe der Rechnung (`total_missing`, eine Abweichung),
  außer Netto, Steuer und Brutto stehen im gelesenen Teil und gehen auf (eine Seite Rechnung mit Bedingungen dahinter). Das gilt nur für den Assistenten;
  die zweite Prüfung gilt für jede Rechnung mit Positionen, deren Summe nicht gelesen ist.
- **Ein PDF mit einer E-Rechnung darin** geht nie an das Modell, auch wenn sie kaputt ist. Ein JPEG endet an der Endmarke seines Bildes; was dahinter hängt, bleibt im Haus.
- **`MATAI_URL` entscheidet allein:** ohne `MATAI_KEY` wird ohne Schlüssel gefragt, bei einer unbrauchbaren Adresse niemand; Karte und Seite sagen es.
- **Nicht gelesen:** Der Entwurf nennt den Grund (Tageslimit, zu viele Anfragen, keine Antwort) statt Adresse und Schlüssel (`InvoiceImport.RecognizerMessage`).
- **Texte** ohne eigene Sprache entstehen in der Sprache der Firma. Ein Vorschlag in einem neuen Beleg oder Artikel steht im Verlauf dessen, was gespeichert wird, einer an der
  Position eines Abos beim Abo.
- **Recht `assistant.manage`** heißt jetzt „Alle Vorschläge des Assistenten sehen"; die Einstellungen brauchen dazu das Recht an den Einstellungen der Firma.

## Abweichungen

- Der Vorschlag einer Eingangsrechnung bleibt „Vorgeschlagen", wenn sie über den Einkauf kam: Übernommen wird dort der Entwurf, und Freigabe samt Audit sind Sache von W-04.
- Der Fake der Tests ist ein kleiner Server im Prozess statt eines `HttpMessageHandler`: So sind Umleitung, Größe und Zeitlimit des echten Clients mitgeprüft.
- Der Ablauf 83 trägt die Verbindung auf der Seite ein, statt die App mit `MATAI_URL` zu starten; die Variablen prüft
  `What_the_environment_sets_wins_and_cannot_be_changed_here`.
- Die Anweisung für Rechnungen gibt es nur auf Englisch: Sie steht nirgends auf einem Bildschirm und die Antwort ist JSON.
- Mahntexte entstehen an der Mahnstufe (dort steht der Text), nicht am einzelnen Mahnlauf.

## Für spätere Pakete

- Ein weiteres Textfeld: Teilansicht `_TextSuggestion` plus Handler `Suggest`; davor braucht das Formular einen eigenen Absendeknopf, sonst fragt Enter den Assistenten.
- C-07 (MatPaper): gescannte PDF ohne Textebene liest der Assistent nicht.
- Clients fragen `features` nach `assistant.texts` und `assistant.documents`; ohne Verbindung fehlen beide.
