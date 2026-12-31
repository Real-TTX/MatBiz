# Client-API von MatBiz (`/api/apps/v1`)

Die eine Tür für den Desktop-Client, das Telefon und fremde Programme (Paket K-16, ARCHITECTURE 5.5). Die Weboberfläche nutzt dieselben
Dienste, nicht diese API. Der Vertrag steht als OpenAPI unter `/openapi/v1.json`; der angenommene Stand liegt in
`tests/contracts/openapi-v1.json`. **v1 wird nur erweitert**: Wege, Operationen und Felder kommen dazu, nie weg (Vertragstest
`ContractTests.The_client_API_stays_backward_compatible`; nach einer gewollten, verträglichen Änderung `MATBIZ_UPDATE_CONTRACTS=1 dotnet test`).

Für .NET gibt es den Client `MatBizClient` im Paket `MatBiz.Contracts` (Namensraum `MatBiz.Contracts.Client`, ohne ASP.NET, trimmbar).

## Anmeldung eines Geräts

Ein Gerät meldet sich im Browser an (wie MatDo und `Matthix.Apps/docs/LOGIN.md`, Schritt 4). **Jede Person erlaubt Geräte für ihr eigenes
Konto**; der Schlüssel hat die Rechte dieser Person.

1. `POST device/start` (ohne Schlüssel) mit `{ "client": "matbiz-desktop", "deviceName": "ANNA-PC", "platform": "windows" }`
   → `200 { deviceCode, userCode: "WXYZ-1234", verificationUrl, interval: 3, expiresIn: 600 }`. Die Adresse ist `MAT_PUBLIC_URL`, sonst die
   der Anfrage. Der Code hat vier Buchstaben ohne `O`, `I`, `L`, einen Strich und vier Ziffern.
2. Das Gerät zeigt `userCode` und öffnet `verificationUrl` (`/Account/Devices/Link?code=…`). Die Person meldet sich an (auch über
   MatIdentity; der Weg zurück bleibt erhalten), vergleicht den Code und wählt „Erlauben" oder „Ablehnen". Ohne gültigen Code fragt die
   Seite danach; Groß- und Kleinschreibung und der Strich sind egal.
3. `POST device/poll` (ohne Schlüssel) mit `{ "deviceCode" }`, alle `interval` Sekunden:
   - `428 authorization_pending`: noch niemand hat entschieden;
   - `200 { token, accountName }`: genau einmal, danach gilt der Code nicht mehr;
   - `400 access_denied`: abgelehnt;
   - `400 expired_token`: abgelaufen, unbekannt, schon abgeholt oder das Konto ist gesperrt.
4. `DELETE device` (mit Schlüssel): Das Gerät meldet sich selbst ab, `204`; der Schlüssel gilt sofort nicht mehr.

`start` und `poll` zusammen höchstens 30 je Minute und Adresse. Die Fehler dieser beiden Aufrufe tragen zusätzlich `error` (= `code`) und
`message` (= `detail`), weil MatKit und `MatDeviceClient` diese Felder lesen.

Meldet sich dasselbe Programm am selben Gerät (Person, `client`, `deviceName`) neu an, ersetzt es das alte Gerät. Gespeichert wird vom
Schlüssel und vom Gerätecode nur der SHA-256. Unter „Verbundene Geräte" (`/Account/Devices`) sieht die Person ihre Geräte und trennt sie;
ein Verwalter der Installation trennt über `IDevices.RevokeAnyAsync` auch fremde (Audit `connections.device.revoked`). Eine Änderung des
Passworts trennt keine Geräte; „Trennen" und ein gesperrtes Konto beenden den Schlüssel sofort.

## Kopfzeilen

| Kopfzeile | Bedeutung |
|---|---|
| `Authorization: Bearer mbz_…` | Schlüssel eines Geräts. `Bearer mbk_…` ist ein API-Schlüssel eines fremden Programms (K-04): eine Firma, seine Rechte, keine Person. Der Cookie des Browsers gilt hier nie. |
| `X-MatBiz-Company: <id>` | Die Firma der Anfrage (ihre `id` aus `me`). Fehlt sie, gilt die einzige Firma der Person, bei mehreren die zuletzt im Web gewählte. Eine Firma, in der der Schlüssel nicht arbeiten darf: `403 company_forbidden`. |
| `Idempotency-Key: <uuid>` | Für `POST`, `PUT`, `PATCH`, `DELETE`, höchstens 100 Zeichen (siehe unten). |
| `Accept-Language` | Sprache der Fehlertexte, wenn der Schlüssel keiner Person gehört; sonst gilt die Sprache des Kontos. |

Der Browser kennt die Firma des Programms nicht: Damit eine Seite dort in ihr aufgeht, öffnet das Programm `/Company/Open/<id der Firma>?returnUrl=<lokaler Pfad>`.

Jede Antwort trägt `Cache-Control: no-store`. Alle Aufrufe außer `device/start` und `device/poll`: höchstens 600 je Minute und Schlüssel.
Ein Körper darf höchstens 4 MB groß sein (Dateien haben ihre eigene Grenze).

## Fehler

Jeder Fehler ist `application/problem+json`, nie eine HTML-Seite und nie die Anmeldeseite:

```json
{ "type": "…#conflict", "title": "conflict", "status": 409, "detail": "Jemand hat das inzwischen geändert. …", "code": "conflict", "field": null, "current": { … } }
```

`code` ist fest und englisch, `detail` in der Sprache der Person. `field` nennt das Feld der Eingabe, `current` den Datensatz, wie er jetzt
gespeichert ist (nur bei `409 conflict`, dazu `currentRevision`).

| Status | `code` | Wann |
|---|---|---|
| 400 | `invalid_json` | Der Körper ist kein gültiges JSON (oder passt nicht zur Form). |
| 400 | `invalid_value` | In der Abfrage, einem Formularfeld oder im JSON steht ein NUL-Zeichen (`%00`, `\u0000`). |
| 401 | `unauthorized` | Kein, ein falscher oder ein getrennter Schlüssel (mit `WWW-Authenticate: Bearer`). |
| 403 | `forbidden` | Das Recht fehlt. |
| 403 | `company_forbidden` | Die Firma aus `X-MatBiz-Company` ist nicht erlaubt. |
| 404 | `not_found` | Den Weg oder den Datensatz gibt es nicht. |
| 404 | `module_off` | Das Modul ist in dieser Firma aus. |
| 409 | `conflict` | Die `revision` ist veraltet; `current` trägt den Stand. |
| 409 | `id_taken` | Die gewählte `id` gehört schon einem Datensatz, den es nicht mehr gibt oder der nicht zu sehen ist: eine neue wählen. |
| 409 | `idempotency_in_progress` | Die erste Anfrage mit diesem `Idempotency-Key` läuft noch. |
| 413 | `too_large` | Der Körper ist zu groß. |
| 415 | `http_415` | Der Körper ist kein JSON, oder JSON in einem anderen Zeichensatz als UTF-8 (`charset=utf-16`). |
| 422 | `invalid` (oder ein genauerer Code wie `required`, `too_long`) | Eine Regel sagt nein; `field` nennt das Feld. |
| 422 | `idempotency_mismatch` | Derselbe `Idempotency-Key` kam mit einem anderen Körper. |
| 422 | `invite_failed` | Die Einladung eines Kontos ging nicht in die Warteschlange (K-24); `detail` sagt warum, `account` nennt das Konto, das bleibt. |
| 429 | `rate_limited` | Zu viele Anfragen. |

`MatBizClient` macht daraus eine `MatBizApiException(Status, Code, Message, Field, Current)`.

## `GET me`

```json
{
  "person": { "id": "…", "name": "Anna Berg", "email": "anna@example.com", "language": "de", "timeZone": "Europe/Berlin" },
  "device": { "id": "…", "client": "matbiz-desktop", "name": "ANNA-PC" },
  "server": { "name": "MatBiz", "version": "0.1.42-20261222", "time": "2026-12-22T08:00:00Z" },
  "companies": [ { "id": "…", "name": "Klangwerk HiFi GmbH" } ],
  "company": { "id": "…", "name": "Klangwerk HiFi GmbH", "country": "DE", "currency": "EUR", "smallBusiness": false },
  "rights": [ "contacts.read", "…" ],
  "modules": [ { "id": "contacts", "name": "Kontakte", "area": "sales", "icon": "users", "order": 10 } ],
  "features": [ "contacts.groups" ]
}
```

`rights`, `modules` und `features` gelten für die Firma der Anfrage. Ein Modul, das aus ist oder in dem die Person kein Recht hat, kommt nicht
vor, ebenso seine Features; ein Feature mit Bedingung (`Feature<TCondition>`, `IFeatureCondition`) nur, wenn sie erfüllt ist. Der Client
zeigt, was hier steht. Bei `smallBusiness` rechnet er Artikelpreise nicht zwischen netto und brutto um.

## `GET changes?since=<cursor>`

```json
{ "cursor": "…", "hasMore": false, "full": true,
  "changes": [ { "module": "contacts", "type": "contacts.contact", "id": "…", "revision": 3, "deleted": false, "changedAt": "…", "record": { … } } ] }
```

- Höchstens 2000 Einträge je Antwort, von jedem Datensatz nur der neueste; `hasMore` sagt, ob gleich mehr bereitliegt.
- `record` ist der Datensatz, wie ihn das `GET` seines Moduls liefert (über `IChangeRecords` des Moduls). Er fehlt bei `deleted: true` und
  bei einer Art ohne `IChangeRecords`; dann holt der Client den Datensatz über das Modul.
- Ohne Cursor oder mit einem unbrauchbaren (andere Firma, eine ältere Fassung des Servers, seither Module geschaltet, Rechte oder `items.usePurchasePrices` geändert oder eine Sicherung zurückgespielt)
  beginnt die Antwort von vorn mit `full: true`: Der Client verwirft seinen Cache dieser Firma. Der Cursor ist undurchsichtig und gilt für
  eine Firma.
- Der Strom liest nur abgeschlossene Vorgänge in ihrer Reihenfolge (`kernel.ChangeLog`, K-01): Ein spät bestätigter Vorgang wird nie
  übersprungen. Ein Datensatz kann zweimal kommen; die `revision` entscheidet. Mit derselben `revision` gilt der spätere: Was ein Datensatz von einem
  anderen zeigt (`mainContactId` eines Kontakts), ändert sich ohne neue `revision`.
- Was die Person nicht lesen darf und was zu einem ausgeschalteten Modul gehört, kommt nicht vor.

## Regeln der Modul-Endpunkte

Jedes Modul hängt seine API unter `/api/apps/v1/<modul>/…` (`IModuleApi`, Schlagwort im OpenAPI = Modul); alles andere gehört dem Kern
(`src/MatBiz.Web/Api/Kernel`). Ein Architekturtest prüft das.

- **Lesen:** `GET <modul>/<art>?q=&sort=&dir=&page=&pageSize=&<filter>=` (eine Liste, K-12: Antwort `PageResult` mit `items`, `total`,
  `matching`, `page`, `pageSize`; `pageSize` höchstens 200, eine Seite hinter dem Ende wird die letzte, ein Wert, den die Liste nicht anbietet,
  wird verworfen; was eine Liste anbietet, beschreibt ihr `ListDefinitionDto`; Vertrag `tests/contracts/lists.json`), `GET <modul>/<art>/{id}`.
- **Anlegen:** `POST <modul>/<art>`. Der Körper darf die `id` tragen, die der Client gewählt hat (eine uuid). Kommt dieselbe `id` noch
  einmal, antwortet die API `200` mit dem schon angelegten Datensatz statt eines Fehlers (`ApiRevision.CreateAsync`); so ist Anlegen auch
  nach den 24 Stunden des `Idempotency-Key` wiederholbar. Nummern vergibt immer der Server.
- **Ändern und Löschen:** `PUT` und `DELETE` tragen im Körper die `revision`, die der Client gesehen hat. Weicht sie ab, antwortet die API
  `409 conflict` mit `current` und speichert nichts (`ApiRevision.ChangeAsync`).
- **Aktionen an Belegen:** `POST <modul>/<art>/{id}/actions/{action}`. Welche Aktionen gerade erlaubt sind, steht im Datensatz
  (`DocumentDto.Actions`). Eigene Wege wie `/issue` gibt es nicht.
- **Dateien:** PDF, XML und Anhänge als Download (`MatBizClient.GetFileAsync`), immer `attachment` mit `nosniff`.
- **`Idempotency-Key`:** Dieselbe Anfrage mit demselben Schlüssel und demselben Körper bekommt dieselbe Antwort und ändert nichts ein
  zweites Mal (Kopfzeile `Idempotent-Replayed: true`); mit anderem Körper `422 idempotency_mismatch`, solange die erste läuft
  `409 idempotency_in_progress`. Ein Schlüssel gilt 24 Stunden je Schlüssel der Anfrage und Firma. Ein Aufruf mit Schlüssel läuft zu Ende, auch
  wenn der Client inzwischen aufgegeben hat; fragt er noch einmal, bekommt er dessen Antwort. Bleibt sie zehn Minuten aus, ist der Aufruf mit
  dem Server abgebrochen, und der nächste mit diesem Schlüssel läuft.
- **Rechte:** Ein Endpunkt nennt sein Recht (`.RequireRight("…")`); ohne es `403 forbidden`. Ein Gerät hat die Rechte seiner Person in der
  Firma der Anfrage.

## Endpunkte des Kerns

Neben `me` und `changes`: `companies`, `company` (Stammdaten, Bankkonten, Logo), `account`/`accounts`, `rights`, `roles`, `people`,
`modules` (schalten), `numbers`, `settings`, `fields`, `lookups`, `events`, `webhooks`, `audit`, `attachments`, `files`, `mail`, `search` und
`records` (K-13: die Suche über alle Module, die Arten von Datensätzen, ein Datensatz in Kürze, Aktionen und Reiter anderer Module), `views`
(gespeicherte Ansichten der Person, K-12), `notifications` (nur die der Person; ein Schlüssel bekommt `422 no_person`), `todos` („Zu erledigen“:
eigene Punkte mit `POST`, `PUT` mit `revision`, `DELETE`; jeder sichtbare Punkt mit `…/close` und `…/reopen`), `home` („Heute“, K-18:
`GET home?period=week|month|quarter|year`, dieselben Kacheln in derselben Reihenfolge wie die Seite, Werte formatiert und roh). Ihre Formen
stehen in `/openapi/v1.json`. Ein Verwalter legt mit `POST accounts` und `"invite": true` ein Konto ohne Kennwort an und lädt es ein;
`POST accounts/{id}/invite` sendet die Einladung erneut (K-24). Kennwörter gehen nie über die API.

`company/stationery` (V-07): `GET` und `PUT` (`StationeryInput` mit `revision` im Körper; Design, Kopf, Logogröße, Akzent, Gruß, bis zu vier
Spalten des Fußes mit Platzhaltern), `POST company/stationery/sample` zeichnet mit dem Körper eine Musterrechnung (Seite 1 als PNG), alle mit
`kernel.company.manage`. Codes am Feld: `invalid`, `invalid_color`, `too_long`, `too_many`.

`payment-terms` (V-04): `GET payment-terms` (jedes Mitglied; eine Firma ohne Zahlungsbedingungen bekommt zuerst „Sofort", „14 Tage netto"
(Vorgabe), „30 Tage netto" und „14 Tage netto, 2 % Skonto in 7 Tagen"), `PUT payment-terms` mit `PaymentTermInput` (`id` und `revision` im
Körper; eine neue `id` legt an) und `DELETE payment-terms/{id}`, beide mit `kernel.company.manage`.

`transfer` (K-21): `GET transfer/targets` und `GET transfer/sources` nennen, was die Person importieren und exportieren darf (Recht
`kernel.transfer.import` bzw. `kernel.transfer.export` und das Recht des Ziels oder der Quelle; ein Modul, das aus ist, fehlt).
`POST transfer/imports/{type}` nimmt eine CSV-Datei (`multipart/form-data`, Feld `file`; `;`, `,` oder Tab, UTF-8 oder Windows-1252,
höchstens `Transfer:MaxRows` Zeilen und `Transfer:MaxSizeMb` MB), ordnet die Spalten über ihre Überschriften zu und antwortet mit
`ImportSummaryDto` (`rows`, `valid`, `invalid`, `imported`, `failed`, `errors` mit `line` der Datei, `field`, `message`); mit `dryRun=true`
prüft sie nur und speichert nichts. Codes: `413 too_large`, `422 too_many_rows`, `not_csv`, `empty`, `required` (`field: mapping`).
`GET transfer/exports/{type}` liefert die Quelle als CSV (Semikolon, UTF-8 mit BOM, `attachment`) und nimmt die Namen ihrer Liste mit
(`q`, Filter, `sort`, `dir`), ohne Seitengrenze.

## Belege (V-04)

Jede Belegart eines Moduls hängt unter `/api/apps/v1/<modul>/<segment>` (`DocumentApi.MapDocumentType(group, typeId)` im `IModuleApi`
des Moduls), alle über `IDocuments` des Kerns:

| Weg | Was |
|---|---|
| `GET` | Liste (`q`, `state`, `phase`, `contact`, `from`, `to`, `page`, `pageSize` bis 200) → `DocumentPage` |
| `POST` | Entwurf anlegen (`DocumentInput`, darf die `id` wählen); bei `NumberAt.Created` gleich mit Nummer |
| `POST calculate` | rechnet `DocumentInput` durch, ohne zu speichern |
| `GET/PUT/DELETE {id}` | lesen, ändern (der ganze Beleg, `revision` im Körper), löschen (nur Entwürfe; Körper `{ "revision": … }`) |
| `POST {id}/actions/{action}` | Übergang (`{ "revision", "reason" }`); welche gehen, steht in `DocumentDto.Actions`; ein Grund bei einer Aktion, die keinen will oder anbietet, wird verworfen; ein festgeschriebener Gegenbeleg ist endgültig und lässt sich nicht stornieren (`422 action_not_allowed`) |
| `POST {id}/counter` | Gegenbeleg als Entwurf (`CounterInput`: ohne `lines` Storno, mit `lines` Korrektur; ein Storno, das beim Festschreiben etwas offen lässt, wird zur Korrektur; mit derselben `id` noch einmal: `200` und der vorhandene) |
| `POST from` | Nachfolger aus festgeschriebenen Quellen (`SuccessorInput`; die Art ist die des Wegs); `supplyDate` und `fields` gelten vor denen der Quelle, ein Feld mit falschem Wert ist `422 field_invalid`; eine Quelle mit `discountAmount` nur allein, sonst `422 sources_differ` |
| `GET {id}/chain` | Vorgänger, Nachfolger, Gegenbelege, soweit die Person deren Belegart lesen darf |
| `GET {id}/open-quantities?target=` | je Position `quantity`, `taken`, `drafted`, `open` für die Zielart (braucht deren Leserecht); bei einem Abzug alle negativ; am Auftrag darf `target` fehlen, dann sind es die Lieferscheine (W-02) |
| `GET {id}/pdf` | das PDF (V-07): ein Entwurf frisch mit Stempel „ENTWURF“, ein festgeschriebener Beleg die beim Ausstellen abgelegten Bytes; bei `EInvoiceFormat` `Zugferd` ein PDF/A-3 mit `factur-x.xml` (V-08) |
| `GET {id}/xml` | das XML der E-Rechnung (V-08, `application/xml`), beim Festschreiben abgelegt und unveränderlich; ein Entwurf und ein Beleg ohne E-Rechnung: `422 no_einvoice` |
| `GET {id}/preview?page=1&dpi=110` | eine Seite als PNG (bis Seite 100, `dpi` 72 bis 300, für den Druck im Client), Kopfzeile `X-Page-Count`; ein festgeschriebener Beleg aus dem abgelegten Druckmodell |
| `GET {id}/files` | was mit dem Beleg abgelegt ist (`DocumentArtifactDto`: `Pdf`, `PrintModel`, `Xml` mit `profile` `zugferd-en16931` oder `xrechnung`, je mit Hash) |

Codes: `document_issued` (festgeschrieben, unveränderlich), `document_problems` (Festschreiben verweigert; die Probleme stehen im Beleg,
`DocumentDto.Problems`), `action_not_allowed`, `counter_not_allowed`, `quantity_exceeds_open`, `sources_differ`, `source_not_issued`,
`predecessor_not_allowed`, `module_off`, `einvoice_incomplete` (V-08: Festschreiben verweigert, weil der E-Rechnung etwas fehlt; die
Codes der Funde stehen in `field`, kommagetrennt, z. B. `einvoice_buyer_reference_missing`), `no_einvoice`; als Problem am Entwurf
auch `source_cancelled` (der Ursprungsbeleg ist inzwischen storniert), `contact_missing` (weder `contact` noch `billingAddress` hat einen Namen)
und `counter_quantity_sign` (die Menge eines Gegenbelegs hat das umgekehrte Vorzeichen der Position des Originals). Ein `reason` hat höchstens
1000 Zeichen (`422 too_long`, `field: reason`). An einem Gegenbeleg ändert `PUT` keine Preise, keinen Rabatt,
keinen Steuerfall, keinen Käufer und keine seiner Anschriften (`billingAddress`, `shippingAddress`): Sie bleiben die des Originals; fehlt
`buyerReference`, bleibt auch dessen Leitweg-ID; fehlt `supplyDate`, bleiben `supplyDate` und `supplyDateTo` zusammen, wie sie waren.

Der Steuerfall folgt dem, was der Beleg verkauft oder einkauft: `POST prepare` nennt den Fall des Kontakts, sonst den für Ware; `POST line` gibt einer Leistung ihren
eigenen (`taxCase` der Position), wenn sie im Land des Partners anders versteuert wird. Haben alle Positionen denselben, wird er beim Speichern der des Belegs. Wer
`taxCase` am Beleg weglässt, bekommt den Vorschlag nach den Artikeln der Positionen. Ein Fall, der dem Vorschlag nicht entspricht, bleibt. Kann MatBiz nicht erkennen,
ob es Ware oder Leistung ist (Position ohne Artikel), steht `tax_supply_unclear` als Hinweis im Beleg; er hält das Festschreiben nicht auf.

Mehrere Quellen in `POST from` haben denselben Käufer, Preismodus, Steuerfall (oder die beiden für Ware und Leistung), dieselbe Währung und denselben Prozentrabatt. Ein Rabatt als
Betrag gehört zu einem Beleg: Hat eine der Quellen einen, antwortet der Server mit `sources_differ` (`field: Sources`); übernimm sie einzeln.
Ein Nachfolger bekommt vom Betrag den Anteil nach dem Wert seiner Positionen, der letzte den Rest, ein Abzug seinen mit umgekehrtem Vorzeichen.

E-Rechnung (V-08): `DocumentInput.EInvoiceFormat` (`None`, `Zugferd`, `XRechnung`; nur bei einer Belegart mit `SupportsEInvoice`, sonst
`422 invalid` am Feld) und `BuyerReference` (Leitweg-ID, höchstens 100 Zeichen; leer übernimmt die des Kontakts). Die Vorgabe der Firma steht in
der Einstellung `doc.einvoice.defaultFormat` des Kerns; wer sie am Beleg anwendet, entscheidet V-09. Der Vertrag der Wege und Formen liegt in `tests/contracts/documents.json`.

Eine Belegart mit `showPrices: false` (W-02: der Lieferschein) hat für niemanden Preise in Beleg, Liste, Kette und Verlauf; eine mit `onlyFromSource: true`
entsteht nur aus einem anderen Beleg (`422 source_required`) und nimmt keine eigenen Artikelpositionen an. Ihre Liste findet mit `q` auch die Nummer
des Belegs, aus dem sie entstand.

Was eine Belegart nicht hat, speichert sie auch nicht (V-06): `hasSupplyDate`, `hasValidUntil` und `hasDueDate` an `DocumentTypeDto` sagen, ob es
Leistungsdatum, „Gültig bis" und Fälligkeit gibt; ein trotzdem gesendeter Tag wird verworfen. `offersReason` an einer Aktion heißt: ein Grund
ist möglich, `requiresReason`: er ist Pflicht.

### Belege senden und freigeben (V-11)

Jede Belegart mit `canBeSent` (`DocumentTypeDto`; heute `sales/quotes`, `sales/orders`, `sales/deliveries`, `invoicing/invoices`,
`invoicing/credit-notes`) hat unter `{id}` dieselben Wege. Gesendet und freigegeben wird nur ein ausgestellter, nicht stornierter Beleg
(`422 document_not_issued`, `document_cancelled`). `dispatches` und die Liste `shares` brauchen das Leserecht der Belegart, alles andere ihr Schreibrecht.

| Weg | |
|---|---|
| `GET {id}/mail` | was eine Mail jetzt wäre (`DispatchProposalDto`): Empfänger, Betreff und Text in der Sprache des Belegs, Anhänge, `attempt`, die Mail, auf die es ankommt (`last`: eine wartende, sonst die neueste gesendete oder unklare, sonst die neueste), eine danach gescheiterte (`failed`), `canMail`, `canLink`, `recipientFixed` |
| `POST {id}/send` | stellt die Mail in die Warteschlange (`DispatchInput`; was fehlt, kommt aus dem Vorschlag, ein leerer Text bleibt leer, ein leerer Betreff ist `422 required`). Angehängt wird, was beim Ausstellen abgelegt wurde: das PDF, bei einer XRechnung zuerst das XML |
| `POST {id}/sent` | vermerkt einen Versand ohne MatBiz (`channel`: `Post`, `Handover`, `Client`; `note`) |
| `GET {id}/dispatches` | alle Versuche, der neueste zuerst: `state` `Waiting`, `Sent`, `Failed` (mit `error`), `Unclear` |
| `GET {id}/shares`, `POST {id}/shares` | die Freigabelinks (`ShareInput`: 1 bis 365 Tage, Kennwort ab 6 Zeichen); `url` steht nur mit Schreibrecht, nur an einem gültigen Link und nie für jemanden, der die Preise auf dem Papier nicht sehen darf |
| `DELETE {id}/shares/{shareId}` | zieht den Link zurück, die Antwort ist die Freigabe |

- Nie zweimal dieselbe Mail: Der Client schickt `attempt` aus `GET {id}/mail` zurück. Wartet schon eine, ist die Antwort `422 mail_waiting`; ging inzwischen
  eine andere hinaus, `mail_changed`. Ohne `attempt` geht nur eine Mail hinaus, solange keine des Belegs gesendet oder unklar ist (sonst `mail_sent`,
  `mail_unclear`). `Unclear`: Ob die Mail ankam, weiß niemand; das bleibt so, bis sie sicher hinausging, und von selbst geht sie nie noch einmal hinaus.
- Wird der Beleg storniert, während seine Mail wartet, geht sie nicht mehr hinaus (`Failed`).
- `recipientFixed`: Das Papier zeigt Preise, die der Aufrufer nicht sehen darf (Lieferschein, W-02). Er sendet es nur an die vorgeschlagenen Adressen, jede andere ist
  `422 recipient_fixed`; einen Link legt er nicht an (`403`).
- `firstSentDate` und `lastSentDate` am Beleg setzt erst die Mail, die wirklich hinausging (mit ihrem Tag in der Zeitzone der Firma), oder `sent`; beide stehen nicht im Hash, erhöhen aber `revision`.
- Ein Link braucht die öffentliche Adresse der Installation (`422 public_url_missing`). Weitere Codes: `mail_not_configured`, `mail_bad_address`, `nothing_to_send`.
- Die Seite `/s/{token}` hinter dem Link braucht keine Anmeldung und gehört nicht zur Client-API. Ihr Token steht in keinem Ereignis und in keiner Änderung.
  Sie zeigt höchstens die ersten zehn Seiten als Bild, das PDF hat alle.

### MatPaper (C-07)

Unter `/api/apps/v1/archive`: was MatBiz in MatPaper ablegt, und die Belege, die dort für MatBiz markiert sind. Rechte: `kernel.archive.read`, `kernel.archive.manage`. Ohne
Verbindung antwortet nur `status`, alles andere `409 archive_not_connected`. Adresse und Schlüssel gibt es nur im Browser; kein Weg nennt sie.

| Weg | Was |
|---|---|
| `GET status` | `ArchiveStatusDto`: verbunden, ob abgelegt wird (`files`), was wartet und fehlschlug, neue Belege, der letzte Abruf |
| `GET jobs` | die Dateien auf dem Weg nach MatPaper (Liste, K-12) → `PageResult<ArchiveJobDto>` |
| `POST jobs/{id}/retry` | versucht eine gleich noch einmal; eine abgelegte bleibt, wie sie ist |
| `GET receipts` | die geholten Belege (Liste, K-12) → `PageResult<PaperReceiptDto>` |
| `GET receipts/{id}/file` | die Datei, immer als Anhang mit `nosniff` |
| `POST receipts/pull` | holt jetzt → `PullResultDto`; mit `complete: false` war die Liste nicht zu lesen, oder der Lauf hörte früher auf, weil MatPaper nicht antwortet oder zu lange braucht: Dann gilt nichts als „nicht mehr da", und der nächste Lauf macht weiter; `again`: eine Datei scheiterte zum ersten Mal, als wäre MatPaper weg, der nächste automatische Lauf kommt nach höchstens einer Stunde (`409 archive_no_tag`, `busy`) |
| `PUT receipts/{id}/status?revision=` | `{ "status" }`: `New`, `Done` oder `Postponed` |
| `POST receipts/{id}/take` | macht daraus einen Entwurf; heute eine Eingangsrechnung (`409 archive_no_taker`, wenn kein Modul es für den Aufrufer kann). Dieselbe Datei ergibt denselben Entwurf, nach dem Löschen oder Ablehnen einen neuen. `takenHref` nur, wenn der Aufrufer ihn öffnen darf |

## Endpunkte der Module

### `items` (Artikel & Leistungen, V-02)

- `GET items?q=&kind=goods|service&status=active|inactive|discontinued&category=<id>&page=` (Liste, K-12; Suche in Nummer, Name, GTIN,
  Herstellernummer; eine Kategorie schließt ihre Unterkategorien ein), `POST items`, `GET/PUT/DELETE items/{id}` (`PUT`/`DELETE` mit
  `revision`). Ohne `number` vergibt der Server die nächste Nummer des Kreises `items.goods` (`A-00001`) bzw. `items.service` (`L-00001`);
  eine mitgeschickte Nummer muss in der Firma frei sein (`422 number_taken`). Der Artikel trägt die Satzklasse (`rateClass`: `standard`,
  `reduced`, `zero` …), nie einen Prozentsatz; `priceMode` sagt, ob `salesPrice` und die weiteren Preise netto oder brutto sind.
  `purchasePrice` und `margin` stehen nur mit dem Recht `items.purchase_prices` in den Antworten, sonst `null`; ohne das Recht bleibt ein
  gespeicherter Einkaufspreis beim `PUT` unverändert. Eine Leistung hat nie `gtin`, Gewicht, Maße oder `tracksStock`.
- `GET items/defaults` (`items.read`): womit ein neuer Artikel beginnt (`rateClass`, `priceMode`, `goodsUnit`, `serviceUnit`; `kind`, womit ein Formular beginnt, ohne Angabe bleibt ein Artikel Ware), und `usesPurchasePrices`, ob die Firma
  Einkaufspreise führt.
- `GET/POST items/{id}/prices`, `DELETE items/{id}/prices/{priceId}`: Staffel ab `minQuantity`, `priceGroup` (ein Wert von `contacts.group`,
  nur wenn das Modul Kontakte an ist), `validFrom`/`validTo`. Auch hier darf der Körper die `id` tragen: noch einmal gesendet, kommt der vorhandene Preis (`200`).
- `GET/POST items/{id}/images` (`multipart/form-data`, Feld `file`, dazu `altText`; PNG, JPEG, WebP, GIF bis 5 MB, höchstens 20),
  `PUT items/{id}/images/order` (`{ "order": [ids] }`, das erste ist das Hauptbild), `GET items/{id}/images/{imageId}/content`,
  `DELETE items/{id}/images/{imageId}`.
- `GET items/{id}/variants`, `PUT items/{id}/variant-options` (`{ "options": [{ "name", "values" }] }`, höchstens 3 Merkmale mit 20 Werten),
  `POST items/{id}/variants` (legt die fehlenden Kombinationen als eigene Artikel an und gibt sie zurück). Ein Merkmal mit neuem Namen an
  derselben Stelle und mit gemeinsamen Werten gilt als umbenannt: die vorhandenen Varianten behalten ihre Werte.
- `GET/POST items/categories`, `PUT/DELETE items/categories/{id}`: Baum über `parentId`, Name je Ebene eindeutig (`409 name_taken`), nie
  unter sich selbst (`422 below_itself`); Löschen behält die Artikel und hebt die Unterkategorien eine Ebene höher (`409 name_taken`, wenn es
  dort eine mit demselben Namen gibt).
- `GET items/{id}/line?quantity=&priceGroup=&day=&supplyDay=&priceMode=Net|Gross`: was eine Belegposition übernimmt (Text, Einheit, Satzklasse, der
  passende Preis im verlangten Preismodus); dieselbe Antwort wie `IItemReader.LineAsync`. `day` ist das Belegdatum (welcher Preis gilt), `supplyDay`
  der letzte Tag der Leistung (mit welchem Satz umgerechnet wird; ohne Angabe `day`). Ein Kleinunternehmer rechnet nicht um: netto ist gleich brutto.

### `contacts` (Kontakte, V-01)

Firmen und Personen in einem Stamm; ein Kontakt ist Kunde, Lieferant, beides oder keins (Interessent). Rechte `contacts.read`, `contacts.write`,
`contacts.delete`, `contacts.export`.

