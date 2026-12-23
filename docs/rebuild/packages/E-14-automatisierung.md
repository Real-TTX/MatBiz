---
id: E-14
title: Automatisierung
phase: E
lane: server
repo: MatBiz
size: M
depends: [K-07, K-17]
status: fertig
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
Läufe werden nach `keepRunsDays` Tagen gelöscht. Ein Ereignis, das älter als `keepRunsDays` ist, startet keinen Lauf mehr (auch nicht,
wenn es von Hand erneut zugestellt wird), weil sein früherer Lauf schon gelöscht sein kann.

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

- [x] `RuleTemplateTests.Templates_take_the_simple_fields_of_the_event` ist aus `WorkflowTests` übernommen und grün: „Anruf bei
      Nordwind GmbH (K-00042)“, „1500,5 ja …“ mit dem neuen Ereignistyp; ein unbekanntes Feld und eine Liste bleiben Platzhalter.
- [x] `RuleConditionTests` (Domain, als Tabelle): jeder Vergleich mit Text und Zahl, fehlendes Feld, mehrere Bedingungen.
- [x] `AutomationTests.A_rule_turns_an_event_of_another_module_into_one_todo` ist aus `TasksTests` übernommen: Titel aus der Vorlage,
      Verweis auf den Datensatz, ein zweimal zugestelltes Ereignis ergibt einen Punkt, ein geschlossener kommt nicht wieder, `RunCount` 1.
- [x] `AutomationTests.A_condition_that_does_not_match_is_a_skipped_run` und `…A_failed_step_is_retried_and_finished_steps_are_not`
      (erste Aktion gelingt, zweite scheitert einmal: am Ende ein Punkt und eine Mail).
- [x] `AutomationTests.A_webhook_action_is_signed_and_sent_once` (gegen einen Test-Handler des HTTP-Clients; Signatur mit
      `WebhookSignature.Verify` geprüft; das Geheimnis steht weder im Audit noch in einer API-Antwort nach dem Anlegen).
- [x] `AutomationTests.Rules_never_trigger_themselves`, `…A_rule_that_runs_wild_is_paused_and_reported` und
      `…Two_deliveries_at_once_make_one_run` (zwei gleichzeitige Aufrufe des Handlers gegen PostgreSQL).
- [x] `AutomationApiTests`: `409` bei alter `revision`, `403` ohne `automation.manage`, `404 module_off`; ein Ereignistyp eines
      ausgeschalteten Moduls lässt sich nicht wählen.
- [x] Ende zu Ende im Rahmen aus F-06: Regel „Neuer Kunde: Begrüßungsanruf“ anlegen, Probelauf ansehen, Kontakt anlegen, der Punkt
      steht unter „Zu erledigen“, der Lauf im Protokoll; Bearbeitungsseite bei 390 px bedienbar.
- [x] Modul aus: kein Lauf, Seiten und API weg, Regeln und Protokoll bleiben; Einschalten holt nichts nach.
- [x] Texte deutsch und englisch, Vertragstest und Ereigniskatalog aktualisiert, Architekturtests grün, Build ohne Warnung.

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

## Umsetzung (22.12.2026)

- **Domain** (`src/MatBiz.Domain/Automation/`, Domain 0.15.0): `RuleTemplate.Render`/`Placeholders`, `RuleFields.Of(type, data, language)`
  (ein Wörterbuch der Texte; je Feld dazu Zahl oder ja/nein für die Bedingungen) und `RuleCondition` mit `ConditionOperator`.
  **Abweichung:** `RuleFields.Of` nimmt Typ und Nutzlast statt des Umschlags, weil die Domain die Verträge (`EventEnvelope`) nicht kennen
  darf. Ein fehlendes Feld: nur `NotEquals` und `IsEmpty` gelten. Zahlen in der Sprache der Firma (`1.500` und `1.500,25` im Deutschen,
  `1,500` im Englischen; `1500.5` und `1500,5` in beiden); ein Zahlenfeld gegen einen Wert, der keine Zahl ist, gilt bei Vergleichen nie
  (kein Vergleich als Text), und beim Speichern ist das `invalid` am Wert.
