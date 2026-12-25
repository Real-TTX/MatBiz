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

- [ ] Test `Without_a_binding_nothing_of_the_assistant_shows`: Modul an, keine Bindung: kein Knopf im Editor, keine Features in
      `GET me`, `POST suggestions/text` antwortet `409` mit `assistant_not_connected`.
- [ ] Test `A_suggestion_is_a_proposal_and_saves_nothing`: nach dem Vorschlag ist der Beleg in der Datenbank unverändert (`Revision` gleich).
- [ ] Test `An_accepted_proposal_is_in_the_audit_log_with_person_and_model` und `A_discarded_proposal_leaves_no_trace_on_the_record`.
- [ ] Test `The_key_is_never_logged_stored_or_answered` (Log, `Proposal`, API, Seite „Verbindungen").
- [ ] Test `A_scanned_invoice_becomes_a_guess_and_its_sums_are_computed_by_MatBiz` (der Fake liefert eine falsche Summe; der Entwurf
      trägt die berechnete und den Hinweis) und `A_broken_answer_of_the_model_is_no_error`.
- [ ] Test `An_e_invoice_never_goes_to_the_model` (XML vorhanden: der Fake sieht keine Anfrage).
- [ ] Test `The_daily_limit_and_a_timeout_say_so_and_the_form_keeps_working`.
- [ ] Vertragstest: die Endpunkte unter `/api/apps/v1/assistant` stehen in `tests/contracts`. Modul aus: Seiten 404, API 404
      `module_off`, `ITextSuggester` liefert „nicht verfügbar".
- [ ] Ende zu Ende (Playwright, Rahmen aus F-06, App gestartet mit `MATAI_URL` auf einen kleinen Fake-Dienst des Testrahmens): Angebot
      öffnen, „Text vorschlagen", „Übernehmen", speichern; der Text steht im Angebot und im Verlauf; bei 390 px bedienbar.
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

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
