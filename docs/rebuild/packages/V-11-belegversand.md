---
id: V-11
title: Belege versenden und freigeben
phase: V
lane: server
repo: MatBiz
size: M
depends: [V-09, K-20]
status: fertig
---

# V-11 · Belege versenden und freigeben

## Ziel

Jeder ausgestellte Beleg lässt sich per Mail senden, mit PDF und, wenn er eine E-Rechnung ist, mit dem XML. Der Text kommt aus einer
Vorlage je Belegart und Sprache, jeder Versuch steht mit seinem Zustellstatus am Beleg. Wer kein Konto hat, bekommt einen Freigabelink:
eine Seite, die genau diesen Beleg zeigt, befristet und auf Wunsch hinter einem Passwort. Gebaut wird einmal im Kern für alle Belegarten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 4.2, 5.2, 5.5 und 8; `docs/rebuild/research/06-matbill-und-rechnungscode.md`, Abschnitt 2
  („Mail", „share links").
- Pakete und ihr Code auf `next`: K-20 (`MailService`, Mailweg, Vorlagen je Art und Sprache, Zustellprotokoll mit Wiederholung), V-04
  (Belegdienst, Anmeldung der Belegart), V-07 (`IDocumentOutput`, `DocumentOutputApi`), V-08 (`XmlAsync`, `EInvoiceFormat`), V-09
  (Vorschau der Rechnung, `IRecordActions`), K-13, K-14.
- MatBill, Stand `origin/dev`, nur lesen:
  - `src/MatBill/Services/MailService.cs`: `InvoiceMail`, `DefaultMail`, `SendAsync` (ein Entwurf wird nicht gesendet; jeder Versuch
    wird notiert; der Beleg trägt `SendState`, `SentDate`, `SendError`), `MaxAutomaticAttempts` = 3 mit Abständen von 10 Minuten, einer
    Stunde und sechs Stunden.
  - `src/MatBill/Configuration/AppConfig.cs`, Zeilen 233 bis 262: Vorgabetexte und Platzhalter `{Number}`, `{Customer}`, `{Amount}`,
    `{DueDate}`, `{ValidUntil}`, `{Company}`; `src/MatBill/Services/InvoiceDocument.cs`, `Texts.Mail`.
  - `src/MatBill/Services/ShareService.cs` und `src/MatBill/Pages/Share/Index.cshtml(.cs)`; `tests/MatBill.Tests/Integration/ShareTests.cs`
    (fünf Tests); `src/MatBill/Services/PublicUrl.cs`.
- Generation 2 (Branch `gen2`): `src/MatBiz.Web/Services/ShareService.cs` (`CreateAsync`, `ResolveAsync`, `RevokeAsync`, `TryPassword`,
  `IsLocked`, `CountViewAsync`, `Remaining`; `MaxWrongPasswords` = 10, Sperre 15 Minuten, Merken 4 Stunden), Entität `ShareLink` in
  `src/MatBiz.Web/Data/Entities/Platform.cs`, Seiten `src/MatBiz.Web/Pages/Share/Index.cshtml(.cs)` und `Pages/Admin/Shares.cshtml(.cs)`.

## Umfang

