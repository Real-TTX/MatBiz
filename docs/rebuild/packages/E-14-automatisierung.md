---
id: E-14
title: Automatisierung
phase: E
lane: server
repo: MatBiz
size: M
depends: [K-07, K-17]
status: in-arbeit
---

# E-14 · Automatisierung

## Ziel

Eine Firma legt Regeln an: Wenn ein Ereignis eintritt (Auslöser) und seine Daten passen (Bedingung), dann tut MatBiz etwas (Aktion): einen
Punkt unter „Zu erledigen“ anlegen, eine Mail senden, einen Webhook rufen oder einen Zustand setzen. Jede Regel läuft je Ereignis genau
einmal, und jeder Lauf ist nachzulesen. Der Kern der Regeln kommt aus den Workflow-Regeln des Moduls „Aufgaben“ von Generation 2.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.1 bis 4.3 und 5.1.
- Vorlage in Generation 2 (Branch `gen2`), dort im Build und getestet:
  - `src/Modules/MatBiz.Modules.Tasks/Services/WorkflowRunner.cs`: `HandleAsync` (hört auf `*`, überspringt eigene Ereignisse, je
    Regel und Ereignis höchstens eine Aufgabe, auch wenn die Aufgabe gelöscht wurde), `Render` (Platzhalter `{name}`; ein unbekanntes
    Feld bleibt sichtbar stehen) und `Fields` (einfache Felder der Nutzlast, Zahlen in deutscher Schreibweise, „ja“/„nein“, `type`).
  - `…/Data/TasksDbContext.cs`: `TaskRule` (`Name`, `IsActive`, `EventType`, `TitleTemplate`, `DescriptionTemplate`, `Priority`,
    `AssigneeUserId`, `DueInDays`, `RunCount`, `LastRunDate`); `…/Services/TaskService.cs`: `RuleInput`, `EventTypes`, `SaveRuleAsync`
    (Prüfungen), `DeleteRuleAsync`; `…/TasksModule.cs`: Recht `tasks.rules`, `.On<WorkflowRunner>("*")`; `…/Areas/tasks/Pages/Rules/`.
  - Tests: `tests/MatBiz.Tests/Platform/WorkflowTests.cs` (`Templates_take_the_simple_fields_of_the_event`) und
    `tests/MatBiz.Tests/Integration/TasksTests.cs` (`A_rule_turns_an_event_of_another_module_into_one_task`).
- Paket K-07: `EventEnvelope` (`Source`, `CorrelationId`, `ActorId`), `IEventHandler`, `AddEventHandler<THandler>(moduleId, eventType)`
  mit `*`, `IEventCatalog` (`Events`, `Describe()`, `Sample(type)`), `EventReceipt`, `WebhookSignature`, HTTP-Client `webhooks`.
- Paket K-17: `ITodoSink.RaiseAsync(TodoSignal)` und `ResolveAsync(key)`. Paket K-20: `IMail.QueueAsync(MailRequest)` mit `DedupKey`.

## Umfang

1. Projekt `src/Modules/MatBiz.Automation` mit `Models/`, `Data/` (internal: `AutomationDbContext : BizDbContext`, Schema
   `automation`, erste Migration), `Business/` und `AutomationModule : IBizModule`: Id `automation`, `Tier = Extension`, Bereich
   „Betrieb“, `Requires = []`, `Uses = []`, Symbol `zap`. Menü „Automatisierung“, Rechte, Einstellungen, Feature `automation`.
2. Reine Regeln nach `MatBiz.Domain/Automation/`: `RuleTemplate.Render` und `RuleFields.Of(envelope)` (Übernahme von `Render` und
   `Fields`; Zahlen und „ja“/„nein“ in der Sprache der Firma) und `RuleCondition.Matches(fields)`: alle Bedingungen müssen gelten, je
   Bedingung Feld, Vergleich (`Equals`, `NotEquals`, `Contains`, `GreaterThan`, `LessThan`, `IsEmpty`, `IsNotEmpty`) und Wert; Zahlen
   als Zahlen, Text ohne Rücksicht auf Groß- und Kleinschreibung. Kein Ausdruck, kein Skript.