- **Naht im Kern** `src/MatBiz.Kernel/Automation/IAutomationAction.cs`: `Id`, `Module`, `LabelKey`, `HintKey`, `Group` (`Act` oder `Status`),
  `Parameters` (`AutomationParameter` mit `ActionParameterKind`), `HasSecret`, `IsAvailableAsync`, `ValidateAsync`, `DescribeAsync` (Probelauf)
  und `ExecuteAsync(AutomationContext)`; `services.AddAutomationAction<T>()` (auch mit Fabrik). Aktionen eines ausgeschalteten Moduls
  werden weder angeboten noch ausgeführt. Ein Modul, das Statusübergänge beiträgt, registriert sie so; der Kern selbst kennt das Modul nicht.
- **Modul** `src/Modules/MatBiz.Automation` (Erweiterung, Bereich Betrieb, Order 800): Rechte `automation.read`, `automation.manage`
  (beide Stufe Verwaltung), Menü, „Neu“, Feature **`automation.rules`** (Abweichung: der Kern verlangt das Präfix mit Punkt), Einstellungen
  `automation.maxRunsPerHour` (500) und `automation.keepRunsDays` (90), Ereignisse `automation.rule.failed`/`.paused`, `On<RuleRunner>("*")`,
  Job `RunCleanup` (alle 6 Stunden: erledigte und übersprungene Läufe und fehlgeschlagene einer gelöschten Regel nach `keepRunsDays` weg,
  fehlgeschlagene einer lebenden Regel verlieren dann Ereignis und Geheimnisse), Demo `AutomationDemo` (die Vorlagen,
  deren Ereignis da ist, als ausgeschaltete Regeln). **Symbol `activity`** statt `zap`: `zap` ist nicht im Sprite von MatUi.
- **Daten** (Schema `automation`, Migration `Automation`): `Rule` (Bedingungen/Aktionen als `jsonb`; `SecretsProtected` ist ein
  verschlüsseltes JSON „Schlüssel der Aktion → Geheimnis“, `[NoAudit]`; `RunCount`, `LastRunDate`, `LastError` schreibt der Lauf per
  `ExecuteUpdate`, also ohne Revision, Audit und Änderungsprotokoll; `ActiveSince` hält, seit wann sie an ist), `RuleRun` (eindeutig
  `RuleId`+`EventId`, hält zusätzlich den **Umschlag** als `jsonb` für „Erneut ausführen“ und den Probelauf gegen ein echtes Ereignis und
  einen **Schnappschuss der Aktionen** samt geschützten Geheimnissen), `RuleRunStep` (eindeutig Lauf+Position).
  Läufe und Schritte sind `INotAudited`, `INotInChangeLog`.
- **Lauf** (`RuleEngine`): je Regel und Ereignis ein Advisory-Lock der Sitzung (`pg_advisory_lock`, im `finally` frei) – zwei gleichzeitige
  Zustellungen warten aufeinander, die zweite findet den fertigen Lauf; gespeichert wird in kleinen Teilen (Lauf, jeder Schritt, Ergebnis),
  keine Transaktion bleibt offen, während Aktionen arbeiten. Eine Regel nimmt nur Ereignisse ab `ActiveSince` (Anlegen, Einschalten, anderer
  Auslöser, Einschalten des Moduls über `OnEnabledAsync`). Bedingungen → `Skipped`; Bremse (mehr als `maxRunsPerHour` nicht übersprungene
  Läufe seit `ActiveSince`, höchstens eine Stunde zurück) → Regel aus, `PausedReason` in der Sprache der Firma, Ereignis `automation.rule.paused` und ein Punkt
  `automation.paused:<Regel>` mit `Permission = automation.manage`; Einschalten schließt ihn. Die Schritte laufen als System der Firma mit dem
  Namen „Regel „…““ (Audit) und der Korrelation `automation:<Lauf>`; K-01 schreibt die Korrelation des Handelnden in jede Outbox-Zeile, und
  der Dispatcher handelt mit der Korrelation der Zeile – so tragen auch Folgeereignisse anderer Handler sie weiter. Ereignisse mit Quelle
  `automation`, Typ `automation.*` oder dieser Korrelation starten keine Regel. Arbeit im Hintergrund behält die Korrelation: `MailDelivery`
  speichert sie (`CorrelationId`), und `MailService` veröffentlicht `kernel.mail.sent`/`.failed` darunter; die Webhook-Warteschlange
  veröffentlicht nichts. Ein Neuversuch arbeitet den Schnappschuss der Aktionen ab, mit dem der Lauf begann. Scheitert ein Schritt: Lauf `Failed`, beim ersten Mal
  `automation.rule.failed`, der Handler wirft (alle Regeln des Ereignisses laufen vorher), der Dispatcher wiederholt mit seinem Abstand
  (15 s verdoppelt, 8 Versuche); danach bleibt „Erneut ausführen“.