- `GET contacts?q=&role=customer|supplier|lead&kind=company|person&status=lead|active|inactive|locked&group=&page=&pageSize=` (Liste
  `contacts.contacts`; `q` sucht in Name, Nummer, E-Mail, Ort und USt-IdNr.), `GET contacts/{id}` (`ContactDto`).
- `POST contacts` (`ContactInput`; `number` leer nimmt die nächste aus dem Nummernkreis `contacts.contact`, eine eigene muss frei sein:
  `422 number_taken`), `PUT contacts/{id}` mit `revision`. Die Antwort nennt in `warnings` `duplicate_suspected`, wenn ein anderer Kontakt
  dieselbe USt-IdNr. oder denselben Namen und dieselbe Postleitzahl hat; gespeichert wird trotzdem. `group` und `priceGroup` sind Schlüssel der
  Werteliste `contacts.group`, sonst `422 not_in_list`.
- `DELETE contacts/{id}` mit `revision`: `204`, oder `200` mit dem gesperrten Kontakt (`status: Locked`), wenn ein Beleg in der
  Aufbewahrungsfrist ihn nennt (`IContactUsage`); ein gesperrter Kontakt antwortet auf Änderungen mit `422 locked`.
- `GET contacts/defaults` (`contacts.read`): womit ein neuer Kontakt beginnt (`country`).
- `mainContactId` und `mainContactName` im `ContactDto`: bei einer Firma ihre Hauptansprechperson, bei einer Person ihre Hauptfirma (die erste ihrer Verknüpfungen).
- `GET/POST contacts/{id}/addresses`, `PUT/DELETE contacts/{id}/addresses/{addressId}` (Art `Billing`, `Shipping`, `Other`; die erste einer
  Art ist Vorgabe, eine neue Vorgabe löst die alte ab, `city` ist Pflicht). Der Körper des `POST` darf die `id` tragen, auch bei `notes`.
- `GET/POST contacts/{id}/persons` (`LinkInput` mit `personId`; höchstens ein `isPrimary` je Firma), `DELETE contacts/{id}/persons/{personId}`
  (die Person bleibt), `GET contacts/{id}/companies` (die Firmen einer Person).
- `GET/POST contacts/{id}/notes` (`Note`, `Call`, `Meeting`, `Mail`; Text höchstens 4000 Zeichen; `author` ist, wer den Eintrag schrieb, `null` MatBiz selbst), `DELETE contacts/{id}/notes/{noteId}`.

Codes der Regeln (`422`, mit `field`): `required`, `too_long`, `invalid`, `not_in_list`, `parent_self`, `parent_descendant`,
`parent_unknown`, `number_taken`, `kind_linked`, `not_person`, `not_company`, `locked`.

### `sales` (Angebote & Aufträge, V-06)