3. Regel: Name, aktiv, Auslöser (ein Ereignistyp aus `IEventCatalog`, also nur von eingeschalteten Modulen, nie von `automation`),
   Bedingungen, eine bis fünf Aktionen in fester Reihenfolge. Die Seite zeigt die Felder des Ereignisses mit `IEventCatalog.Sample`.
4. Aktionen als Naht `IAutomationAction` in `MatBiz.Kernel/Automation` (`Id`, `LabelKey`, Parameter als erklärte Felder,
   `ExecuteAsync(AutomationContext, ct)` mit Regel, Umschlag, Feldern und einem Schlüssel aus Regel, Ereignis, Schritt). Drei kommen mit:
   - `todo`: Titel und Text aus Vorlagen, Zuständig, fällig in n Tagen, Verweis auf den Datensatz des Ereignisses; legt den Punkt über
     `ITodoSink.RaiseAsync` mit dem Schlüssel `automation:<Regel>:<Ereignis>` an. Ein von Hand geschlossener Punkt kommt nicht wieder.
   - `mail`: Empfänger (feste Adresse oder ein Feld des Ereignisses), Betreff und Text aus Vorlagen; über `IMail.QueueAsync` mit dem
     Schlüssel als `DedupKey`. Meldet `IMail.StatusAsync` keinen Mailweg, ist die Aktion im Formular ausgeblendet.
   - `webhook`: Adresse (`http`, `https`), Geheimnis (einmal gezeigt, verschlüsselt gespeichert), sendet den Umschlag mit dem Kopf
     `X-MatBiz-Signature` aus `WebhookSignature.Sign`; Zeitgrenze 10 Sekunden, Wiederholung mit wachsendem Abstand wie in K-07.
5. Aktion „Status“: Welche Zustände ein Datensatz annehmen darf, weiß nur sein Modul. Sie ist deshalb das, was Module über
   `IAutomationAction` beitragen. Dieses Paket liefert die Naht, die Auswahl im Formular und als erste Umsetzung `todo.close`
   (`ITodoSink.ResolveAsync`). Übergänge von Belegen (`IDocuments.TransitionAsync`, V-04) sind ein Vorschlagspaket im Kern.
6. Lauf: `RuleRunner : IEventHandler` auf `*`. Für jede aktive Regel der Firma zum Typ des Ereignisses entsteht genau eine Zeile
   `RuleRun` (eindeutig über Regel und Ereignis). Passen die Bedingungen nicht, endet der Lauf als `Skipped`. Sonst laufen die Aktionen
   der Reihe nach; `RuleRunStep` hält den Stand je Schritt, ein erneuter Versuch holt nur nach, was fehlt. Scheitert ein Schritt, wirft der Handler.
7. Keine Schleifen: Ereignisse mit `Source = automation` und Ereignisse, die ein Lauf selbst ausgelöst hat (der Lauf setzt seine Id
   als `CorrelationId`; prüfen: wie K-01 die Korrelation an neue Ereignisse weitergibt), setzen keine Regel in Gang. Dazu eine Bremse:
   mehr als `maxRunsPerHour` Läufe einer Regel halten sie an (`IsActive = false`, Grund sichtbar) und melden es allen mit `automation.manage`.
8. Handelnder: Der Lauf arbeitet als System-Akteur der Firma (`IBizHost.RunAs`); was eine Aktion tut, steht im Audit mit dem Namen der Regel.
9. Seiten in `src/MatBiz.Web/Areas/automation/Pages`: `Index` (Regeln mit Auslöser, Zahl der Läufe, letzter Lauf, Fehler), `Edit`
   (Auslöser, Bedingungen, Aktionen; „Probelauf“ rechnet gegen das Beispiel oder das letzte echte Ereignis, ohne etwas auszuführen),
   `Runs` (Protokoll mit Filter, „Erneut ausführen“). Vorlagen zum Start: „Neuer Kunde: Begrüßungsanruf“, „Rechnung storniert: Rückfrage“.
10. API in `src/MatBiz.Web/Api/automation`; Texte in `Resources/Texts/automation.de.json` und `automation.en.json`; Vertragsdateien.