- **Schlüssel:** **Abweichung** `automation.rule:<Regel>:<Ereignis>:<Schritt>` statt `automation:<Regel>:<Ereignis>` – `ITodoSink` verlangt
  das Präfix `<Modul>.`, und der Schritt hält zwei Aktionen derselben Art in einer Regel auseinander. Derselbe Schlüssel ist `DedupKey` der
  Mail und `Idempotency-Key` des Webhooks.
- **Aktionen:** `todo` (Titel/Text aus Vorlagen als Textschlüssel `automation.Todo.Rule[WithText]` mit Werten, Zuständig aus
  `IPeopleReader`, fällig n Tage nach dem Ereignis in der Zeitzone der Firma, Knopf zum Datensatz über `IRecordLinks`; `Permission` ist das
  Recht der Datensatzart des Ereignisses, `IEventCatalog.RightOf`, sonst `automation.read` – nur Inhaber des Rechts und die zuständige
  Person sehen den Punkt), `mail` (`IsAvailableAsync` = `IMail.StatusAsync().Available`; ein Platzhalter im Empfänger muss ein einfaches
  Feld des Auslösers sein), `webhook` (**über die Warteschlange des Kerns** `IWebhookQueue`: der `WebhookSender` von K-07 sendet außerhalb
  der Zustellung der Ereignisse, mit Signatur, `Idempotency-Key`, den Pausen von K-07; der Schritt ist erledigt, sobald der Aufruf in der
  Warteschlange steht, das Protokoll zeigt den Stand der Zustellung; gibt der Kern den Aufruf auf, scheitern Schritt und Lauf nachträglich;
  braucht `kernel.webhooks.manage`), `todo.close` (Gruppe Status, **Abweichung:** `ITodoSink.CloseAsync` schließt wie eine Person, nicht
  `ResolveAsync` – sonst öffnet die nächste Meldung des Moduls die Aufgabe wieder; schließt nur Aufgaben, die eine Regel mit `todo` unter
  demselben eigenen Schlüssel angelegt hat: beide machen daraus `automation.key:<gerendert>`, die Aufgaben anderer Module schließen diese).
  Der Datensatz eines Ereignisses: Typ ohne letzten Teil, Id aus `id` oder `appId` der Nutzlast, nur wenn die Datensatzart bekannt ist.
- **Dienste:** `RuleService` (`ListAsync`, `FindAsync`, `SaveAsync` → **`RuleSavedDto`** mit den neuen Geheimnissen, `SetActiveAsync`,
  `DeleteAsync`, `TriggersAsync`, `ActionsAsync`, `DryRunAsync`, zusätzlich `TemplatesAsync` und `RecentEventsAsync` für die Seite),
  `RuleRunService` (`ListAsync`, `FindAsync`, `RetryAsync`). DTOs in `MatBiz.Contracts/Automation` (Contracts 0.39.0), dazu `RuleSavedDto`,
  `RuleSecretDto`, `RuleTemplateDto`, `RecentEventDto`, `ActionParameterDto`, `DryRunConditionDto`, `DryRunStepDto`.