Zwei Belegarten des Belegkerns (siehe „Belege"): `sales/quotes` (`sales.quote`) und `sales/orders` (`sales.order`), je mit allen Wegen der
Tabelle dort. Rechte je Art: `sales.quotes.read|write|issue`, `sales.orders.read|write|issue`. Beide haben ihre Nummer schon als Entwurf.

- Angebot: `draft` → `send` → `sent` → `accept` → `accepted` oder `reject` → `rejected` (Grund möglich).
- Auftrag: `open` → `confirm` → `confirmed` → `complete` → `completed`; `cancel` (Grund Pflicht) aus `open` und `confirmed` →
  `cancelled`. `partlyDelivered` und `delivered` sind keine Aktionen, sie folgen den Lieferscheinen (W-02); von dort geht nur `complete`.
  Der Wunschtermin steht in `fields.deliveryDate` (`yyyy-MM-dd`).
- `POST sales/quotes/{id}/order` (`{ "lines": [{ "lineId", "quantity" }], "id" }`, beides darf fehlen; `sales.orders.write`): `201` mit dem Auftrag aus
  allem, was offen ist; dieselbe `id` noch einmal: `200` mit demselben Auftrag. Ein nur versendetes Angebot wird dabei angenommen, das
  braucht auch `sales.quotes.write`. `POST sales/orders/from` nimmt nichts an; so ein Auftrag bleibt offen, bis das Angebot angenommen ist.
- Codes: `quote_not_sent`, `nothing_open`, `quantity_exceeds_open`, `has_successors` (Stornieren: aus dem Auftrag ist schon ein Beleg
  ausgestellt), `counter_not_supported`; als Problem am Beleg `valid_until_before_date`, `reference_too_long` (100 Zeichen),
  `quote_not_accepted`.

Lieferscheine (W-02, Belegart `sales.delivery`, Rechte `sales.deliveries.read|write|issue`) haben eigene Wege mit `DeliveryDto`, ohne Preise, Steuern und
Zahlungsbedingungen:

- `POST sales/orders/{id}/deliveries` (`{ "lines": [{ "lineId", "quantity" }], "id" }`, beides darf fehlen): `201` mit einem Entwurf über alles, was offen
  ist; dieselbe `id` noch einmal: `200` mit demselben. `GET sales/orders/{id}/open-quantities` sagt vorher, was offen ist.
- `GET sales/deliveries` (`q` mit `sales.orders.read` auch mit der Auftragsnummer, `state`, `contact`, `from`, `to`, `page`, `pageSize`; `openFor=invoicing.invoice`: nur, was
  noch nicht berechnet ist, mit `invoicing.read`), `GET sales/deliveries/{id}`, `GET sales/deliveries/{id}/pdf`.
- `PUT sales/deliveries/{id}` (`DeliveryInput` mit `revision`; ohne `lines` bleiben die Positionen, eine Zeile nennt ihre `id` (jede nur einmal) und die neue `quantity`),
  `DELETE sales/deliveries/{id}` (nur Entwürfe).
- `POST sales/deliveries/{id}/actions/issue` und `/cancel` (Grund Pflicht). Einen Gegenbeleg gibt es nicht.
- Codes: `quantity_exceeds_open` (außer mit der Einstellung `sales.delivery.allowOver`), `nothing_open`, `order_completed`, `source_not_issued`,
  `has_successors` (Stornieren: etwas davon ist berechnet; nach einer Gutschrift über alles davon geht es wieder); als Problem am Beleg
  `delivery_empty`, `delivery_one_order`, `packages_invalid`, `weight_invalid`.

### `invoicing` (Rechnungen, V-09)

Zwei Belegarten des Belegkerns (siehe „Belege"): `invoicing/invoices` (`invoicing.invoice`) und `invoicing/credit-notes`
(`invoicing.creditNote`), je mit allen Wegen der Tabelle dort. Rechte für beide: `invoicing.read`, `.write`, `.issue` (ausstellen,
stornieren, gutschreiben), `.export`. Die Nummer kommt beim Ausstellen.

- Rechnung: `draft` → `issue` → `issued`; `cancel` (Grund Pflicht) aus `issued`, `partiallyPaid` und `paid` → `cancelled`. Das Stornieren
  schreibt die Gutschrift über alles, was noch steht, gleich mit und stellt sie aus; die Antwort ist die Rechnung, die Gutschrift steht in
  `GET {id}/chain`. `partiallyPaid` und `paid` sind keine Aktionen: sie folgen dem offenen Betrag.
- Gutschrift über einen Teil: `POST invoicing/invoices/{id}/counter` (Entwurf), dann `POST invoicing/credit-notes/{id}/actions/issue`. Ohne
  Rechnung gibt es keine (`422 credit_note_alone`), ausgestellt ist sie endgültig.
- Rechnung aus einem Auftrag, ganz oder in Teilen: `POST invoicing/invoices/from`; ohne `lines` kommt alles Offene (`sales.orders.read` nötig). Ebenso aus
  einem oder mehreren Lieferscheinen eines Auftrags (W-02, `sales.deliveries.read`), mit den Preisen des Auftrags. Was offen ist, zählt der Kern an der
  Position des Lieferscheins und an der des Auftrags, Entwürfe eingeschlossen (nicht die eines stornierten Lieferscheins): Der kleinere Rest gilt, eine
  Menge steht nie auf zwei Rechnungen. Ein Lieferschein, von dem nichts mehr offen ist, kommt nicht mit auf die Rechnung.
- `GET invoicing/invoices` zeigt beide Arten in einer Liste: `status` (`open`, `overdue`, `draft`, `paid`, `cancelled`), `kind` (`invoice`,
  `creditNote`, `cancellation`), `contact`, `period`, `q`, `sort` (`date`, `number`, `gross`, `due`). Je Zeile `open`, `paid`, `overdue`
  und `dunningLevel`. `GET invoicing/invoices/summary` nennt die Anzahl je Ansicht und die offenen Summen je Währung.
- `GET invoicing/invoices/{id}/balance`: `open` = `payable` + `credited` (nie positiv) − `paid` − `settled`. Negativ heißt überzahlt.
  Zahlungen bucht das Modul `payments`, nicht diese API.
- Codes: `credit_note_alone`, `counter_drafts` (erst den Entwurf der Gutschrift ausstellen oder löschen), `credit_note_positive` (die
  Gutschriften zusammen würden die Rechnung erhöhen: ein Abzug geht erst nach seiner Ware zurück); als Problem am Beleg `invoice_negative` und
  `invoice_without_quantity` (sperren), `seller_tax_id_missing`, `seller_address_missing`, `discount_exceeds_source`, `discount_left` (Hinweise).

### `payments` (Zahlungen und Mahnwesen, V-10)

Unter `/api/apps/v1/payments` (Modul `payments`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `payments.read`, `.record` (erfassen,
zuordnen, verrechnen, zurückzahlen, stornieren), `.dunning` (Mahnlauf, senden), `.manage` (Mahnstufen, Sperren, ausbuchen). Posten, ihre Beträge und die
Mahnungen brauchen dazu `invoicing.read` (sonst `403`), Namen von Kunden `contacts.read` (sonst `null`).

Zu jeder ausgestellten Rechnung und Gutschrift gehört ein Posten über `payable` ihres Belegs (eine Gutschrift ist negativ und wird zuerst mit ihrer eigenen
Rechnung verrechnet). Eine Buchung wird nie geändert und nie gelöscht: was falsch ist, wird storniert und neu gebucht. Kein Posten wird mehr bezahlt, als offen
ist. Jede Buchung nimmt eine selbst gewählte `id`: neu ist `201` mit `Location`, dieselbe `id` noch einmal `200` mit der ersten Buchung.

| Weg | Was |
|---|---|
| `GET open-items` | Liste (K-12): `status` (`open`, `overdue`, `credit`, `blocked`, `settled`), `contact`, `q`, `sort` (`due`, `date`, `number`, `contact`, `open`) |
| `GET open-items/summary?contact=` | Summen je Währung: offen, überfällig, Guthaben, nicht zugeordnet |
| `GET open-items/{id}`, `GET open-items/of/{documentId}` | ein Posten mit seinen Buchungen, Gutschriften und Mahnungen |
| `PUT open-items/{id}/block` | Mahnsperre setzen oder aufheben (`{ "blocked", "until", "reason" }`, `payments.manage`) |
| `POST open-items/{id}/write-off` | ausbuchen (`amount` leer: der Rest; `payments.manage`) |
| `POST open-items/offset` | ein Guthaben mit einer anderen Rechnung desselben Kunden verrechnen |
| `GET payments/proposal?contact=&amount=&date=&currency=&item=&item=` | wie sich eine Zahlung verteilt (älteste Fälligkeit zuerst) und welches Skonto sie zulässt; bucht nichts |
| `GET/POST payments`, `GET payments/{id}` | Buchungen lesen; eine Zahlung erfassen, `allocations` je Posten mit `amount` und `discount`; was übrig ist, bleibt „nicht zugeordnet" |
| `POST payments/{id}/allocate` | den Rest einer Zahlung einer Rechnung zuordnen |
| `POST payments/refund` | ein Guthaben (`itemId`) oder den Rest einer Zahlung (`paymentId`) zurückzahlen |
| `POST payments/{id}/fee` | was von einer Zahlung übrig ist, als Mahngebühr oder Zinsen buchen (`amount` leer: der ganze Rest; `noticeId`: die Mahnung) |
| `POST payments/{id}/reverse` | stornieren (`reason` Pflicht): eine Gegenbuchung, die Rechnung ist wieder offen; mit einer Zahlung geht ihre Mahngebühr zurück. Braucht das Recht der Buchung: `.record`, bei einer Ausbuchung `.manage` |
| `GET/PUT dunning/levels` | alle Mahnstufen auf einmal, in ihrer Reihenfolge, mit einer `revision` für alle (`409` bei einer Änderung dazwischen) |
| `GET dunning/proposal?asOf=` | der Mahnlauf als Vorschlag: ein Schreiben je Kunde und Währung; speichert nichts |
| `POST dunning/runs` | `{ "itemIds", "asOf", "sendMail" }`: schreibt die Mahnungen der gewählten Posten, so wie sie jetzt offen sind → `notices`, `leftOut` (inzwischen bezahlt, gesperrt oder gemahnt), `alreadyDunned` (davon die heute schon gemahnten), `failed` (nicht geschrieben: noch einmal mahnen), `notSent` |
| `GET dunning/notices`, `…/{id}`, `…/{id}/pdf` | die Mahnungen (`mail`, `contact`, `q`), eine davon, ihr PDF (braucht `contacts.read`) |
| `POST dunning/notices/{id}/send` | per Mail senden (`to` leer: die Adresse des Kunden, `contacts.read`) |

- Eine Buchung der Art `Fee` hat `amount` 0 und den Betrag in `fee`: Sie ist kein Umsatz mit Steuer, ändert keinen Posten und ist kein Guthaben des Kunden.
- Skonto nur, wenn der Zahltag in der Frist liegt (`payments.discount.graceDays` Tage länger) und der ganze Rest damit erledigt ist. In der Schweiz gilt das auf 5 Rappen gerundete Skonto, wie es
  gedruckt ist; erlaubt ist auch das genau gerechnete, wenn es größer ist.
- `mail` einer Mahnung: `None`, `Waiting` (geht von selbst hinaus), `Sent`, `Failed` (darf noch einmal), `Unclear` (vielleicht angekommen: wird nie noch einmal
  gesendet). `changed`: Ein Schreiben von heute würde für diese Rechnungen weniger verlangen (bezahlt, gutgeschrieben oder ein Guthaben
  des Kunden); dann geht es nicht mehr hinaus (`notice_changed`). `isLast`: Dazu kommt auch kein Mahnlauf mehr, die Rechnungen haben die letzte Stufe.
- Gebühr und Zinsen stehen nur auf der Mahnung; `open` der Rechnung ändern sie nicht.
- Codes: `period_locked`, `exceeds_open`, `exceeds_payment`, `nothing_open`, `nothing_left`, `no_credit`, `contact_mismatch`, `currency_mismatch`, `contact_required`,
  `discount_late`, `discount_rest`, `discount_too_high`, `already_reversed`, `payment_refunded`, `item_not_found`; beim Mahnen `outdated` (der Vorschlag ist nicht von heute),
  `notice_not_found`, `notice_changed`, `mail_waiting`, `mail_sent`, `mail_unclear`, `mail_not_configured`, `mail_bad_address`.
- Die Fehlertexte nennen Nummern und Beträge einer Rechnung nur mit `invoicing.read`.

### `subscriptions` (Abos und wiederkehrende Rechnungen, E-04)

Unter `/api/apps/v1/subscriptions` (Modul `subscriptions`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `subscriptions.read`, `.write`, `.run`. Wer ein
Abo speichert oder ausführt, braucht dazu `invoicing.write`, und `invoicing.issue`, wenn es seine Rechnungen ausstellt. Namen von Kunden brauchen
`contacts.read`, Nummern von Rechnungen `invoicing.read` (sonst `null`).

| Weg | Was |
|---|---|
| `GET subscriptions` | Liste (K-12): `status` (`active`, `failed`, `paused`, `ended`), `interval`, `contact`, `q`, `sort` (`next`, `name`, `amount`) |
| `POST subscriptions`, `GET/PUT/DELETE subscriptions/{id}` | anlegen (`start: true` startet sofort), lesen, ändern, löschen (nur ohne erstellte Rechnung) |
| `POST subscriptions/from-invoice/{documentId}` | eine ausgestellte Rechnung als Abo fortführen (`interval`, `startDate`) |
| `POST subscriptions/{id}/pause`, `…/resume`, `…/end` | pausieren, starten oder fortsetzen (nächster Termin ab heute), für immer beenden |
| `POST subscriptions/{id}/cancel` | den Vertrag kündigen (`cancelledOn`, leer: heute); `endDate` ist der früheste Tag, den Laufzeit und Frist erlauben |
| `POST subscriptions/{id}/run` | die Rechnung des nächsten Termins jetzt erstellen (`date`: der Termin, den der Aufrufer sah) |
| `GET subscriptions/{id}/runs`, `…/upcoming?count=` | die Läufe, die nächsten Termine |

- Je Abo und Termin gibt es höchstens eine Rechnung. `run` mit einem `date`, das schon eine hat, antwortet mit ihr und `existing: true`.
- `run` antwortet auch dann `200`, wenn keine Rechnung entstand: `error` sagt warum, und der Lauf steht als `Failed` in `runs`.
- `mail` eines Laufs: `None`, `Pending` (geht noch an den Versand), `Handed` (übergeben; alles Weitere steht an der Rechnung), `Failed`.
- Codes: `subscription_ended`, `subscription_not_active`, `subscription_no_dates`, `subscription_moved` (ein anderer Termin ist dran), `subscription_used`,
  `subscription_source`, `no_lines`, `exemption_reason` (Feld `ExemptionReason`), `contact_locked` (Feld `ContactId`).
- `invoicedTo` ist der letzte Tag, der schon berechnet ist. Kein Termin liegt davor; nach einem neuen `interval` geht es am Tag danach weiter, ein neues `startDate` ändert dann
  keinen Termin mehr. Sind Termine übersprungen (später Start, Pause, Modul aus), gilt der frühere von beiden: der bisherige nächste Termin oder der erste des neuen Intervalls ab heute.
- Ein laufendes Abo, das selbst ausstellt, lässt sich ohne nötigen `exemptionReason` nicht speichern (`exemption_reason`).
- Endet der Vertrag mitten in einem Zeitraum, endet auch der Zeitraum der Rechnung dort, und sie bleibt ein Entwurf: `note` (bei `run`) und `message` (in `runs`) sagen, was zu tun ist.
- `exemptionReason` steht unabhängig von `taxCase` im Abo und kommt nur auf eine Rechnung, deren Steuerfall (oder der einer Position) einen Grund braucht. Ohne eigenen Steuerfall gilt der
  des Kunden, und hat auch der keinen, der Vorschlag für eine Dienstleistung.
- `priceMode` ist `Net`, wenn nichts mitkommt, wie bei jedem Beleg; die Vorgabe der Firma setzt nur die Seite.
- `subscriptions.run.failed` hört, wer `subscriptions.read` hat: Es nennt weder die Rechnung noch den Kunden.

### `bank` (Bank, E-06)

Unter `/api/apps/v1/bank` (Modul `bank`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `bank.read`, `.import` (Dateien einlesen), `.match`
(zuordnen, aufheben, beiseitelegen), `.manage` (Konten). Rechnungen stehen nur mit `invoicing.read` bzw. `purchasing.read` in den Antworten, sonst fehlen Nummer und
Verweis. Gebucht wird im Modul der Rechnung: Zuordnen und Aufheben brauchen auch dessen Rechte.

Ein Umsatz wird nie geändert und nie gelöscht. `maybeDuplicate` sagt, dass er wohl schon aus einer anderen Datei da ist; er wird nicht von selbst zugeordnet. Er ist `Open`, `Matched` (die Teile ergeben genau seinen Betrag) oder `Ignored` (mit Notiz). `amount` hat ein
Vorzeichen: Eingang positiv.

| Weg | Was |
|---|---|
| `GET/POST accounts`, `GET/PUT/DELETE accounts/{id}` | Konten mit Saldo und Zahl der offenen Umsätze; `DELETE` schaltet ein Konto nur ab |
| `POST accounts/{id}/imports/preview` | eine Datei lesen, ohne etwas zu speichern: Formular mit `file` (CSV, CAMT oder MT940, höchstens 10 MB) und bei Bedarf `mapping` (JSON, Spalten ab 0). Die Antwort nennt Format, Spalten, die ersten Zeilen, `added`, `duplicates`, `similar` (wohl schon aus einer anderen Datei da), `problems` (`code` und Text mit der Zeile der Datei) und einen `token`. `mapping.name` ist der Zahler, `mapping.payee` der Empfänger, wenn die Bank zwei Spalten hat |
| `POST accounts/{id}/imports` | übernehmen: `{ "token", "mapping" }` eine Stunde lang, oder die Datei selbst. Was schon da ist, zählt als Dublette |
| `GET accounts/{id}/imports` | die eingelesenen Dateien |
| `GET transactions`, `GET transactions/{id}` | Liste (K-12): `state`, `direction` (`in`, `out`), `account`, `q`, `sort` (`date`, `amount`, `name`); ein Umsatz mit seinen Zuordnungen |
| `GET transactions/{id}/candidates?all=&q=` | Vorschläge mit Punkten und Gründen, der beste zuerst (`other_number`: der Zweck nennt einen anderen Beleg); `all=true` hängt jeden anderen offenen Posten an |
| `GET transactions/{id}/proposal?item=&item=&discount=` | was der Umsatz von diesen Posten begleicht und welches Skonto am Buchungstag gilt; bucht nichts |
| `POST transactions/{id}/assign` | `{ "allocations": [{ "id", "kind", "itemId", "amount", "discount", "credit" }] }`: je Teil eine Zahlung. `credit` bleibt als Guthaben des Kunden |
| `POST transactions/{id}/unassign` | `{ "allocationId", "reason" }`: die Zahlung zurücknehmen; ohne `allocationId` alle |
| `POST transactions/{id}/ignore`, `…/reopen` | beiseitelegen (`note` Pflicht), zurückholen |
| `POST transactions/auto-match` | `{ "accountId" }` (leer: alle Konten): bucht, was eindeutig ist → `checked`, `matched` |

- Gib jedem Teil eine selbst gewählte `id`: Derselbe Aufruf noch einmal bucht nichts, sondern antwortet mit dem, was gilt.
- Lehnt das Modul der Rechnung einen Teil ab, werden dieser und die folgenden nicht zugeordnet; die davor bleiben.
- Codes: `already_matched` und `busy` (beide `409`), `ignored`, `exceeds_movement`, `exceeds_open`, `item_not_found`, `item_twice`, `currency_mismatch`, `id_taken`,
  `nothing_assigned`; beim Einlesen `missing_columns`, `too_large`, `file_gone` (die Vorschau ist zu alt), `several_accounts` (mehrere Konten, dieses ist nicht darunter), `wrong_account` (Datei eines anderen Kontos), `wrong_currency`, als Hinweis zu einer Zeile `bad_date`, `bad_amount`, `no_account`; dazu die Codes von `payments` und `purchasing`.

### `pos` (Kasse, E-10)

Unter `/api/apps/v1/pos` (Modul `pos`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `pos.read`, `.sell` (Schicht öffnen, verkaufen), `.cancel` (stornieren, dazu
`.sell`), `.close` (Einlage, Entnahme, Abschluss), `.manage` (Kassen und Tasten). Jedes `GET` braucht `pos.read`, auch bei einem Client, der verkauft: Eine Schicht zeigt
Umsatz und Differenz. `POST sales/quote` und `POST sales` gehen mit `pos.sell` allein.

Ein Verkauf ist genau ein ausgestellter Kassenbon mit eigener, lückenloser Nummer. Er wird nie geändert; zurück geht er nur ganz und durch einen Gegenbon. Preise sind brutto,
der Steuerfall ist immer der des Inlands. `isTraining` sagt, dass der Bon nur zur Übung ist: In Deutschland fehlt dazu noch die technische Sicherheitseinrichtung.

| Weg | Was |
|---|---|
| `GET registers`, `GET/PUT registers/{id}` | Kassen; `PUT` mit `?revision=` legt an oder ändert, abgeschaltet wird mit `isActive: false` |
| `GET/PUT registers/{id}/keys` | die Tasten einer Kasse mit denen für alle Kassen; `PUT` ersetzt sie als Ganzes |
| `POST registers/{id}/shifts` | Kasse öffnen: `{ "openingCash", "id" }` |
| `GET shifts`, `GET shifts/{id}` | Schichten (Liste nach K-12) mit Soll, gezähltem Bargeld und Differenz; `entries` zählt Verkäufe und Bewegungen |
| `GET shifts/{id}/report` | Summen je Zahlungsart und Steuersatz, Bargeld, Einlagen und Entnahmen; nach dem Abschluss unverändert |
| `POST shifts/{id}/cash-movements` | `{ "kind": "Deposit\|Withdrawal", "amount", "reason", "id" }` |
| `POST shifts/{id}/close` | `{ "countedCash", "entries" }`: Abschluss mit der nächsten Nummer der Kasse. Mit `entries` lehnt er ab (`shift_moved`), wenn inzwischen etwas dazukam |
| `POST sales/quote` | was ein Warenkorb kostet, was ihn aufhält, welche Angaben fehlen (`fields`, etwa Seriennummern), und das Rückgeld; speichert nichts |
| `POST sales` | verkaufen: `{ "registerId", "contactId", "startedAt", "total", "lines": [{ "itemId", "quantity", "unitPrice", "discountPercent", "extensions" }], "payments": [{ "kind": "Cash\|Card\|Voucher\|Other", "amount", "reference" }] }` |
| `GET sales`, `GET sales/{id}`, `GET sales/{id}/receipt.pdf` | Bons (Liste nach K-12), einer mit Zeilen, Steuern und Zahlungen, als PDF für die 80-mm-Rolle |
| `POST sales/{id}/cancel` | `{ "reason" }` → der Gegenbon; noch einmal gerufen antwortet er mit demselben |

- `POST sales` braucht `Idempotency-Key`: derselbe Schlüssel mit demselben Warenkorb ist derselbe Verkauf, mit einem anderen `key_reused`. Nach einer Ablehnung nimm einen neuen Schlüssel.
- Schick `total` mit, den Betrag, den der Kunde gesehen hat: Stimmt er nicht mehr, wird nichts verkauft (`total_changed`).
- `amount` ist, was gegeben wurde. Rückgeld gibt es nur auf `Cash`; in Franken geht Bargeld nur in Schritten der kleinsten Münze (`coins`).
- Codes: `no_open_shift`, `shift_open`, `shift_closed`, `shift_moved`, `total_changed`, `key_reused`, `code_taken`, `busy` (alle `409`), `key_required`, `too_little`, `too_much`,
  `price_missing`, `used_item` (Gebrauchtware nur mit Rechnung), `item_inactive`, `contact_locked`, `not_enough_cash`, `not_cancellable`, `currency_changed`, `register_inactive`.

### `tracking` (Serien & Chargen, E-02)

Unter `/api/apps/v1/tracking` (Modul `tracking`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `tracking.read`, `.write` (Verfolgung am Artikel, Chargen
ändern, Nummern nachtragen), `.block` (sperren, freigeben). Nummer, Verweis und Kontakt eines Belegs stehen nur mit dem Leserecht seiner Art in den Antworten; `hasHidden`
sagt, dass etwas fehlt.

Gebucht wird im Lager. Das Modul folgt dem Journal (`stock.movement.booked` weckt es nur) und schreibt auf, welche Nummern bewegt wurden. Fehlt eine Nummer oder passt sie
nicht, ist die Bewegung trotzdem gebucht und wartet unter `open`. Je Lagerort ergeben bekannte Nummern und offene Bewegungen zusammen den Bestand.

| Weg | Was |
|---|---|
| `GET/PUT items/{itemId}` | wie der Artikel verfolgt wird: `{ "mode": "None\|Serial\|Batch", "bestBeforeRequired", "warnDays", "revision" }`. Die Art ist nur ohne Bestand und ohne offene Bewegung änderbar |
| `GET batches`, `GET/PUT batches/{id}`, `POST batches` | Liste (K-12): `state` (`stocked`, `expiring`, `blocked`, `empty`), `item`, `q`; eine Charge mit Bestand je Lagerort. `POST` legt eine leere an, der Bestand kommt nur aus dem Lager |
| `POST batches/{id}/block` (`{ "reason" }`), `…/unblock?revision=` | sperren (Grund ist Pflicht), freigeben |
| `GET batches/{id}/trace`, `GET serials/{id}/trace` | der Weg: `received`, `issued`, `moved`; `returned` ist, was davon zurückkam; `open` zählt Bewegungen des Artikels ohne Nummer, die dazugehören könnten |
| `GET batches/{id}/recipients` | wer etwas davon hat, als CSV; braucht auch `transfer.export` und das Leserecht für jede Belegart darin (für eine, deren Modul aus ist, `contacts.read`). Die letzte Spalte sagt `bestätigt` oder `noch offen`: Lieferungen, die auf Nummern warten oder noch nicht ausgebucht sind. Auch wer Ware mit einem Datensatz für einen Kontakt bekam (Material eines Serviceauftrags), steht darin |
| `GET serials`, `GET serials/{id}`, `GET serials/find?number=&item=` | Liste, eine Nummer, genau diese Nummer (für Scanner) |
| `GET suggest?item=&location=&quantity=` | was zu nehmen ist: was zuerst abläuft zuerst, nie Gesperrtes und nichts, was ein ausgestellter Lieferschein schon nennt; `missing` ist, was fehlt |
| `GET open?item=&page=` | Bewegungen ohne Nummern; eine Umbuchung steht einmal da. `isConflict` mit `reason` und `wanted`: die genannte Nummer passte nicht |
| `POST movements/{movementId}/assign` | `{ "serials": [] }` oder `{ "batches": [{ "number", "quantity", "bestBefore" }] }`: alles oder nichts; weniger als die Menge geht. Antwort: der Rest, sonst `204`. Ein Fehler nennt die Zeile: `Batches[1].Quantity` |
| `GET expiring?days=` | Chargen mit Bestand, die bald ablaufen oder abgelaufen sind |

An einer Belegposition stehen die Nummern unter `extensions["tracking.numbers"]`: `{ "serials": ["…"] }` oder `{ "batches": [{ "number", "quantity", "bestBefore" }] }` (gespeichert
werden sie in der Form der Seite: `serials` mit einer Nummer je Zeile, `batch1`, `quantity1`, `bestBefore1` …; beide Formen werden gelesen). Dasselbe gilt für `extensions` einer Buchung im
Lager. Ein Entwurf darf unvollständig sein; Ausstellen und Buchen lehnen ab mit `tracking_incomplete`, `tracking_duplicate`, `tracking_not_in_stock`, `tracking_already_in_stock`,
`tracking_batch_blocked`, `tracking_batch_expired` (bei abgeschalteter Einstellung nur ein Hinweis), `tracking_best_before`, `tracking_best_before_other`.

`GET changes` nennt eine Charge (`tracking.batch`) auch, wenn sich nur ihr Bestand ändert, und `tracking.setup` mit der Einstellung eines Artikels
(`itemId`, `revision`, `mode`, `bestBeforeRequired`, `warnDays`), beide nur mit `tracking.read`. Bestand und offene Bewegungen stehen nicht darin; der Bestand kommt mit `stock.level`.

Ereignisse: `tracking.batch.created`, `.blocked`, `.expiring` (einmal je Charge), `tracking.serial.registered`. Weitere Codes: `tracking_mode_stock`, `tracking_open`, `tracking_batch_exists`,
`tracking_empty`, `tracking_too_many`, `tracking_quantity`, `tracking_number`, `not_open`.

### `production` (Produktion, E-08)

Unter `/api/apps/v1/production` (Modul `production`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `production.read`, `.write` (Aufträge), `.boms` (Stücklisten).
Kosten (`unitCost`) stehen nur mit `items.purchase_prices` in den Antworten, sonst `null`; `null` heißt auch, dass die Kosten einer Komponente fehlen. Änderungen nehmen
`?revision=`; eine alte ist `409 conflict` mit `current`.

| Weg | Was |
|---|---|
| `GET boms`, `GET/PUT/DELETE boms/{itemId}` | Stückliste eines Artikels: `{ "notes", "lines": [{ "componentId", "quantity" }] }`, Mengen je Einheit. `PUT` ersetzt sie ganz. `isGone`: der Artikel ist gelöscht oder keine Ware mehr, es bleibt nur `DELETE` |
| `GET boms/where-used/{componentId}` | in welche Artikel eine Komponente geht (eine Stufe) |
| `GET/POST orders`, `GET/PUT orders/{id}` | Aufträge (Liste K-12): `status` (`open`, `planned`, `started`, `overdue`, `completed`, `cancelled`), `item`, `q`. Die Liste kommt ohne `components` und `outputs`. `POST` mit `id` ist wiederholbar; `PUT` nur, solange er geplant ist |
| `POST orders/{id}/bom` | übernimmt die heutige Stückliste in einen geplanten Auftrag (`bomChanged` sagt, dass sie anders ist) |
| `POST orders/{id}/start`, `…/close` | beginnen; den Rest nicht mehr fertigen (nur, wenn schon etwas fertig ist): das restliche Material bleibt im Lager |
| `PUT orders/{id}/components/{componentId}` | `{ "quantity" }`: was der ganze Auftrag wirklich davon verbraucht; nie weniger als schon verbraucht, höchstens 10.000.000 |
| `POST orders/{id}/complete` | meldet Stücke fertig: `{ "requestId", "quantity", "isFinal", "extensions", "components": [{ "componentId", "extensions" }] }`. Ohne `quantity` der Rest; `isFinal` (Vorgabe `true`) schließt den Auftrag ab und nimmt alles, was von den Komponenten übrig ist. Mehr als bestellt nimmt entsprechend mehr, außer bei Komponenten mit eigener tatsächlicher Menge. `quantity` 0 mit `isFinal`: kein Stück mehr, das restliche Material ist verbraucht (`outputs[].unitCost` ist dann, was es zusammen kostet). Dieselbe `requestId` zweimal ist eine Meldung |
| `POST orders/{id}/outputs/{outputId}/reverse` | `{ "reason" }`: nimmt eine Meldung zurück, der Auftrag ist wieder in Arbeit |
| `POST orders/{id}/cancel` | `{ "reason" }`: nur, solange nichts Gemeldetes steht |

Das Lager folgt sofort und genau einmal: `outputs[].isBooked`. Komponenten gehen zum Durchschnittspreis ab, der Artikel geht mit ihren Kosten zu. Offene Aufträge reservieren,
was sie noch brauchen (`GET stock/reservations`, `referenceType` `production.order`). Seriennummern und Chargen stehen unter `extensions["tracking.numbers"]` wie an einer
Buchung im Lager; ein Fehler nennt die Stelle: `ext.…` beim Artikel, `components[<id>].ext.…` bei einer Komponente.

Ereignisse: `production.order.created`, `.updated`, `.started`, `.produced` (ein Teil ist fertig), `.completed`, `.reversed`, `.cancelled`, immer mit dem Auftrag, bei einer Meldung
mit `outputId`, `outputQuantity` und `consumed`; ohne Kosten. `GET changes` nennt `production.order` und `production.bom`.

Codes: `bom_missing`, `bom_empty`, `bom_twice`, `bom_circle`, `not_goods`, `not_tracked` (für den Artikel wird kein Bestand geführt), `unknown_item`, `quantity`, `due_before_start`, `item_fixed`, `not_planned`, `not_started`, `not_open`,
`already_consumed`, `component_missing`, `nothing_made`, `has_outputs`, `reason_required`, `request_used`, `too_long`.

### `stock` (Lager & Bestand, W-01)

Lagerorte, Bestand je Artikel und Lagerort, Journal, Reservierungen aus Aufträgen, Meldebestand, Inventur. Rechte `stock.read`, `stock.book`
(Zu- und Abgang, Umbuchung, Zählung, Inventur), `stock.manage` (Lagerorte, Meldebestände), `stock.export`. Mengen haben drei Nachkommastellen.
Kosten und Werte (`unitCost`, `averageCost`, `value`, `reservedValue`) stehen nur mit dem Recht `items.purchase_prices` in den Antworten, sonst
`null`; ohne das Recht wird ein mitgeschicktes `unitCost` nicht übernommen.

- `GET stock/summary` (`StockSummaryDto`: Wert, Artikel mit Bestand, reserviert, unter Meldebestand, Engpässe, je Lagerort).
- `GET stock/levels?q=&location=<Kürzel>&show=low|reserved|moved|ordered&page=&pageSize=` (Liste `stock.levels`, eine Zeile je Artikel und Lagerort; ein
  Artikel ohne Bestand steht einmal ohne Lagerort da; mit dem Modul Einkauf sagt `ordered` an der ersten Zeile des Artikels, was unterwegs ist,
  `orderNumber` mit welcher Bestellung, nur mit `purchasing.read`), `GET stock/levels/{itemId}` (`StockLevelDto`: `onHand`, `reserved`, `available` = Bestand
  minus reserviert, je Lagerort dasselbe; `404` für einen Artikel, dessen Bestand nicht geführt wird).
- `PUT stock/levels/{itemId}/reorder` (`{ reorderLevel, targetLevel, revision }`; leer löscht ihn, `targetLevel` nie darunter:
  `422 target_below`). `revision` ist die des Meldebestands: eine Buchung macht sie nicht alt.
- `GET stock/movements?item=&q=&kind=&location=` (Journal, neueste zuerst; es wird nie geändert oder gelöscht),
  `GET stock/reservations?item=` (`referenceType`: `sales.order` oder `production.order`). Zu welchem Beleg eine Zeile gehört, steht nur mit dem Leserecht seiner Art da: ohne `sales.orders.read` sind
  `orderId`, `orderNumber` und `orderLineId` sowie `referenceType`, `referenceId` und `referenceLabel` eines Auftrags `null`, und weder Suche noch
  Sortierung kennt die Nummer; dasselbe gilt für Lieferscheine und `sales.deliveries.read`. Lagerorte und Inventuren als Bezug sieht jeder mit
  `stock.read`. Aufträge buchen nach der Einstellung `stock.issueOn` ab: `delivery` (Vorgabe) mit dem ausgestellten Lieferschein, `order` mit dem
  abgeschlossenen Auftrag, nie mit beidem.
- `POST stock/bookings` (`BookingInput`: `quantity` größer 0 ist ein Zugang, kleiner 0 ein Abgang; `locationId` leer = Standardlagerort;
  `movementDate` leer = heute, nie in der Zukunft), `POST stock/counts` (`{ itemId, locationId, counted }`, bucht die Differenz; eine offene
  Inventur, die den Artikel dort schon gezählt hat, rechnet sie an),
  `POST stock/transfers` (`{ itemId, fromLocationId, toLocationId, quantity }`): `201` mit dem `MovementDto` (bei einer Umbuchung dem Abgang). Mehr
  als da ist geht von Hand nicht hinaus: `422 below_zero` am Feld `Quantity`. Mit `Idempotency-Key` lässt sich eine Buchung gefahrlos wiederholen.
- `GET/POST stock/locations`, `PUT/DELETE stock/locations/{id}` (`revision`; `code` in Großbuchstaben und je Firma eindeutig, `422 code_taken`;
  genau einer ist der Standard, `422 default_required`; einer mit Bestand oder Bewegungen bleibt, `422 location_in_use`).
- `GET/POST stock/stocktakes` (`{ id, locationId }`; eine offene je Lagerort, `422 stocktake_open`), `GET stock/stocktakes/{id}`,
  `PUT stock/stocktakes/{id}` (`{ counts: [{ itemId, counted }], revision }`; nur die genannten Artikel ändern sich, `counted: null` nimmt eine
  Zählung zurück, `expected` wird beim Zählen neu gelesen), `POST stock/stocktakes/{id}/post` (bucht nur die Differenzen, alle oder keine),
  `DELETE stock/stocktakes/{id}` (verwirft eine offene). Eine gebuchte ändert sich nie: `422 stocktake_posted`.

`GET changes` nennt `stock.level` und `stock.setting` (beide mit dem `StockLevelDto` des Artikels), `stock.movement`, `stock.location` und
`stock.stocktake`. Ereignisse: `stock.movement.booked` (je Zeile des Journals, ohne Kosten) und `stock.level.low` (einmal, bis der Bestand über
alle Lagerorte den Meldebestand wieder erreicht).

Codes der Regeln (`422`, mit `field`): `required`, `too_long`, `unknown_item`, `not_tracked`, `unknown_location`, `location_inactive`, `quantity`,
`cost`, `date`, `extension`, `below_zero`, `same_location`, `nothing_to_book`, `target_below`, `invalid_code`, `code_taken`, `location_in_use`,
`default_required`, `stocktake_open`, `stocktake_posted`, `nothing_counted`.

### `purchasing` (Einkauf, W-03)

Konditionen je Lieferant und Artikel, Bestellungen, Wareneingang und Bestellvorschlag. Rechte: `purchasing.read` (Bestellungen und Konditionen, mit
Einkaufspreisen), `purchasing.write`, `purchasing.delete` (Entwürfe), `purchasing.receive` (Wareneingang buchen und zurücknehmen, ohne jeden Preis),
`purchasing.conditions` (Konditionen und Lieferantenangaben ändern), `purchasing.export`.

- Bestellung (`purchasing/orders`, Belegart `purchasing.order`, Nummern `B-2026-0073` erst mit `place`): alle Wege der Tabelle unter „Belege“, Antwort
  `DocumentDto`. `draft` → `place` → `ordered`; `partiallyReceived` und `received` sind keine Aktionen, sie folgen den Wareneingängen. `cancel` (Grund
  Pflicht) aus `ordered` und `partiallyReceived` schließt den Rest, was da ist, bleibt. Felder: `fields.expectedDate` (`yyyy-MM-dd`),
  `supplierReference`, `customerAccount`, `deliveryAddress`; je Position `supplierSku`. `POST purchasing/orders/line` nimmt den Preis der Kondition, wenn
  sie in der Währung der Bestellung (`currency`) gilt. Eine Kopie (`POST purchasing/orders/prepare` mit `copyOf`) kommt ohne `expectedDate` und
  `supplierReference`.
- `GET purchasing/orders/{id}/receipts` und `POST purchasing/orders/{id}/receipts` (`ReceiptInput`: `{ id, receiptDate, deliveryNote, locationId, lines:
  [{ orderLineId, quantity }] }`, alles darf fehlen: heute, alles Offene) bucht in einem Aufruf: `201` mit dem `ReceiptDto`; dieselbe `id` noch einmal:
  `200` mit demselben, gebucht wird einmal. Datum, Lagerort und Lieferschein prüft MatBiz vorher (`date_in_future`, `unknown_location`,
  `field_too_long`, mit `field`): Nach einer Ablehnung bleibt die `id` frei, berichtigt geht derselbe Aufruf durch. Nur wenn sich im selben Moment etwas
  ändert (der Lagerort geht gerade außer Gebrauch), wird der Entwurf wieder gelöscht und die `id` ist verbraucht: Dann braucht es eine neue.
- `GET purchasing/receipts/expected` (`ExpectedOrderDto`: welche Bestellungen Ware erwarten, je Position bestellt, da und offen),
  `GET purchasing/receipts/{id}`, `POST purchasing/receipts/{id}/reverse` (`{ reason, revision }`, Grund Pflicht): die Mengen sind wieder offen.
  Alle Wege des Wareneingangs verlangen `purchasing.receive`; keine Antwort enthält einen Preis.
- `GET purchasing/conditions?q=&show=preferred|blocked&page=&pageSize=`, `POST purchasing/conditions`, `GET/PUT/DELETE purchasing/conditions/{id}`
  (`revision`; je Lieferant und Artikel eine, `422 condition_exists`; je Artikel genau ein bevorzugter Lieferant: `isPreferred: true` nimmt es dem
  bisherigen, die erste Kondition ist es immer). `GET/PUT purchasing/suppliers/{id}` (unsere Kundennummer, Zahlungsziel, gesperrt mit Grund).
- `GET purchasing/reorder-proposal` (was unter dem Meldebestand liegt: Ziel − verfügbar − schon bestellt, auch in Entwürfen, mindestens die
  Mindestmenge; `covered` = Artikel, deren Ware schon unterwegs ist), `POST purchasing/reorder-proposal/orders` (`{ items }`, leer für alle mit Lieferant):
  je Lieferant und Währung ein Entwurf. Zweimal geschickt wird nichts doppelt bestellt; `covered` nennt, was inzwischen bestellt ist, `withoutSupplier`,
  was keinen Lieferanten hat. Vorgeschlagen werden nur aktive Artikel und nur Kontakte, die noch aktive Lieferanten sind. Ohne das Modul Lager
  `422 stock_off`.

Codes: `quantity_exceeds_open` (außer mit der Einstellung `purchasing.allowOverDelivery`), `nothing_open`, `condition_exists`, `condition_fixed`,
`unknown_supplier`, `unknown_item`, `invalid_price`, `invalid_currency`, `invalid_quantity`, `invalid_days`, `counter_not_supported`; als Problem am Beleg
`supplier_blocked`, `price_required`, `below_min_quantity` und `condition_other_currency` (nur Hinweise), `expected_before_date`, `quantity_invalid`,
`receipt_empty`, `receipt_one_order`, `unknown_location`, `date_in_future`, `field_too_long`.

`GET changes` nennt `purchasing.condition` und `purchasing.supplier` (mit `purchasing.read`). Ereignisse: `purchasing.order.placed`,
`purchasing.order.cancelled`, `purchasing.condition.changed` und `purchasing.goods.received` (mit `unitCost`) nur mit `purchasing.read`,
`purchasing.goods.reversed` (ohne Kosten) mit `purchasing.receive`. Das Lager bucht den Eingang mit dem Nettopreis der Position nach Rabatten; eine
Bestellung in fremder Währung bucht die Menge ohne Wert (kein erfundener Kurs).

### `reports` (Auswertungen, W-05)

Umsatz, Auftragseingang, Zahlungen, Aufwand und Rechnungen eines Zeitraums, ihr Verlauf neben dem Vorjahr, beste Kunden und Artikel, eigene Ansichten. Rechte:
`reports.read`, `reports.export` (CSV), `reports.manage` (Ansichten freigeben, neu einlesen). Dazu braucht jede Kennzahl das Leserecht des Moduls, aus dem
sie kommt, und dieses Modul muss an sein: `revenue`, `invoices`, `average` und `top/items` `invoicing.read`, `orders` `sales.orders.read`, `payments`
`payments.read`, `expense` (genehmigte Eingangsrechnungen netto, Gutschriften mit Minus) `purchasing.invoices.read`; Kunden und Lieferanten (Rangliste, Gruppierung, Filter, Namen) `contacts.read`. Was jemand nicht sehen darf, fehlt in `summary` und `facts`; danach
gefragt antwortet der Server `403 forbidden`.

- Zeitraum in jeder Adresse: `period=week|month|quarter|year` mit `day` (`yyyy-MM-dd`, ohne: heute) oder `period=custom&from=…&to=…`. Quartal und Jahr folgen dem
  Geschäftsjahr der Firma (Einstellung `reports.fiscalYearStartMonth`).
- `GET reports/summary` (`SummaryDto`): je Kennzahl Wert, Zeitraum davor und Vorjahr mit der Veränderung als Anteil (`0.124` = 12,4 %; `null` ohne Basis über
  null). Läuft der Zeitraum noch, gehen beide Vergleiche bis zum selben Tag (`previousTo`, `lastYearTo`). Was ein Datum nach heute trägt, steckt im Wert, nicht in der
  Veränderung; was einen solchen Beleg zurücknimmt, bis zu dessen Tag auch nicht. `invoices` zählt die im Zeitraum ausgestellten Rechnungen, `cancelledInvoices` die davon, die seither storniert wurden, gleich wie und wann. `average` ist der
  Nettobetrag der übrigen geteilt durch ihre Zahl (eine Teilgutschrift ändert ihn nicht) und `null` ohne eine solche Rechnung. `reading`: ältere Belege werden noch eingelesen.
- `GET reports/series?measure=revenue&grain=day|week|month|quarter` (`SeriesDto`; ohne `grain` passend zur Länge): je Punkt der Wert und der ganze Wert ein Jahr
  früher; `value` ist `null`, solange der Punkt in der Zukunft liegt und noch kein Beleg dort steht.
- `GET reports/top/contacts`, `GET reports/top/items` (`take`, sonst die Einstellung `reports.topCount`): Umsatz und Anteil am ganzen Umsatz des Zeitraums. Ein Kunde
  heißt, wie er heute in den Kontakten heißt, ein Artikel wie auf seinem jüngsten Beleg.
- `GET reports/facts` (Liste `reports.facts`): die Einzelwerte, aus denen jede Kennzahl besteht. Filter `kind` (`Revenue`, `OrderIntake`, `Payment`, `Expense`), `period`
  (`2026-01-01..2026-12-31`), `contact`, `item` (Id oder `none`), `tax` (`taxable` oder `taxable:19`), `currency` (`own`, `other`).
- `POST reports/rebuild` (`reports.manage`) liest alle Belege neu und antwortet `{ documents, changed }`; ein zweiter Lauf ändert nichts. Solange die Firma schon
  eingelesen wird, beginnt keiner: `409 read_running`.
- `GET/POST reports/views`, `GET/PUT/DELETE reports/views/{id}` (`revision`; `ViewInput`: Name, `shared`, `definition` mit Kennzahl, Gruppierung `month|quarter|contact|
  item|taxCase`, Zeitraum `thisMonth` … `last12Months` oder `fixed` mit `from`/`to`, Vergleich `none|lastYear|previous`, Darstellung `bar|line|ring|table`, Filtern
  `contactId`, `itemId`, `taxCase`). Man sieht die eigenen und die freigegebenen Ansichten, deren Kennzahl man sehen darf. `GET …/{id}/result` rechnet sie aus
  (`ReportResultDto`, auch mit `reading`), `GET …/{id}/csv` (`reports.export`) liefert dieselben Zeilen als Datei. Speichern lässt sich eine Ansicht nur, wenn man lesen darf,
  wovon sie handelt (Kennzahl, Kunde, Artikel mit `items.read`), gespeichert wie neu; sonst `403 forbidden`.

Beträge sind in der Währung der Firma (`currency`); Belege in einer anderen zählt `leftOut`, addiert werden sie nie. Codes: `period_invalid`, `too_many_points`,
`measure_unknown` (auch für eine Ansicht, deren Kennzahl es nicht mehr gibt), `group_invalid`, `filter_invalid`, `compare_invalid`, `display_invalid`, `required`,
`too_long`, `name_invalid`, `only_owner`, `409 name_taken`, `409 read_running`, `409 conflict`.

### `tax` (Steuer, S-01, S-02, S-03)

Umsatzsteuer-Voranmeldung, Zusammenfassende Meldung, OSS, Kleinunternehmer, Sätze und Steuerfälle. Rechte: `tax.read`, `tax.returns` (prüfen, abschließen, Abgabe
vermerken; dazu `tax.read`), `tax.manage` (Sätze, Fälle, DATEV-Konten), `tax.export` (CSV, DATEV-Export; dazu `tax.read`). `{period}` ist ein Monat (`2026-11`) oder ein Quartal (`2026-Q4`). Gesendet wird nichts.

- `GET tax/vat-returns/{period}` (`VatReturnDto`): die Kennzahlen in der Reihenfolge des Vordrucks (`groups`, `fields`), `outputTax`, `inputTax`, `payable` (unter null: Erstattung),
  `dueDate`. Gutschriften zählen am eigenen Tag, ein Storno am Tag des Belegs, den es zurücknimmt. `state` ist `Draft` mit den Zahlen von jetzt, oder `Final`/`Submitted` mit denen des Abschlusses; was sich seither geändert hat, steht in `difference`. `documents` zählt
  die Belege, aus denen die Zahlen bestehen. `notices` nennt, was fehlt (`margin`: Verkäufe nach § 25a, deren Ankaufpreis fehlt, mit `href` zu den Margen für jemanden, der sie sehen darf;
  `used_off`: dasselbe, solange das Modul Gebrauchtware aus ist; `currency`, `unassigned`, `write_off`, `write_off_taken_back`, `purchasing_off`, `payments_off`, `only_documents`).
  Bei Differenzbesteuerung (§ 25a) zählt nie der Preis des Belegs, sondern die Marge ohne ihre Steuer und die Steuer darin, dieselben Summen wie `used/margins/totals` mit `by=TaxDay`.
  In einem Land ohne Vordruck ist `isOfficial` falsch, `number` leer, und die Zahlen stehen je Steuerfall und Satz (`no_form`).
- `GET …/{period}/fields/{field}/documents?page=&pageSize=&current=` (`VatDocumentsDto`): die Einträge einer Kennzahl; über alle Seiten ergeben sie die Kennzahl. Bei einer
  abgeschlossenen Voranmeldung sind es die abgelegten, mit `current=true` die von jetzt. `href` nur für jemanden, der den Beleg öffnen darf; `documentNumber` und
  `partner` sind leer für jemanden, der ihn weder lesen noch Voranmeldungen erstellen darf. Margen stehen nur mit `used.margin` je Beleg da, sonst je Satz in einer Zeile vor den anderen:
  `summed` ist die Zahl ihrer Belege, `documentId` leer (`00000000-…`).
- `POST …/{period}/check` (`TaxCheckDto`): `numbers`, `cases`, `drafts`, `vat_ids`, `complete` (fremde Währung, fehlende Margen), `write_off` (ausgebuchte Rechnungen); ändert nichts.
- `POST …/{period}/finalize` (`VatFinalizeInput`): `stamp` aus `VatReturnDto` lehnt ab, wenn sich die Zahlen seither geändert haben (`figures_changed`); `acceptOpen` schließt trotz
  offener Punkte ab, sonst `check_open`. Ist schon abgeschlossen und nichts anders, kommt dieselbe Voranmeldung zurück; sonst entsteht eine berichtigte (`sequence` + 1).
- `POST tax/vat-returns/{id}/submitted` (`VatSubmittedInput`): Tag und Referenz der Abgabe, auch zum Verbessern. `GET tax/vat-returns?year=2026`: was abgelegt ist.
- `GET …/{period}/csv` (`tax.export`): eine Zeile je Kennzahl, dann die Summen und die Zahllast.
- `GET tax/recapitulative/{period}` (`RecapitulativeDto`): je USt-IdNr. (griechische mit `EL`) und Art (`Goods`, `Service`) die Summe, dazu `goods` und `services`; `plausible` prüft nur die
  Schreibweise, `partner` ist leer ohne Leserecht für Rechnungen. `otherCurrency` zählt hier wie bei `oss` und `small-business` die Belege in fremder Währung, die fehlen.
- `GET tax/oss/{period}` (`OssDto`, nur Quartale): je Land und Satz; `currentYear`/`previousYear` sind die Fernverkäufe gegen die Schwelle.
- `GET tax/small-business` (`SmallBusinessDto`): Umsatz beider Jahre gegen die Grenzen; `applies` falsch, wenn die Firma keine Kleinunternehmerin ist. Steuerfreie Umsätze stehen für sich in `exempt`;
  `exceededWithExempt` sagt, dass erst sie über die Grenze führen.
- `GET/POST tax/rates`, `PUT/DELETE tax/rates/{id}` (`revision`): Sätze des Landesprofils (`id` leer) und eigene; ein eigener geht in seinem Zeitraum vor.
- `GET tax/cases`, `PUT tax/cases/{key}` (`revision`; `CaseSettingInput`): für neue Belege anbieten, Hinweistext, Kennzahlen (`fields`: eine Zeile je Satz des Landesprofils). Leere Felder, auch eine
  leere Liste, stellen den Stand des Landesprofils her. `selfAssessed` sagt, ob die Firma die Steuer eines Einkaufs selbst schuldet; dann braucht er eine Kennzahl dafür, die Vorsteuer darf fehlen.

Codes: `period_invalid`, `no_form`, `period_not_over`, `period_overlaps` (Monat und Quartal zugleich), `check_open`, `figures_changed`, `date_invalid`, `country_unknown`,
`rate_class_unknown`, `percent_invalid`, `rates_overlap`, `note_unknown`, `fields_fixed`, `fields_twice`, `fields_missing`, `field_unknown`, `too_long`, `409 conflict`.

DATEV-Export (S-02), alles unter `tax/datev`. Einstellungen und Konten liest, wer `tax.export` oder `tax.manage` hat; ändern braucht `tax.manage`, Vorschau und Export `tax.export`.

- `GET/PUT settings` (`DatevSettingsDto`, `DatevSettingsInput`, `revision`): Berater- und Mandantennummer, Beginn des Wirtschaftsjahres, Stellen der Sachkonten, `partyMode`
  (`Collective`: ein Sammelkonto, `Individual`: je Kontakt eine Nummer, vergeben beim ersten Export, danach fest). Andere Stellen ziehen die Konten mit; sobald es eigene Nummern gibt, bleiben sie.
  `chart` steht nur in der Antwort: der Kontenrahmen kommt allein mit einer Vorlage.
- `GET/PUT accounts` (`DatevAccountDto`, Liste von `DatevAccountInput`): die Zuordnung. `key` nennt die Stelle (`Revenue~taxable~19~~`, `Money~~~~card`; `-` heißt „ohne"), `account: null` nimmt das
  Konto weg. `revision` ist die gelesene, `0` ohne Konto; ohne `revision` wird nichts verglichen. Was gespeichert wird, ist `confirmed`. Ein Sammelkonto darf nicht die Nummer eines Kunden oder
  Lieferanten haben. `POST accounts/template` (`chart`, `revision` = `accountsRevision` der Einstellungen) ersetzt alle durch `Skr03`, `Skr04` oder `None` und setzt den Kontenrahmen;
  `source` nennt, woher die Nummer stammt.
- `GET preview?from=&to=&sources=&includeExported=` (`DatevPreviewDto`): höchstens ein Jahr, nach dem Datum der Belege. `gaps` verhindern den Export (`key` nennt das fehlende Konto), `leftOut` steht
  nicht in der Datei (`currency`, `write_off`, `fee`, `prepaid`, `tax`: die Steuer passt nicht zum Satz, `transfer`: eine Verrechnung oder Zuordnung verbindet zwei Personenkonten; die Liste im ZIP nennt Soll, Haben und Betrag), `notices` halten nichts an (`accounts_to_check`, `tax_differs`: um Cent, `paper`: Belegdatei
  fehlt, `tax_day`, `earlier`: folgt mit dem Export seines Monats, `earlier_by_hand`: aus früheren Monaten von Hand zu buchen). Eine Quelle braucht das Recht, ihre Belege zu lesen, `Payments` auch `invoicing.read`; ohne `sources` sind es alle erlaubten.
- `GET/POST exports` (`DatevRange`, `DatevExportDto`), `GET exports/{id}/file` (ZIP: je Monat ein Buchungsstapel, Debitoren und Kreditoren, `Belege/`, eine Liste dessen, was fehlt). Ein Vorgang wird
  einmal exportiert, mit `includeExported` noch einmal.

Codes dazu: `gaps`, `nothing_to_export`, `range_invalid`, `sources_missing`, `consultant_invalid`, `client_invalid`, `month_invalid`, `length_invalid`, `length_fixed`, `length_too_short`,
`number_out_of_range`, `place_unknown`, `account_invalid`, `account_taken`, `key_invalid`, `key_and_automatic`, `rate_missing`, `too_many`.

Festschreibung und Betriebsprüfung (S-03). Rechte: `tax.lock` (Monate festschreiben), `tax.audit` (Prüfer-Export und Verfahrensdokumentation lesen); prüfen darf, wer eines davon hat. Was
festgeschrieben ist und wie lange etwas aufzubewahren ist, liest auch, wer nur `tax.read` hat.

- `GET tax/locks?year=2026` (`PeriodLockDto`): die festgeschriebenen Monate, der neueste zuerst. `GET tax/locks/next` (`NextPeriodDto`; `204`: noch kein Beleg): der Monat, der als Nächster
  dran ist, mit `isOver` und dem Ergebnis der Prüfung.
- `POST tax/locks` (`PeriodLockInput`: `year`, `month`): schreibt genau diesen nächsten Monat fest. Er muss vorbei und ohne Fund sein; Entwürfe halten nichts auf. Zweimal gesendet ist es
  einmal geschehen. Einen Weg zurück gibt es nicht. Codes: `not_next`, `period_not_over`, `check_open`, `month_invalid`, `busy` (gerade bucht jemand in dem Monat).
- `GET tax/locks/verify?year=&month=` (`LockVerificationDto`): rechnet die Kette der Prüfsummen nach; `month` nennt den ersten Monat, der nicht mehr stimmt, `filesMonths` jeden mit einer fehlenden
  oder veränderten Datei (`year`, `month`, `count`), `filesMonth` den ersten davon. Sind es viele Belege, antwortet ein Aufruf nach rund 20 Sekunden mit `nextYear` und `nextMonth`: Der nächste Aufruf macht damit weiter.
  Er nennt nur, was er selbst fand: Funde früherer Aufrufe behält der Aufrufer.
- `POST tax/integrity?from=&to=` (`IntegrityDto`): prüft höchstens ein Jahr und legt das Ergebnis ab: `numbers`, `hashes`, `papers`, `cases` und, ohne aufzuhalten, `drafts`.
  Dateien der Lieferanten liest die Prüfung rund 20 Sekunden lang; `unread` am Punkt `papers` zählt die, die sie danach nur noch gesucht hat.
  `GET tax/integrity` (`PageResult`): die Läufe. `POST tax/vat-returns/{period}/check` hat dafür den Punkt `hashes`.
- `POST tax/integrity/confirmations` (`IntegrityConfirmInput`: `items`, `reason`; Recht `tax.lock`): begründet Funde, die sich nicht mehr klären lassen. `items` sind die `confirm` der Funde aus der Prüfung:
  Lücke, Reihenfolge, fehlende Datei oder fehlender Anhang (`no_scan`, `first` ist die Id der Datei). Ein veränderter Beleg geht nie (`not_confirmable`), ein Fund, den es so nicht mehr gibt, auch nicht (`finding_unknown`). Zweimal gesendet bleibt es eine
  Bestätigung. `GET tax/integrity/confirmations?from=&to=`: die Bestätigungen des Zeitraums.
- `GET tax/retention` (`RetentionDto`): die Fristen mit Quelle und `toCheck`, und je Jahr, was bis wann aufzubewahren ist.
- `GET tax/procedure` (Liste von `ProcedureSectionDto`): die Verfahrensdokumentation, wie sie jetzt wäre. `PUT tax/procedure/texts/{section}` (`text`, `revision`; `tax.manage`): die Ergänzung der Firma.
  `GET/POST tax/procedure/versions` (`validFrom`, `after`; `tax.manage`), `GET …/{id}/file` (PDF): jede erzeugte Fassung bleibt. Mit `after` (Nummer der letzten bekannten) entsteht beim zweiten Senden keine weitere.
- `GET/POST tax/audit-exports` (`from`, `to`, `id`; höchstens ein Jahr): der Server schreibt im Hintergrund, `state` ist `Waiting`, `Running`, `Done` oder `Failed`; `GET …/{id}`, `GET …/{id}/file` (ZIP) erst bei
  `Done`. Mit einer eigenen `id` gibt es den Export beim zweiten Senden nicht noch einmal. Codes: `range_invalid`, `export_running`.

**`period_locked`** antwortet jeder Weg, der mit einem Datum in einem festgeschriebenen Monat bucht: Beleg ausstellen oder freigeben, Zahlung buchen, zuordnen oder zurücknehmen, Bestand von Hand buchen.

### `projects` (Projekte & Zeiten, E-05)

Unter `/api/apps/v1/projects` (Modul `projects`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `projects.read`, `.write`, `.book`, `.bill` (nur solange Rechnungen
eingeschaltet sind), `.export`. Die Summen der Stunden sieht, wer Projekte liest; Geld (Stundensatz, Budget in Geld, Wert) nur, wer `projects.write` oder `projects.bill` hat, sonst
`null`; Einträge anderer nur, wer `projects.write` hat, sonst `404`. `projects.write` bringt `projects.read` mit und reicht allein für Projekte, Geld und die Stunden aller;
`projects.book` reicht allein für die eigene Woche, eigene Einträge, `times/projects` und die Stoppuhr.

| Weg | Was |
|---|---|
| `GET projects` | Liste (K-12): `status` (`open` oder ein Status), `budget` (`over`, `unbilled`), `contact`, `q`, `sort` |
| `POST projects`, `GET/PUT/DELETE projects/{id}` | anlegen (darf die `id` wählen), lesen, ändern, löschen (nur ohne Stunden: `project_has_hours`) |
| `POST projects/{id}/milestones`, `…/{milestoneId}/toggle`, `DELETE …/{milestoneId}` | Meilenstein anlegen (darf die `id` wählen: Zweimal gesendet ist er einmal da), erreicht oder wieder offen, entfernen |
| `GET times` | Liste (K-12): `project`, `person`, `period`, `from`, `to`, `state` (`open`, `billed`, `notBillable`), `q` |
| `POST times`, `GET/PUT/DELETE times/{id}` | Stunden buchen (`personId` leer: die eigene Person), lesen, ändern, löschen |
| `GET times/week?day=&person=` | eine Woche ab Montag mit der Summe je Tag |
| `GET times/projects` | die Projekte, auf die sich buchen lässt, das zuletzt benutzte zuerst; den Kunden dazu nur mit `projects.read` |
| `GET timer`, `POST timer/start`, `…/stop`, `…/discard` | die Stoppuhr der Person (`204`: keine läuft; `day` ist der Tag der Firma, an dem sie anfing); `stop` antwortet mit den gebuchten Einträgen |
| `GET projects/{id}/billing/preview?from=&to=&grouping=` | was berechnet würde; ohne `to` bis heute. `otherInvoiceId`, `otherInvoiceNumber`: eine Rechnung (ohne Nummer ein Entwurf), auf der diese Stunden schon stehen können |
| `POST projects/{id}/bill` | den Rechnungsentwurf anlegen (`from`, `to`, `grouping`: `Total`, `PerPerson`, `PerEntry`, `again`); braucht auch `invoicing.read` und `.write` |
| `GET projects/{id}/billing/runs` | die Abrechnungen mit ihren Rechnungen, die neueste zuerst |

- Ein Projekt hat höchstens einen Entwurf. `bill` antwortet, solange er da ist, mit ihm und `existing: true`. Wird er gelöscht oder die ausgestellte Rechnung ganz zurückgenommen
  (auch in mehreren Gutschriften), sind die Stunden wieder offen; eine Teilgutschrift gibt nichts frei.
- Standen Stunden dieser Tage schon einmal auf einer Rechnung und nennt eine andere, die das Projekt nicht kennt, es als Bezug (die Kopie der stornierten), antwortet `bill` mit
  `invoice_exists`. `again: true` berechnet sie trotzdem.
- Stunden sind Viertelstunden von 0,25 bis 24 (`invalid_hours`), je Person und Tag höchstens 24 (`day_full`), höchstens 7 Tage im Voraus (`too_far_ahead`). Was auf einer Rechnung
  oder ihrem Entwurf steht, ist fest (`time_billed`). Pausierte und beendete Projekte nehmen keine Stunden an (`project_closed`), lassen sich aber noch abrechnen.
- Die Stoppuhr zählt die wirklich vergangene Zeit, rundet das Ganze auf die nächste Viertelstunde und verteilt sie auf die Tage der Firma. Nach 16 Stunden gilt sie als vergessen
  (`timer_forgotten`): dann hilft nur `discard`. Ein abgelehntes `stop` lässt sie weiterlaufen.
- Ein Schlüssel eines Programms ist keine Person: Er nennt `personId` und braucht `projects.write`, sonst `422 no_person`.
- Ein Stundensatz von 0 wird abgelehnt (`out_of_range`): Leer heißt „der aus den Einstellungen“, kostenlose Stunden sind nicht abrechenbar. Die Einheit auf der Rechnung ist immer die Stunde.
- Ein unbekannter Wert in `person` oder `project` findet nichts.
- Weitere Codes: `end_before_start`, `not_member`, `too_long_ago`, `timer_running`, `timer_not_running`, `nothing_to_bill`, `no_customer`, `no_rate`, `contact_locked`.

### `service` (Service & Wartung, E-09)

Unter `/api/apps/v1/service` (Modul `service`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `service.read`, `.write` (Aufträge, Stunden, Material), `.assets` (Anlagen
und Intervalle), `.bill` (dazu `invoicing.read` und `invoicing.write`).

| Weg | Was |
|---|---|
| `GET assets` | Liste (K-12): `due=true` oder `maintenance` (`due`, `unplanned`, `overdue`), `state` (`active`, `inactive`), `contact`, `q`, `sort` |
| `POST assets`, `GET/PUT/DELETE assets/{id}` | anlegen (darf die `id` wählen), lesen, ändern, löschen (nur ohne Aufträge: `asset_has_orders`) |
| `POST assets/{id}/plan-maintenance` | den Wartungsauftrag anlegen; ist schon einer offen: `422 maintenance_open` |
| `GET orders` | Liste (K-12): `status` (`open`, `late`, `unbilled` oder ein Status), `kind`, `technician` (`me` oder eine Person), `contact`, `asset`, `q`, `sort` |
| `POST orders`, `GET/PUT/DELETE orders/{id}` | anlegen (darf die `id` wählen), lesen, ändern, löschen (nur ohne Positionen: `order_has_items`) |
| `POST orders/{id}/items`, `PUT/DELETE orders/{id}/items/{itemId}` | Stunden (`Labor`) oder Material (`Material`) buchen (darf die `id` wählen: zweimal gesendet ist es einmal da), ändern, entfernen |
| `POST orders/{id}/status` | `status`, `resolution`, `revision`, `doneDate`; `Done` braucht `resolution`, `Scheduled` einen Termin. `doneDate` ist der Tag, an dem gearbeitet wurde (nicht nach heute: `day`); fehlt er, gilt `suggestedDoneDate` |
| `POST orders/{id}/bill` | `revision`, `again`; den Rechnungsentwurf anlegen; noch einmal gerufen kommt derselbe mit `existing: true`. Nennt schon eine andere Rechnung den Auftrag als Bezug: `422 invoice_exists`, mit `again: true` geht es trotzdem |
| `GET summary` | wie viele Aufträge offen, meine, überfällig, nicht berechnet und wie viele Wartungen fällig sind |

- Ein `unitPrice` von `null` heißt: nicht bekannt. Dann ist auch `amount` `null`, und die Abrechnung antwortet `422 price_missing`. `0` ist kostenlos.
- Fehlt `unitPrice` beim Buchen, schlägt der Server ihn vor: den Stundensatz der Einstellungen oder den Preis des Artikels für den Kunden.
- Bekommt eine Buchung einen anderen Artikel, gelten der alte Text und der alte Preis als weggelassen: Beides kommt vom neuen Artikel. Ebenso ein Preis, der von der Menge abhängt, wenn sich die Menge ändert.
- Gebrauchtware mit Differenzbesteuerung nimmt ein Auftrag nicht: `422 used_item`.
- Ein Auftrag behält seinen Kunden. Fehlt `contactId`, gilt der Kunde der Anlage, bei einem erledigten Auftrag der bisherige. Bekommt die Anlage einen anderen Kunden, zieht nur ihre noch nicht begonnene Wartung mit.
- Ist ein Auftrag schon erledigt und kommt `Done` mit einem anderen Text oder Tag, antwortet der Server `422 order_done` (mit alter `revision` `409 conflict`): Der Text ginge sonst verloren.
- `invoiceAmount` ist der Nettobetrag der Rechnung. Er weicht von `amount` ab, wenn jemand den Entwurf geändert hat.
- `Billed` setzt nur die Abrechnung. Wird der Entwurf gelöscht oder die Rechnung storniert, steht der Auftrag wieder auf `Done`.
- Eine alte `revision` antwortet `409 conflict` mit dem jetzigen Stand in `current`.

### `site` (Aufmaß & Baustellen, E-07)

Unter `/api/apps/v1/site` (Modul `site`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `site.read`, `.write` (Baustellen, Aufträge, Zustand), `.measure` (Aufmaße und Stände
in Prozent), `.bill` (dazu `sales.orders.read`, `invoicing.read` und `invoicing.write`).

| Weg | Was |
|---|---|
| `GET sites` | Liste (K-12): `status`, `contact`, `q`, `sort` |
| `POST sites`, `GET/PUT/DELETE sites/{id}` | anlegen (darf die `id` wählen; mit `orderId` gleich zu einem Auftrag), lesen, ändern, löschen (nur ohne Aufmaß und Rechnung: `site_in_use`) |
| `POST sites/{id}/status` | `status`, `date`, `revision`; `Accepted` braucht den Tag der Abnahme (`date_required`) |
| `POST/DELETE sites/{id}/orders/{orderId}` | einen bestätigten Auftrag zuordnen oder lösen; er gehört zu höchstens einer Baustelle (`order_taken`) und muss sich mit den anderen auf einer Rechnung vertragen (`order_differs`); ersetzt er einen stornierten, auch mit den Preisen der Zusatzleistungen |
| `GET sites/{id}/progress`, `PUT sites/{id}/progress/{orderLineId}` | Leistungsstand je Position; `percent` und `day` für eine Position, die niemand misst. Ohne `day` behält ein gleicher Stand seinen Tag, ein neuer gilt ab heute |
| `GET/POST measurements`, `GET/PUT/DELETE measurements/{id}` | Aufmaßblätter; `siteId`, `title`, `measureDate` |
| `POST measurements/{id}/lines`, `PUT/DELETE measurements/{id}/lines/{lineId}` | eine Zeile mit Rechenansatz in `formula` (`3 × 4,20 × 2,50`); mit `orderLineId` eine Auftragsposition, ohne sie eine Zusatzleistung mit eigenem Preis |
| `PUT measurements/{id}/lines/{lineId}/price` | der Preis einer Zusatzleistung, auch nach dem Abschluss des Blatts, solange es keine Schlussrechnung gibt |
| `POST measurements/{id}/finalize` | das Blatt abschließen: Erst dann zählt es, und es ändert sich nie mehr (`sheet_final`) |
| `GET sites/{id}/billing/preview` | `kind` (`Progress`, `Final`), `basis` (`Measured`, `Percent`; ohne Angabe wie die letzte ausgestellte Rechnung der Baustelle, sonst wie die Einstellung), `percent`, `day`, `again`: was die nächste Rechnung enthält, ohne etwas anzulegen |
| `POST sites/{id}/invoices` | denselben Inhalt als Entwurf anlegen; gibt es schon einen, kommt derselbe mit frischer Aufstellung (`existing: true`), seine Positionen bleiben |
| `GET sites/{id}/invoices` | alle Rechnungen über die Aufträge der Baustelle, auch die, die ohne sie entstanden sind (`kind` ist dann `null`) |

- `orderNet`, `billedNet`, `unitPrice` und `isBilled` sind `null`, wenn sie nicht bekannt sind oder das Recht auf Aufträge oder Rechnungen fehlt; sie zählen nie als 0.
- Eine Abschlagsrechnung nimmt nur, was seit der letzten dazukam und beauftragt ist. Mehrmengen und Zusatzleistungen kommen mit der Schlussrechnung (`waitsForFinal`).
- Mit `basis=Percent` nimmt die Schlussrechnung je Position, was gemessen oder als Stand eingetragen ist, und sonst die ganze Position; diese stehen in `assumed`.
- `hasFinalInvoice`: Es gibt eine Schlussrechnung, auch als Entwurf. Dann antworten Aufmaß, Stände, Aufträge und die Rücknahme der Abnahme mit `422 site_settled`.
- `isFinalInvoiceOutdated`: Hinter der Schlussrechnung wurde eine Abschlagsrechnung storniert, und ihre Leistung steht auf keiner Rechnung. Die Schlussrechnung muss storniert und neu gestellt werden.
- Jede Zeile hebt die `revision` ihres Blatts: Wer es mit einer alten abschließt, löscht oder ändert, bekommt `409`. Zeilen selbst verlangen die `revision` des Blatts nicht.
- In `formula` lehnt MatBiz einen Punkt vor genau drei Ziffern ab, für englische Benutzer auch ein Komma.
- Positionen ohne Aufmaß und ohne Stand stehen sonst in `unmeasured` und werden nicht berechnet. Ist weniger gemessen als berechnet, heißt es `422 below_billed` mit dem Namen der Position.
- Die Schlussrechnung verlangt die Abnahme (`not_accepted`), bei einem Einbehalt dessen Fälligkeit (`retention_due`) und einen Preis für jede Zusatzleistung (`price_missing`).
- Eine Rechnung, die die Baustelle nennt und zu keinem ihrer Aufträge gehört (die Kopie einer stornierten), antwortet mit `422 invoice_exists`; mit `again: true` geht es trotzdem.
- Der Einbehalt ändert weder Betrag noch Steuer der Rechnung: Er steht in der Aufstellung und unter „Zu erledigen“.
- Eine alte `revision` antwortet `409 conflict` mit dem jetzigen Stand in `current`.

### `rental` (Vermietung, E-12)

Unter `/api/apps/v1/rental` (Modul `rental`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `rental.read`, `.write` (Verträge, Übergabe, Rücknahme, Kaution), `.units`
(Mietgeräte und Preise), `.bill` (dazu `invoicing.read` und `invoicing.write`). Alle Preise sind netto, alle Tage ganze Tage der Zeitzone der Firma, der erste und der letzte zählen mit.

| Weg | Was |
|---|---|
| `GET units` | Liste (K-12): `state` (`available`, `blocked`), `q`, `sort` |
| `POST units`, `GET/PUT/DELETE units/{id}` | anlegen (darf die `id` wählen), lesen, ändern, löschen (nur wenn es nie in einem Vertrag stand: `unit_used`) |
| `GET availability?from=&to=` | je Mietgerät, wie viele Stück an jedem Tag des Zeitraums frei sind (`free`), und wer es wann hat (`uses`); höchstens 366 Tage, `q`, `page` |
| `GET contracts` | Liste (K-12): `status` (`late`, `due` oder ein Status), `contact`, `unit`, `q`, `sort` |
| `POST contracts`, `GET/PUT/DELETE contracts/{id}` | anlegen (darf die `id` wählen, auf Wunsch gleich mit `lines`), lesen, ändern, löschen (nur Entwürfe: `not_draft`) |
| `POST contracts/{id}/lines`, `PUT/DELETE contracts/{id}/lines/{lineId}` | eine Position anlegen (darf die `id` wählen: zweimal gesendet ist sie einmal da), ändern, entfernen |
| `POST contracts/{id}/reserve` | den Entwurf reservieren; sind nicht genug Stück frei: `422 not_free` |
| `POST contracts/{id}/hand-out` | `lineIds` (leer: alle, die noch hier sind) |
| `POST contracts/{id}/return` | `date`, `chargeUntil`, `lines` (`lineId`, `state` = `Ok`, `Damaged`, `Missing`, `affectedQuantity`, `note`, `block`); ohne `lines` alle, die draußen sind, in Ordnung |
| `POST contracts/{id}/cancel` | `reason`; nur solange nichts übergeben ist |
| `POST contracts/{id}/close` | `waiveRent`; ist noch Miete offen: `422 unbilled`, mit `waiveRent: true` geht es trotzdem |
| `POST contracts/{id}/deposits`, `DELETE contracts/{id}/deposits/{depositId}` | `kind` (`Received`, `Refunded`, `Retained`), `amount`, `date`, `method`, `reason`, `invoiceTaxCase`; eine Buchung zurücknehmen |
| `POST contracts/{id}/bill` | `until`, `revision`, `again`; die fälligen Abschnitte in einen Rechnungsentwurf |
| `POST contracts/{id}/reopen` | `revision`; was jemand aus seiner Rechnung oder ihrem Entwurf genommen hat (`hasMissing`), wieder zum Abrechnen öffnen; fehlt nichts, ändert es nichts |
| `GET due` | je Vertrag, was bis `until` (leer: heute) zu berechnen ist; `following` kommt auf eine weitere Rechnung, weil sich der Steuersatz ändert |
| `GET summary` | wie viele heute zurückkommen, überfällig sind, heute hinausgehen und auf ihre Rechnung warten (`due` ist `0` für den, der nicht abrechnen darf) |

- Jeder Schritt nimmt `revision`. Eine alte antwortet `409 conflict` mit dem jetzigen Stand in `current`. Ist der Schritt schon getan, kommt der Vertrag unverändert zurück.
- Eine Position behält die Preise, die das Mietgerät hatte, als sie entstand. Berechnet wird der günstigste Weg aus Monaten, Wochen und Tagen.
- `suggestedDeposit` ist `null`, wenn ein Mietgerät keine Kaution nennt: Die Summe ist dann nicht bekannt, nicht 0.
- `bill` noch einmal gerufen gibt denselben Entwurf mit `existing: true`. Ist nichts fällig: `422 nothing_to_bill`. Nennt eine andere Rechnung den Vertrag als Bezug: `422 invoice_exists`, mit `again: true` geht es trotzdem.
- Wird der Entwurf gelöscht oder die Rechnung storniert, sind ihre Tage wieder offen; ein abgeschlossener Vertrag steht dann wieder auf `Returned`. Eine Kopie der Rechnung ändert daran nichts.
- Ändert sich zwischen zwei Abschnitten der Steuersatz, macht jeder Aufruf von `bill` den Entwurf für einen Satz, der älteste zuerst.
- Bleibt ein Vertrag beim Ändern von `fromDate` und `toDate` gleich lang, ziehen alle Positionen mit um. Sonst folgen nur die am Anfang und am Ende; läge eine andere außerhalb: `422 period`.
- Kommt etwas früher zurück, zählt die vereinbarte Zeit, außer `chargeUntil` nennt einen früheren Tag. Kommt es später, zählt jeder Tag. Vor einem schon berechneten Tag endet keine Position: `422 billed_beyond`.
- `billings` und `invoiceId` stehen nur für den in der Antwort, der Rechnungen lesen darf.

### `accounting` (Buchhaltung, E-11)

Unter `/api/apps/v1/accounting` (Modul `accounting`; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `accounting.read`, `.book` (buchen, stornieren, „Nicht gebucht“ erledigen), `.manage` (Einrichtung, Konten, Steuerkonten), `.close` (Monate abschließen), `.export` (Dateien unter `transfer/exports`).

| Weg | Was |
|---|---|
| `GET/PUT books` | wie die Bücher geführt werden: `chart` (`Skr03`, `Skr04`, `None`), `bookFrom`, `autoPost`, `closedUntil`, `unposted` |
| `GET/POST accounts`, `GET/PUT/DELETE accounts/{id}` | Konten; Liste (K-12) mit `type`, `state`, `q`, `sort`. Auf einem bebuchten Konto ändern sich nur Name und Status (`account_used`) |
| `GET rules`, `GET/PUT rules/{key}` | das Konto je Steuer; `key` ist zum Beispiel `SaleTax~taxable~19` |
| `GET/POST entries`, `GET entries/{id}` | Journal (K-12) mit `period`, `source`, `q`, `sort`; eine Buchung von Hand darf ihre `id` wählen und mit `unpostedId` etwas aus „Nicht gebucht“ erledigen |
| `POST entries/{id}/reverse` | die Gegenbuchung; eine Buchung lässt sich weder ändern noch löschen |
| `GET unposted`, `GET unposted/{id}` | was nicht gebucht ist; `state` (`Open`, `Booked`, `Dismissed`), `code` und `key` nennen den Grund |
| `POST unposted/{id}/retry`, `POST unposted/retry` | noch einmal versuchen: `{ booked, left }` |
| `POST unposted/{id}/dismiss`, `…/reopen` | nicht buchen (`note` ist Pflicht), wieder öffnen |
| `GET periods?year=`, `POST periods/{year}/{month}/close` | Monate und ihr Stand (`Closed`, `Ready`, `Running`, `Waiting`, `NotLocked`, `Unposted`); abschließen gilt für immer |
| `GET reports/balances`, `reports/vat`, `reports/result` | `from`, `to`: Summen und Salden, Umsatzsteuer, Ergebnis |
| `GET reports/ledger` | dazu `account` (die Id): Kontoblatt mit laufendem Saldo; `count` nennt alle Zeilen, auch wenn `lines` gekürzt ist |

- Beträge einer Zeile stehen in `debit` oder `credit`, nie in beiden und nie unter null; beide Seiten einer Buchung sind gleich (`not_balanced`, `both_sides`, `negative`, `too_few_lines`, `no_amount`, `too_fine`).
- `entryDate` ist der Tag im Journal, `taxDay` der Tag, an dem die Steuer zählt. Liegt der Beleg in einem abgeschlossenen Monat, steht die Buchung am ersten offenen Tag, und ihr Text nennt den Belegtag.
- Fehler der Bücher: `not_set_up`, `books_closed`, `before_start`, `date_future`, `account_unknown`, `account_closed`, `already_reversed`, `is_reversal`, `unposted_settled`, `by_hand`, `source_gone` (den Beleg gibt es nicht mehr), `source_off` (sein Modul ist aus), `period_running`, `period_order`, `period_not_locked`, `shift_open` (eine Kasse mit Verkäufen dieses Monats ist noch offen), `unposted_open`.
- `reports/vat`: Zeilen mit `isOss` gehören zum One-Stop-Shop. Ihre Steuer steht in `ossTax` und zählt weder in `saleTax` noch in `payable`.
- Bucht MatBiz nicht automatisch (`autoPost: false`), stellt der Abschluss eines Monats jeden Beleg, der weder gebucht noch erledigt ist, mit dem Grund `AutoPostOff` unter „Nicht gebucht“ und antwortet `unposted_open`. `unposted/{id}/retry` bucht ihn; `unposted/retry` lässt ihn aus, solange `autoPost` aus ist, denn er kann schon von Hand gebucht sein.
- `periods/{year}/{month}/close` antwortet `409 conflict`, wenn jemand `autoPost` währenddessen umgeschaltet hat; der Monat bleibt offen.
- Eine Kassenschicht über das Monatsende hat je Monat eine Buchung; `taxDay` ist der letzte Verkaufstag des Teils.
- Ereignisse: `accounting.entry.posted` und `accounting.period.closed`, beide nur mit `accounting.read`. Neu im Einkauf: `purchasing.payment.recorded`, die Buchung an einer Eingangsrechnung.

### `staff` (Personal, E-13)

Was jemand sieht, entscheidet der Dienst: die eigenen Daten mit `staff.self`, die aller mit `staff.read` (Abwesenheiten auch mit
`staff.approve`); fremde Daten ohne Recht antworten `403`. Art und Notiz einer Abwesenheit (`kind`, `note`, `decisionNote`) stehen nur für
die Person selbst und `staff.read` in der Antwort (wer nur genehmigt, sieht die Art offener Anträge), sonst `null`; ebenso `decidedBy` und
`decidedDate`. `revision` ist dann `0`: kein Aufruf braucht sie, und sie würde eine Krankheit verraten.

- `GET staff/me` (Beschäftigte(r) des Kontos, Stempelstand, Zahlen des Jahres), `GET staff/clock`, `POST staff/clock/in`,
  `POST staff/clock/out` (`{ "breakMinutes": n }`, leer: Vorschlag bei `staff.autoBreak`). Stempeln braucht eine Person: ein Schlüssel
  eines Programms bekommt `422 no_person`; zweimal Kommen `422 already_in`, Gehen ohne Kommen `422 not_in`.
- `GET staff/employees` (Liste, K-12: `q`, `state=active|left`, `department`), `POST staff/employees` (darf die `id` wählen; die
  Personalnummer vergibt der Kreis `staff.employee`, `M-0001`), `GET/PUT/DELETE staff/employees/{id}` (`revision` im Körper). Codes:
  `out_of_range` (Wochenstunden, Urlaubstage), `exit_before_entry`, `not_member` und `person_taken` (Feld `PersonId`).
- `GET staff/employees/{id}/years/{year}`, `GET staff/years/{year}` (alle, `staff.read`): Anspruch, genommen, beantragt, frei, Krankheitstage,
  geleistet, Soll, Saldo.
- `GET staff/employees/{id}/sessions?from=&to=`, `POST staff/employees/{id}/sessions`, `POST staff/sessions` (eigene),
  `GET/PUT/DELETE staff/sessions/{id}`: Ende nach Beginn (`end_before_start`), nichts in der Zukunft (`in_future`); fremde nur mit
  `staff.manage`.
- `GET staff/absences` (Liste, K-12: `status`, `kind` nur mit `staff.read`, `employee`), `POST staff/absences` (`employeeId` leer: die eigene
  Person), `GET staff/absences/{id}`, `POST staff/absences/{id}/decide` (`{ "approve": true, "note": "…" }`, `staff.approve`, nie der eigene
  Antrag: `own_request`), `POST staff/absences/{id}/withdraw`. Codes: `span_too_long` (höchstens 366
  Kalendertage, Krankheit 550), `no_working_day`, `overlap`, `not_enough_vacation` (auch beim Genehmigen), `already_decided`, `already_begun`
  (dann zieht nur noch `staff.manage` zurück). Welche Aktionen gehen, steht in `actions`.
- `GET staff/calendar/{year}/{month}` (`staff.read`), `GET staff/holidays?year=`, `POST staff/holidays`, `DELETE staff/holidays/{id}`,
  `POST staff/holidays/copy` (`{ "from": 2026, "to": 2027 }`).

### `automation` (Automatisierung, E-14)

Unter `/api/apps/v1/automation` (Modul `automation`, eine Erweiterung; ist es aus, antwortet jeder Weg `404 module_off`). Lesen braucht
`automation.read`, Ändern und „Erneut ausführen“ `automation.manage`. Eine Regel läuft als System: Wer sie anlegt, ändert, einschaltet oder
erneut ausführt, muss ihr Ereignis lesen dürfen (Recht des Moduls und der Datensatzart, sonst `403` am Feld `EventType`) und die Rechte ihrer
Aktionen haben (`webhook`: `kernel.webhooks.manage`, sonst `403` an `Actions[i].Id`). Auslöser, Protokoll und Probelauf zeigen nur Ereignisse,
die die Person lesen darf; die Ereignisse von Aufgaben (`kernel.todo.*`) sind keine Auslöser (`invalid_trigger`). Ein Ereignis, das älter
als `keepRunsDays` ist, startet keinen Lauf. Mit `Idempotency-Key` legt der Server die Antwort ohne neue Geheimnisse ab.

| Weg | Was |
|---|---|
| `GET rules?q=&active=&page=&pageSize=` | Regeln nach Namen → `PageResult<RuleDto>` |
| `POST rules` | Regel anlegen (`RuleInput`, darf die `id` wählen) → `RuleSavedDto`; ein neuer Webhook bringt sein Geheimnis in `secrets`, nur in dieser Antwort |
| `GET/PUT/DELETE rules/{id}` | lesen, ändern (`revision` im Körper, → `RuleSavedDto`), löschen (Körper `{ "revision": … }`; die Läufe bleiben) |
| `POST rules/{id}/activate`, `…/deactivate` | ein- und ausschalten; Einschalten beendet eine Pause |
| `POST rules/dry-run?eventId=` | Probelauf von `RuleInput` gegen das Beispiel (ohne `eventId`) oder ein echtes Ereignis, für das schon eine Regel lief → `DryRunDto`; speichert und tut nichts |
| `GET triggers` | Ereignisse des Kerns und der eingeschalteten Module (nie `automation.*`) mit Feldern und Beispiel |
| `GET actions` | Aktionen mit Parametern; `available: false`, wenn sie gerade nicht laufen kann (Mail ohne Mailweg) |
| `GET runs?rule=&status=&page=&pageSize=`, `GET runs/{id}` | Protokoll, neueste zuerst; ein Lauf mit seinen Schritten (ein Webhook mit dem Stand seiner Zustellung, `delivery`) |
| `POST runs/{id}/retry` | einen fehlgeschlagenen Lauf erneut ausführen: die Aktionen, mit denen er begann, nur die Schritte, die fehlen (`not_found` mit `automation.Error.EventGone`, wenn sein Ereignis nach `keepRunsDays` gelöscht ist) |

Eine Bedingung ist `{ "field", "operator", "value" }` mit `Equals`, `NotEquals`, `Contains`, `GreaterThan`, `LessThan`, `IsEmpty`,
`IsNotEmpty` (Zahlen als Zahlen in der Sprache der Firma, `1.500` im Deutschen; Text ohne Groß- und Kleinschreibung); eine Aktion `{ "id", "parameters", "key" }` (`todo`: `title`, `text`,
`assignee`, `dueInDays`, `key`; `mail`: `to`, `subject`, `body`; `webhook`: `url`; `todo.close`: `key`; `todo.close` schließt nur Aufgaben, die eine
Regel mit demselben `key` angelegt hat). Platzhalter `{name}` in den Vorlagen
nehmen die einfachen Felder des Ereignisses und `{type}`. Codes: `invalid_trigger`, `required`, `too_long`, `too_many`, `invalid` (Feld
wie `Actions[0].url` oder `Conditions[1].Value`), `forbidden`, `not_found`, `not_failed`, `rule_deleted`, `conflict`.

Ein Webhook einer Regel geht über die Warteschlange des Kerns und bekommt den Umschlag des Ereignisses wie die Webhooks des Kerns
(`X-MatBiz-Event`, `X-MatBiz-Delivery`, `X-MatBiz-Timestamp`, `X-MatBiz-Signature`, dieselben Pausen) und dazu `Idempotency-Key` (Regel,
Ereignis, Schritt): Ein Empfänger erkennt damit einen wiederholten Aufruf. MatBiz liest von einer Antwort nur den Status. Gibt der Kern
einen Aufruf auf, scheitert der Lauf; „Erneut ausführen“ sendet ihn an die Adresse, die die Regel dann hat. Ausschalten, Löschen und eine
neue Adresse beenden die Aufrufe, die noch warten.

### `used` (Gebrauchtware, E-01)

Unter `/api/apps/v1/used` (Modul `used`, eine Erweiterung; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `used.read` (Stücke), `used.write` (Angaben
am Stück), `used.margin` (Ankaufpreis, Margen und Ankaufbelege sehen), `used.voucher` (Ankaufbelege schreiben, ausstellen, stornieren). Ohne `used.margin` sind
`purchasePrice`, `purchaseDate`, `voucherId` und `voucherNumber` `null`.

| Weg | Was |
|---|---|
| `GET items` | die Stücke (Liste, K-12) → `PageResult<UsedItemDto>` |
| `GET items/{itemId}` | ein Stück; `itemId` ist die Id des Artikels, ein Artikel ohne Angaben kommt mit `revision` 0 |
| `PUT items/{itemId}` | alle Angaben setzen (`UsedItemInput` mit `revision`) → `UsedItemDto` |
| `GET margins?from=&to=&by=&page=&pageSize=` | die Einträge; `by` ist `TaxDay` (Vorgabe, der Tag der Voranmeldung), `SupplyDate` oder `InvoiceDate` |
| `GET margins/totals?from=&to=&by=` | Marge, Netto und Steuer je Satz, dazu `missing`: Verkäufe, deren Marge fehlt; mit `TaxDay` auch ältere, zu denen im Zeitraum eine Gutschrift oder ein Skonto gehört |
| `PUT margins/gaps/{id}` | `{ "purchasePrice" }` für ein Stück nachtragen, wo `missing` den Grund `PurchasePrice` oder `Item` nennt |
| `vouchers` | Ankaufbelege mit den Wegen aus „Belege“; Aktionen `issue` und `cancel` (mit `reason`), kein Gegenbeleg |

- `PUT items/{itemId}` ersetzt das Ganze: Was fehlt, wird leer oder `false`. Schick also zurück, was du gelesen hast. Nur `purchasePrice` und `purchaseDate` bleiben, wenn sie
  fehlen; `null` nimmt sie weg, außer der Preis ist gesperrt (aus einem Ankaufbeleg, oder das Stück ist verkauft). Ohne `used.margin` bleibt
  er immer, und wer einen schickt, bekommt `403 forbidden`.
- Ein Ankaufbeleg hat keine Zahlungsbedingung: Was ein Client dazu schickt, speichert der Server als sofort.
- Codes der Stücke: `used_unknown_condition`, `used_goods_only`, `used_margin_unknown` (die Firma kennt keine Differenzbesteuerung),
  `used_other_price` (Mengenware, die zu verschiedenen Preisen angekauft wurde, geht nicht nachträglich in die Differenzbesteuerung), `used_price_locked`, `invalid_price`,
  `used_piece_sold`; der Margen: `invalid_period`, `used_gap_closed` (hier hilft kein Ankaufpreis).
- Codes am Verkaufsbeleg, sperrend: `used_unique_quantity`, `used_piece_sold`, `used_not_margin_item`, `used_purchase_price_missing`, `used_voucher_missing`,
  `used_margin_currency`, `used_margin_negative`, `used_part_of_piece`; als Hinweis `used_margin_expected` und `used_margin_export` (§ 25a auf einer Ausfuhr).
- Codes am Ankaufbeleg, sperrend: `used_piece_in_stock`, `used_other_price` (Mengenware mit § 25a hat einen Preis; für einen anderen einen eigenen Artikel anlegen),
  `used_voucher_price`; als Hinweis `used_voucher_without_price`. Stornieren verweigert `used_piece_sold`, solange ein Verkauf auf seinem Preis beruht.

### `pricelists` (Preislisten & Großhandel, E-15)

Unter `/api/apps/v1/pricelists` (Modul `pricelists`, eine Erweiterung; ist es aus, antwortet jeder Weg `404 module_off`). Rechte: `pricelists.read` (Listen, Preise,
Lagerplätze), `pricelists.write` (Listen, Preise, Zuordnungen), `pricelists.credit` (Kreditlimit und Sperre, auch zum Lesen), `pricelists.bins` (Lagerplätze ändern),
`pricelists.export` (CSV). `pricelists.override_limit` bestätigt Aufträge und stellt Lieferscheine aus trotz Limit oder Sperre.

| Weg | Was |
|---|---|
| `GET/POST lists`, `GET/PUT/DELETE lists/{id}` | Preislisten (Liste, K-12: `status` `current`/`other`, `q`); anlegen darf die `id` wählen |
| `POST lists/{id}/copy` | Kopie mit allen Preisen, `percent` auf jeden Preis; Zuordnungen kommen nicht mit |
| `GET/POST lists/{id}/lines`, `DELETE lists/{id}/lines/{lineId}` | die Preise; `POST` mit der `id` eines Preises ändert ihn |
| `GET/POST lists/{id}/assignments`, `DELETE lists/{id}/assignments/{assignmentId}` | für wen die Liste gilt: `contactId` oder `priceGroup`, dazu `rank` |
| `GET contacts/{contactId}/lists` | die Listen eines Kontakts in der Reihenfolge, in der sie gelten |
| `GET quote?contactId=&itemId=&quantity=&day=&priceMode=` | der Preis einer neuen Position mit Quelle → `PriceQuoteDto`, in der Währung der Firma, `priceMode` `Net` (Vorgabe) oder `Gross` |
| `GET credit`, `GET/PUT credit/{contactId}` | Limit, Sperre und was dagegen steht (`openItems`, `openOrders`, `used`, `free`, `isOver`); `show` `over`/`blocked` |
| `GET/POST bins`, `GET/DELETE bins/{id}` | Lagerplätze (`location`); nur mit dem Modul `stock`, sonst `404 module_off` |
| `GET items/{itemId}/bins`, `PUT items/{itemId}/bins/{locationId}` | wo ein Artikel liegt; `binId` leer nimmt ihn vom Platz |

- Was der Server nicht kennt, ist `null`, nicht 0: `openItems` ohne das Modul `payments`, `openOrders` ohne `sales`. Beträge in anderer Währung stehen in
  `otherCurrencies` und zählen nicht zu `used`. In beiden Fällen ist `isComplete` `false`: `isOver: false` heißt dann nicht „im Limit“.
- `limit` ist, was gilt (das eigene Limit oder das aus den Einstellungen), `creditLimit` das eigene. `revision` 0 heißt: noch nichts gespeichert.
- Codes: `code_exists`, `list_has_prices` (Währung und Preisart bleiben, solange die Liste Preise hat), `discount_currency`, `price_exists`, `assignment_exists`,
  `unknown_item`, `unknown_contact`, `unknown_group`, `unknown_location`, `unknown_bin`, `bin_in_use`, `invalid_price`, `invalid_quantity`, `invalid_percent`,
  `invalid_period`, `invalid_currency`, `invalid_rank`, `invalid_limit`, `required`, `too_long`, `conflict`.
- Codes am Auftrag: `credit_limit_exceeded`, `delivery_blocked`, `credit_unknown` (nicht alles Offene ist bekannt); sperrend nur mit `creditLimitMode` `block` und ohne
  `pricelists.override_limit`. Am Lieferschein gibt es nur `delivery_blocked`.