### Daten

Schema `automation`, Pflichtspalten aus ARCHITECTURE 5.1. Läufe stehen nicht im Audit und nicht im Änderungsprotokoll; erledigte
Läufe werden nach `keepRunsDays` Tagen gelöscht.

| Tabelle | Wichtige Spalten | Regel |
|---|---|---|
| `Rule` | `Name` (bis 100), `IsActive`, `EventType`, `Conditions` (jsonb), `Actions` (jsonb: Id, Parameter), `SecretsProtected`, `RunCount`, `LastRunDate`, `LastError`, `PausedReason` | Geheimnisse nie im Audit und nie im Änderungsprotokoll |
| `RuleRun` | `RuleId`, `EventId`, `EventType`, `RecordType`, `RecordId`, `Status` (Running, Done, Skipped, Failed), `Attempts`, `StartedDate`, `FinishedDate`, `Error` | eindeutig (`RuleId`, `EventId`), auch über gelöschte Regeln hinweg |
| `RuleRunStep` | `RuleRunId`, `Position`, `ActionId`, `Status` (Done, Failed), `Result` (z. B. Id des Punkts), `Error` | eindeutig (`RuleRunId`, `Position`) |

### Dienste (Business)

- `RuleService`: `ListAsync(RuleQuery)`, `FindAsync(id)`, `SaveAsync(RuleInput)` (ein neuer Webhook: Geheimnis einmal in der Antwort),
  `SetActiveAsync(id, active)`, `DeleteAsync(id, revision)`, `TriggersAsync()`, `ActionsAsync()`, `DryRunAsync(RuleInput, eventId?)`.