- **Seiten:** `/automation`, `/automation/Edit` (ohne eigenes Skript: Felder des Ereignisses und Parameter der Aktionen über
  `data-show-if` von MatUi; zehn Zeilen Bedingungen höchstens, fünf Plätze für Aktionen; Vorlagen mit `?template=welcome|cancelled`;
  Probelauf gegen Beispiel oder eines der letzten echten Ereignisse), `/automation/Runs` (Filter Regel/Zustand, `?id=` zeigt die Schritte).
- **API** wie im Plan; `POST rules/dry-run?eventId=`. Beschrieben in `docs/API.md`.
- **Tests:** `tests/MatBiz.Domain.Tests/Automation/` (`RuleTemplateTests`, `RuleConditionTests`), `tests/MatBiz.Tests/Rules/`
  (`AutomationFactory`, `AutomationTests`, `AutomationApiTests`, `AutomationPageTests`; der Ordner heißt `Rules`, weil
  `MatBiz.Tests.Automation` den Namensraum des Moduls verdecken würde; `AutomationDemoTests` für die Demo). Ende zu Ende
  `tests/e2e/flows/65-automation.mjs`: Modul einschalten, Vorlage „Neuer Kunde: Begrüßungsanruf“ (mit einer zweiten Bedingung auf den
  Namen der Ansicht, damit Desktop und Telefon sich nicht gegenseitig auslösen), Probelauf, Kunde anlegen, Punkt unter „Aufgaben“, Lauf im
  Protokoll; ohne Kontakte nimmt er eine Notiz des Beispielmoduls. Lokal grün (56 Prüfungen, 1360 px hell und 390 px dunkel).
- **Personal (E-13):** `staff.absence.requested`/`.decided` und `staff.employee.*` sind Auslöser, sobald das Modul an ist; `status`
  (`Requested`, `Approved` …) vergleicht ohne Groß- und Kleinschreibung, der Verweis geht auf `staff.absence`
  (`AutomationTests.The_events_of_the_staff_are_triggers_with_their_status`).
- **Seite:** Das Formular postet immer an `/automation/Edit[?id=]` (eigene `action`), weil die Antwort eines Probelaufs die Adresse
  `?handler=DryRun` trägt. Texte nach der Regel des Inhabers (22.12.): ein kurzer Satz je Hinweis.
- **Vertrag:** `tests/contracts/openapi-v1.json` nur um die Wege und Schemas von `automation` ergänzt (der Stand von `next` blieb Zeile für
  Zeile; die frisch erzeugte Datei hätte Eigenschaften anders geordnet), `events.json` um `automation.rule.*`.
- **Rechte:** Eine Regel läuft als System; deshalb prüfen `SaveAsync`, `SetActiveAsync(true)` und `RetryAsync`, ob die Person das Ereignis
  lesen darf (`IEventCatalog.MayRead`: Recht des Moduls wie bei K-17 und Recht der Datensatzart) und die Rechte der Aktionen
  (`IAutomationAction.RequiredRights`) hat, sonst `forbidden`. Auslöser, Protokoll, letzte Ereignisse und der Probelauf gegen ein echtes
  Ereignis zeigen nur Ereignisse, die die Person lesen darf.
- **Kern (eine Migration `AutomationQueues`):** `MailDelivery.CorrelationId`; `WebhookDelivery` mit `SubscriptionId` optional und `Url`,
  `SecretProtected`, `IdempotencyKey` (eindeutig je Firma), `Origin`; `IWebhookQueue`. Der `WebhookSender` sendet die Firmen eines
  Durchgangs nebeneinander (höchstens 8, je Firma 10), je Ziel einen Aufruf (siehe unten) und liest nie den Körper
  einer Antwort (`ResponseHeadersRead`, `MaxResponseContentBufferSize` 64 KB) – für Webhooks von K-07 und von Regeln.
  `IEventCatalog.MayRead`/`RightOf`, `ITodoSink.CloseAsync`. Neben V-08 (Kernmigration `EInvoice`) entsteht die Migration neu, wer später
  zusammengeführt wird.