1. `DocumentDispatchService` in `MatBiz.Kernel` (öffentlich, damit Module ihn rufen können, etwa E-04 für „Automatisch versenden"):
   `ProposeAsync(documentAppId)` liefert Empfänger (Mailadresse aus der Momentaufnahme des Kontakts), Betreff und Text aus der Vorlage
   der Belegart in der Sprache des Belegs und die Liste der Anhänge.
2. Anhänge: immer das abgelegte PDF aus `IDocumentOutput.PdfAsync`. Bei `EInvoiceFormat` `Zugferd` ist das PDF selbst die E-Rechnung;
   bei `XRechnung` kommt das XML aus `XmlAsync` als zweiter Anhang dazu. Dateinamen aus Belegart und Nummer (`Rechnung-RE-2026-0431.pdf`).
   Gesendet werden die abgelegten Bytes, nichts wird neu gezeichnet.
3. `SendAsync(documentAppId, DispatchInput, automatic)`: nur für ausgestellte Belege (`document_not_issued`), prüft die Adressen,
   übergibt die Mail an `MailService` (K-20) und schreibt eine Zeile `kernel.DocumentDispatch`. `FirstSentDate` und `LastSentDate`
   am Belegkopf setzt `IDocuments.SetSentDatesAsync` (V-04: Zustandsfelder, nach dem Festschreiben änderbar, nicht im Hash).
   Ereignis `kernel.document.sent`.
4. Zustellstatus: Die Zeile folgt dem Zustellprotokoll aus K-20 (`Queued`, `Sent`, `Failed` mit Grund, Zahl der Versuche). Wiederholt
   wird dort, nicht hier (prüfen: wie K-20 den Zustand einer Zustellung meldet, Abfrage oder Ereignis). „Erneut senden" legt einen
   neuen Versuch an. Ohne Mailweg sagt die Seite, wo er eingerichtet wird, und bietet PDF und XML zum Laden an.
5. `MarkSentAsync(documentAppId, channel, note)`: von Hand als versendet vermerken (`Post`, `Übergabe`, `Client`), damit auch ein
   Ausdruck oder eine Mail aus dem Desktop-Client am Beleg steht.
6. Mailvorlagen (K-20) mit Vorgabetexten deutsch und englisch für `sales.quote`, `sales.order`, `invoicing.invoice` und die Gutschrift,
   Platzhalter `{Title}`, `{Number}`, `{Customer}`, `{Amount}`, `{Date}`, `{DueDate}`, `{ValidUntil}`, `{Company}`, `{Link}`. Die Anmeldung einer
   Belegart nennt ihren Vorlagenschlüssel; weitere Belegarten (Lieferschein, Bestellung) bringen ihre Vorlage selbst mit.
7. Freigabelink: `DocumentShareService` nach `ShareService` aus Generation 2, an den Beleg statt an einen beliebigen Datensatz gebunden:
   `CreateAsync(documentAppId, ShareInput)` (Titel, Nachricht, 1 bis 365 Tage, Passwort), `ResolveAsync(token)`, `CheckPasswordAsync`,
   `RevokeAsync`, `CountViewAsync`. Ein Entwurf wird nicht freigegeben. Zehn falsche Passwörter sperren den Link für 15 Minuten.
8. Seite `/s/{token}` ohne Anmeldung, im schlichten Layout mit Name und Logo der Firma: Seitenbilder des Belegs aus
   `PreviewAsync`, Betrag, Fälligkeit, Knöpfe „PDF" und „E-Rechnung". Abgelaufen und widerrufen sagen es in einem Satz; ein unbekannter
   Link ist 404; ist das Modul der Belegart ausgeschaltet, ebenfalls 404. Die Seite trägt `noindex` und nennt keine anderen Belege.
9. In der Mail steht der Link statt der Anhänge oder zusätzlich (`DispatchInput.IncludeLink`, Vorgabe aus der Einstellung). Die
   absolute Adresse kommt aus der öffentlichen Adresse der Installation (prüfen: Einstellung dafür in K-09 oder K-20), nie aus dem Aufruf.
10. Oberfläche: Seite „Senden" (Empfänger, Kopie, Betreff, Text, Anhänge, Link ja oder nein) und Seite „Freigeben" je Beleg; Aktion
    „Senden" und „Freigeben" an jedem Beleg über `IRecordActions`; Abschnitt „Versand" auf der Detailseite über `IRecordTabs` mit
    Versuchen und Freigaben. Liste „Freigaben" der Firma zum Widerrufen. In der Rechnungsliste erscheint der Status „Versendet".
11. Endpunkte einmal für alle Belegarten neben `DocumentOutputApi`, damit der Client senden und freigeben kann.

### Daten

| Tabelle (Schema `kernel`) | Wichtige Spalten | Regel |
|---|---|---|
| `DocumentDispatch` | `DocumentAppId`, `Channel` (`Mail`, `Post`, `Handover`, `Client`), `To`, `Cc`, `Subject`, `Attachments` (jsonb, Namen und Hash), `State`, `Error`, `Attempts`, `IsAutomatic`, `MailDeliveryId`, `ShareId` | wird angelegt und im Zustand fortgeschrieben, nie gelöscht |
| `DocumentShare` | `Token` (uuid, eindeutig), `DocumentAppId`, `Title`, `Message`, `RecipientName`, `ExpiresDate`, `PasswordHash`, `RevokedDate`, `ViewCount`, `LastViewDate` | `PasswordHash` steht nie im Audit und nie in einem DTO |

Belegkopf: `FirstSentDate`, `LastSentDate` liegen seit V-04 am Beleg; hier keine Migration dafür.

### Dienste (Business)

- `DocumentDispatchService`: `ProposeAsync(documentAppId)`, `SendAsync(documentAppId, DispatchInput, automatic = false)`,
  `MarkSentAsync(documentAppId, channel, note)`, `ListAsync(documentAppId)`.
- `DocumentShareService`: `CreateAsync(documentAppId, ShareInput)`, `ListAsync(documentAppId)`, `ListAllAsync(ListRequest)`,
  `RevokeAsync(shareId)`, `ResolveAsync(token)` → `SharedDocumentDto` mit Zustand `Active`, `Expired`, `Revoked` oder `Unknown`,
  `CheckPasswordAsync(token, password)` → `ShareGate` (bestanden, gesperrt, Ticket), `ValidateTicket(token, ticket)`,
  `PageAsync(token, page)`, `FileAsync(token, kind)`, `CountViewAsync(token)`.
- DTOs in `MatBiz.Contracts/Documents`: `DispatchProposalDto`, `DispatchInput`, `DispatchDto`, `ShareInput`, `ShareDto`,
  `SharedDocumentDto`, `ShareGate`.

### Schnittstellen

| | |
|---|---|
| Seiten | je Beleg „Senden" und „Freigeben" als gemeinsame Seiten des Belegkerns `/doc/Send` und `/doc/Share` (V-05), `/company/shares`, öffentlich `/s/{token}` |
| API | je Belegart: `GET /api/apps/v1/{modul}/{belegart}/{appId}/mail`, `POST …/send`, `POST …/sent`, `GET …/dispatches`, `GET/POST …/shares`, `DELETE …/shares/{shareId}` |
| Rechte | Senden und Freigeben: das Schreibrecht der Belegart aus ihrer Anmeldung; Liste aller Freigaben: `kernel.company.manage` (K-02) |
| Ereignisse | veröffentlicht `kernel.document.sent`, `kernel.document.shared` (Präfix `kernel` wie alle Kernereignisse, K-07) |
| Einstellungen | `doc.share.days` (30), `doc.mail.includeLink` (aus), `doc.mail.copyTo` (leer) |
| Erweiterungspunkte | Vorlagenschlüssel an der Anmeldung der Belegart; `DocumentDispatchService` für Module |

## Nicht im Umfang

- Mailweg, SMTP, MatSMTP, Wiederholung fehlgeschlagener Mails, Verwaltung der Vorlagen: K-20. Mail über MatCloud: C-05.
- Mahnschreiben senden: V-10. Rechnungen einer Serie automatisch senden: E-04 (ruft `SendAsync` mit `automatic`).
- Lieferschein und Bestellung senden: W-02 und W-03 melden nur ihre Vorlage an; an ihnen wird hier nichts gebaut.
- Übertragung über Peppol oder ein Portal der Verwaltung: nicht geplant. Ablage in MatPaper: C-07.
- Kunde nimmt ein Angebot über den Link an oder bezahlt online: nicht geplant; bei Bedarf `status: vorschlag`.

## Fertig, wenn

- [x] Die fünf Tests aus `ShareTests` (MatBill) sind übernommen und auf Belege umgestellt: Link zeigt Beleg und PDF, Entwurf wird nicht
      freigegeben, Passwort wird verlangt, geprüft und gemerkt und schützt auch das PDF, zu viele falsche Passwörter sperren, widerrufen
      und abgelaufen sagen es und ein unbekannter Link ist 404.
- [x] Test `A_draft_is_not_sent_and_an_issued_document_is_sent_with_its_stored_pdf` (Hash des Anhangs gleich Hash der Ablage).
- [x] Test `An_XRechnung_is_sent_as_xml_with_a_pdf_copy_and_a_zugferd_invoice_as_one_pdf`.
- [x] Test `Every_attempt_is_written_down_and_a_failure_names_its_reason` und `Sending_sets_the_sent_dates_but_not_the_hash`.
- [x] Test `The_template_of_the_document_type_fills_its_placeholders_in_the_language_of_the_document` (deutsch und englisch).
- [x] Test `A_share_of_another_company_or_of_a_switched_off_module_is_not_found`.
- [x] API-Test mit Rechnung und Angebot: `mail`, `send`, `sent`, `dispatches`, `shares`; ohne Schreibrecht 403; der Vertragstest ist
      aktualisiert. Gesendet wird im Test über den Mail-Fake aus F-06.
- [x] Ende zu Ende (Playwright): Rechnung senden, die Liste zeigt „Versendet" und die Vorschau „per Mail an …"; Freigabelink mit
      Passwort in einem Fenster ohne Anmeldung öffnen, PDF laden; die öffentliche Seite ist bei 390 px bedienbar.
- [x] Texte und Vorlagen deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- Unterhalb der Seiten gibt es kein `HttpContext`. `ShareService` in MatBill und in Generation 2 liest und setzt das Cookie selbst
  (`HasPassedGate`, `TryPassword`); hier gibt der Dienst ein geschütztes Ticket zurück (Data Protection, vier Stunden gültig), und die
  Seite legt es ins Cookie.
- Die öffentliche Seite läuft ohne Person: Der Dienst bestimmt die Firma aus dem Link und arbeitet nur lesend (prüfen: wie `IBizHost`
  einen Aufruf ohne Person abbildet, etwa als `Actor` „Anonym" mit genau dieser Firma).
- Der zählende Schutz gegen falsche Passwörter liegt im Speicher des Prozesses wie in der Vorlage; das genügt für einen Container.
- Recht (research/09, dort geprüft): Bei einer E-Rechnung ist das XML der aufzubewahrende Datensatz. Der Empfänger einer XRechnung
  braucht deshalb das XML, das PDF ist nur die Lesekopie; bei ZUGFeRD trägt das PDF das XML in sich.
- `LastSentDate` ändert die `Revision` des Belegs, damit `GET changes` den Client erreicht. Der Wächter aus V-04 lässt nach dem
  Festschreiben nur Zustandsfelder zu; `FirstSentDate` und `LastSentDate` stehen dort schon in der Liste.

## Umsetzung

### Anders als geplant

- **Ein Klick stellt nie aus und mailt.** „Senden" und „Freigeben" erscheinen erst am ausgestellten Beleg; beim Angebot nach „Als versendet markieren".
- **Nie zweimal.** Senden und das Ergebnis einer Mail sperren die Zeile des Belegs. Der Vorschlag nennt die Nummer der nächsten Mail (`Attempt`), das Formular schickt
  sie zurück: Eine wartende Mail sperrt (`mail_waiting`), eine überholte Nummer auch (`mail_changed`). Ohne Nummer und automatisch geht nur eine Mail hinaus,
  solange keine des Belegs gesendet oder unklar ist: Es zählen alle, denn eine ältere lässt sich im Mailprotokoll noch einmal senden.
- **Storniert, während die Mail wartet:** Vor jedem Versuch fragt `MailService` die Prüfung der Datensatzart (`IMailCheck`); ein stornierter Beleg geht nicht mehr hinaus.
- **Vierter Zustand `Unclear`** (`MailEvent.Unclear`, wie bei den Mahnschreiben): Ob die Mail ankam, weiß niemand. Das bleibt so, bis sie sicher hinausging. Die Seite sagt es in einem Satz, von
  selbst geht nichts mehr hinaus; ein Mensch darf nach diesem Satz noch einmal senden.
- **`FirstSentDate`, `LastSentDate` und das Ereignis** kommen erst, wenn die Mail wirklich hinausging (`MailEvents.Sent`) oder jemand den Versand vermerkt, nicht beim Einreihen.
  Es zählt der Tag, an dem sie hinausging, in der Zeitzone der Firma.
- **Anhänge** liest der Kern als System, nachdem das Schreibrecht geprüft ist: Der Kunde bekommt das ganze Papier, auch wenn der Absender keine Preise oder Aufträge sieht.
  Bei der XRechnung steht das XML zuerst, es ist die Rechnung.
- **Preise auf dem Papier (W-02):** Wer sie auf genau diesem abgelegten Papier nicht sehen darf, bekommt keinen Link dazu und sendet es nur an den Kunden und die feste Kopie
  (`recipient_fixed`, `DispatchProposalDto.RecipientFixed`).
- **Bilder für Fremde:** Die Seite zeigt höchstens zehn Seiten (`DocumentShareService.SharedPages`). Ein Beleg wird einmal gezeichnet und im Speicher behalten (64 MB), höchstens
  zwei zugleich; Link, Kennwort und Zustand werden vor jedem Bild geprüft. Dafür hat `DocumentPdf` jetzt `RenderPages` (`MatBiz.Rendering` 0.8.0).
- **Ohne öffentliche Adresse gibt es keinen Link**, auch keinen angelegten (`public_url_missing`). Die Seite sagt, was einzutragen ist.
- **`PageAsync` und `FileAsync` nehmen das Ticket** statt eines eigenen `ValidateTicket`: So kann kein Aufrufer das Kennwort vergessen. Das Ticket hängt am Link und am Hash
  seines Kennworts.
- **Fünfter Zustand `Cancelled`:** Der Link zu einem stornierten Beleg sagt „Dieser Beleg gilt nicht mehr.". Beendete Links antworten mit 410, unbekannte mit 404; ein
  ausgeschaltetes Modul, ein gelöschter Beleg und eine stillgelegte Firma sehen aus wie ein unbekannter Link.
- **Zurückziehen** dürfen das Schreibrecht der Belegart und `kernel.company.manage` (Liste `/company/shares`). Diese Liste zeigt keinen Link.
- **Ereignisse** nennen das Recht `kernel.events.read`, weil sie Belege mehrerer Module betreffen, und nie den Token.
- **Eigene Seiten** `/doc/Sent` (von Hand vermerken) und `/doc/Dispatch` (Reiter „Versand" mit Versuchen und Freigaben). Dafür bekommen Datensätze, die Belege sind, Reiter und
  Aktionen von `kernel.document` auf jeder Seite; auch „Anhänge" kommt jetzt von dort.
- **`IBizHost.PublicLayout`** (`_LayoutPublic`): das Layout für Leser ohne Konto, ohne Menü und ohne installierbare App. Der Service Worker behält weder `/s/…` noch `/doc/Dispatch`.
- **Demodaten** gibt es keine: Ein Versand ohne Mailweg und ein Link ohne öffentliche Adresse wären erfunden.

### Für spätere Pakete

- Eine Belegart lässt sich senden, sobald sie `MailTemplate` nennt und ihr Modul `DocumentMailTemplate(schlüssel, textschlüssel)` meldet (`….Subject`, `….Body`); die Wege der API kommen mit
  `MapDocumentType`, bei einer eigenen API mit `DispatchApi.Map(module, typ)`. W-03 braucht nur das.
- E-04 ruft `DocumentDispatchService.SendAsync(id, new DispatchInput(), automatic: true)`; `mail_sent`, `mail_waiting` und `mail_unclear` heißen dort „nichts zu tun".
- D-06 fragt `DocumentTypeDto.CanBeSent`, ein Feature gibt es nicht. Der Versand aus dem Mailprogramm des Clients ist `POST {id}/sent` mit `Client`.
- C-07 kann auf `kernel.document.sent` hören; der Weg steht in `Channel`.