- `RuleRunService`: `ListAsync(RunQuery)`, `FindAsync(id)`, `RetryAsync(id)`.
- DTOs in `MatBiz.Contracts/Automation`: `RuleDto`, `RuleInput`, `ConditionDto`, `ActionDto`, `TriggerDto`, `ActionDefinitionDto`,
  `RuleRunDto`, `RuleRunStepDto`, `DryRunDto`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/automation`, `/automation/Edit`, `/automation/Runs` |
| API | unter `/api/apps/v1/automation`: `GET/POST rules`, `GET/PUT/DELETE rules/{id}`, `POST rules/{id}/activate`, `POST rules/{id}/deactivate`, `POST rules/dry-run`, `GET triggers`, `GET actions`, `GET runs`, `GET runs/{id}`, `POST runs/{id}/retry` |
| Rechte | `automation.read`, `automation.manage` |
| Ereignisse | veröffentlicht `automation.rule.failed`, `automation.rule.paused`; behandelt alle (`*`) |
| Einstellungen | `maxRunsPerHour` (Vorgabe 500), `keepRunsDays` (Vorgabe 90) |
| Erweiterungspunkte | `IAutomationAction` (Module tragen Aktionen bei); Feature `automation` |

## Nicht im Umfang

- Outbox, Zustellung, Webhooks je Ereignistyp und ihr Protokoll: K-07. Benachrichtigungen aus Abos und die Liste „Zu erledigen“: K-17.
- Mail-Dienst, Vorlagen je Belegart, Zustellprotokoll: K-20. Aufgaben nach MatDo schieben: C-08. Vorschläge einer KI: C-06.
- Zeitgesteuerte Regeln („jeden Montag“, „drei Tage nach Fälligkeit“), Verzweigungen, Wartezeiten, Skripte: je ein Vorschlagspaket.
  Fristen wie „überfällig“ melden die Module als Ereignis oder über `ITodoSource`; eine Regel hängt sich daran.
- Mahnlauf und wiederkehrende Rechnungen sind eigene Abläufe mit Recht und Nummern (V-10, E-04), keine Regeln. Aktionen einzelner
  Module (Statusübergänge): im jeweiligen Modulpaket oder als Vorschlag; dieses Paket ändert kein anderes Modul.

## Fertig, wenn

- [ ] `RuleTemplateTests.Templates_take_the_simple_fields_of_the_event` ist aus `WorkflowTests` übernommen und grün: „Anruf bei
      Nordwind GmbH (K-00042)“, „1500,5 ja …“ mit dem neuen Ereignistyp; ein unbekanntes Feld und eine Liste bleiben Platzhalter.
- [ ] `RuleConditionTests` (Domain, als Tabelle): jeder Vergleich mit Text und Zahl, fehlendes Feld, mehrere Bedingungen.
- [ ] `AutomationTests.A_rule_turns_an_event_of_another_module_into_one_todo` ist aus `TasksTests` übernommen: Titel aus der Vorlage,
      Verweis auf den Datensatz, ein zweimal zugestelltes Ereignis ergibt einen Punkt, ein geschlossener kommt nicht wieder, `RunCount` 1.
- [ ] `AutomationTests.A_condition_that_does_not_match_is_a_skipped_run` und `…A_failed_step_is_retried_and_finished_steps_are_not`
      (erste Aktion gelingt, zweite scheitert einmal: am Ende ein Punkt und eine Mail).
- [ ] `AutomationTests.A_webhook_action_is_signed_and_sent_once` (gegen einen Test-Handler des HTTP-Clients; Signatur mit
      `WebhookSignature.Verify` geprüft; das Geheimnis steht weder im Audit noch in einer API-Antwort nach dem Anlegen).
- [ ] `AutomationTests.Rules_never_trigger_themselves`, `…A_rule_that_runs_wild_is_paused_and_reported` und
      `…Two_deliveries_at_once_make_one_run` (zwei gleichzeitige Aufrufe des Handlers gegen PostgreSQL).
- [ ] `AutomationApiTests`: `409` bei alter `revision`, `403` ohne `automation.manage`, `404 module_off`; ein Ereignistyp eines
      ausgeschalteten Moduls lässt sich nicht wählen.
- [ ] Ende zu Ende im Rahmen aus F-06: Regel „Neuer Kunde: Begrüßungsanruf“ anlegen, Probelauf ansehen, Kontakt anlegen, der Punkt
      steht unter „Zu erledigen“, der Lauf im Protokoll; Bearbeitungsseite bei 390 px bedienbar.
- [ ] Modul aus: kein Lauf, Seiten und API weg, Regeln und Protokoll bleiben; Einschalten holt nichts nach.
- [ ] Texte deutsch und englisch, Vertragstest und Ereigniskatalog aktualisiert, Architekturtests grün, Build ohne Warnung.

## Hinweise

- In Generation 2 gehörten die Regeln zum Modul „Aufgaben“ und konnten nur Aufgaben anlegen. Aufgaben sind jetzt „Zu erledigen“ im
  Kern (K-17); übernommen werden nur `WorkflowRunner`, `TaskRule` und die Regel-Seiten, nicht `TaskItem` und `TaskService`.
- „Genau einmal“ heißt: einmal je Regel und Ereignis **wirksam**. Die Outbox stellt mindestens einmal zu (ARCHITECTURE 4.3), die
  Einmaligkeit halten der eindeutige Index auf `RuleRun`, der Stand je Schritt und der Schlüssel, den jede Aktion weitergibt. Beim
  Webhook bleibt ein Rest (Abbruch zwischen Senden und Speichern); er trägt deshalb den Schlüssel im Kopf `Idempotency-Key`.
- Der Kopf nennt K-07 und K-17. Die Aktion `mail` braucht K-20, verschlüsselte Geheimnisse K-09 (Data Protection mit dem
  Schlüsselbund unter `{data}/keys`), Seiten und API K-12 und K-16. Alle gehören zu M1; `plan.mjs` gibt das Paket erst danach frei.
- Eine Regel sieht nur, was im Ereignis steht. Fehlt ein Feld (etwa die E-Mail des Kontakts), wird die Nutzlast im besitzenden Modul
  erweitert, nicht hier nachgeladen. Adressen von Webhooks werden wie in K-07 nur auf das Schema geprüft.
- Entscheidung des Inhabers: Der Plan nimmt an, dass Regeln ohne Skriptsprache auskommen (Auslöser, Bedingungen, Aktionen als Daten).