- **Wiederholung mit Schlüssel:** Antworten mit einem neuen Geheimnis (`RuleSavedDto`) setzen `IReplayRedacted` um; `IdempotencyFilter` legt
  nur die Antwort ohne Geheimnis ab.
- **Seiten nach der Prüfung:** Das Feld einer Bedingung ist eine Auswahl der Felder des Ereignisses in Worten (`automation.FieldName.*`,
  der technische Name als Hinweis; ein unbekanntes Feld bleibt als eigene Auswahl); Regelliste und Protokoll nennen das Ereignis mit Modul
  und Beschreibung, der Typ steht nur als `title`.
- **Nach der zweiten Prüfung (23.12.2026):**
  - `kernel.todo.*` sind keine Auslöser: nicht angeboten, beim Speichern, Einschalten und Probelauf `invalid_trigger` an `EventType`, die
    Engine übergeht sie, letzte Ereignisse und Protokoll zeigen sie nicht (`AutomationApiTests.Tasks_are_no_triggers`).
  - `todo.close` schließt nur Aufgaben von Regeln; `todo` hat dafür einen eigenen Schlüssel (`AutomationTests.A_rule_closes_only_tasks_of_rules`).
  - Ein aufgegebener Aufruf eines Webhooks kommt zum Lauf zurück: `IWebhookOrigin` je Herkunft (`RuleDeliveries`), Schritt und Lauf
    `Failed`, `LastError` der Regel, `automation.rule.failed` einmal; „Erneut ausführen“ nimmt Parameter und Geheimnisse, die die Regel
    jetzt hat, und `IWebhookQueue.EnqueueAsync` stellt einen gescheiterten Aufruf mit demselben Schlüssel neu ein
    (`AutomationTests.A_webhook_that_is_given_up_fails_its_run`).
  - Ausschalten, Löschen, eine neue Adresse und die Bremse beenden die wartenden Aufrufe der Regel (`IWebhookQueue.CancelAsync`, Umschlag
    und Geheimnis geleert); ein Modul, das aus ist, beendet der Sender (`AutomationTests.A_rule_that_is_switched_off_sends_nothing_more`).
  - Der `WebhookSender` (auch für K-07) nimmt je Firma den ältesten fälligen Aufruf jedes Ziels, lässt ein Ziel in der Pause nach einem
    Fehler aus und beginnt jeden Durchgang nach der Firma, die zuletzt dran war; jedes Ergebnis wird sofort gespeichert
    (`AutomationTests.Two_dead_receivers_do_not_stop_a_third_company`, `A_sender_that_is_stopped_keeps_what_it_sent`).
  - Kein Lauf für Ereignisse älter als `keepRunsDays` (`AutomationTests.A_run_that_was_cleaned_up_does_not_run_again`).
  - Seiten: Knöpfe in Tabellenzeilen und Vorlagen ohne Linie (`mat-table__actions`, `mat-actions`), Schritte nennen die Aufgabe beim Titel
    (mit Verweis auf den Datensatz) und die Mail bei den Empfängern statt eines Schlüssels, Nummer im Text, „1 Versuch“/„1 Lauf“, das
    Ergebnis des Probelaufs steht oben, „Aufgabe“ wie im Menü (englisch „task“), Abstand vor „Beispiel“.
- **Vorschlag P-15:** Webhook-Ziele auf gehosteten Servern auf öffentliche Adressen beschränken (Adressen im eigenen Netz bleiben erlaubt).
- **Für später:** Statusübergänge von Belegen (`IDocuments.TransitionAsync`) als `IAutomationAction` im Kern oder je Modul; Nutzlasten,
  die eine Regel braucht (etwa die E-Mail eines Kontakts), erweitert das besitzende Modul.
