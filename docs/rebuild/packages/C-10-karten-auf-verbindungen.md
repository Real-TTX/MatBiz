---
id: C-10
title: Karten auf „Verbindungen"
phase: C
lane: server
repo: MatBiz
size: S
depends: [C-02, C-04, K-16, K-19, K-20]
status: fertig
---

# C-10 · Karten auf „Verbindungen"

## Ziel

Die Seite „Verbindungen" (C-04) zeigt neben MatCloud die vier Anbindungen, die der Kern selbst hat: MatIdentity, Mail, NAS und
Geräte, jede als Karte mit Zustand, Fakten, „Prüfen" und dem Weg zu ihrer Einstellung, wie im Mockup. Jede Karte ist ein
`IConnectionCard`; die Seite selbst ändert sich dafür nur dort, wo das Mockup mehr zeigt als vier Fakten.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 5.4, 8 und 9; Mockup `docs/rebuild/mockups/07-verbindungen.html` (Karten MatIdentity,
  Mail, NAS mit sieben Tagen, Geräte als breite Karte mit Zeilen und Hinweis).
- `Matthix.Apps/docs/CONNECTIONS.md` (Stand `origin/main`): feste Wörter „Verbindungen", „NAS", „MatIdentity", „Mail", „Server",
  Verben „Verbinden", „Prüfen", „Neu verbinden", „Trennen".
- C-04: `IConnectionCard` (`Id`, `Order`, `DescribeAsync`, `CheckAsync`), `ConnectionCardDto`, `ConnectionsService`, die Seite unter
  `/Settings/Connections` (G6), Zugang für Verwalter der Installation.
- C-02: wie MatIdentity eingeschaltet wird (`MATIDENTITY_*` über `MatPlatformSettings.From` oder Bindung `identity.oidc`), Spalte
  `IdentitySubject` am Konto, Back-Channel-Logout. K-20: `IMail.StatusAsync` → `MailStatusDto(Available, Way, FromAddress,
  FixedByPlatform)`, `IMailTransport`, Seite der Mail-Einstellungen. K-19: `IBackupTargets` (`Kind` `Smb`, `CheckAsync`),
  `IBackupPlans`, `IBackups.StatusAsync`, `RunsAsync`, `ListFilesAsync`. K-16: `IDevices.ListAllAsync`, `RevokeAsync`, `RevokeAnyAsync`, Seite `/Account/Devices`.
- MatDesign, Stand `origin/dev`: `src/MatPlatform/README.md` (`MatPlatformSettings.From`, `MatIdentitySignIn.BackchannelLogoutPath`).

## Umfang

1. **Vertrag erweitern** (abwärtsverträglich, in C-04s Dateien): `ConnectionCardDto` bekommt `Size` (`Normal`, `Tall`, `Wide`; MatCloud
   ist `Tall`, Geräte `Wide`), `Rows` (bis zu drei Zeilen mit Symbol, Titel, Unterzeile, Person, Aktion) und `Strip` (bis zu sieben
   Tagesfelder mit Kurzname und Zustand). Das Partial der Karte zeichnet sie mit MatUi (`mat-card`, `mat-pill`, `mat-kv`, Tabelle mit
   `data-label`); bei 390 px stehen Karten und Zeilen untereinander.
2. **Karte MatIdentity** (`IdentityCard`, Host, `Order` 20): eingeschaltet, wenn `MatPlatformSettings` eine Authority nennt oder die
   Bindung `identity.oidc` gesetzt ist. Fakten: „Anmeldung über <Host der Authority>", „<n> Personen · Rollen kommen aus MatIdentity"
   (Zahl der Konten mit `IdentitySubject`; der Zusatz nur, wenn `MatAccess` Rollen festlegt), „Abmelden in MatIdentity gilt auch hier"
   (wenn der Back-Channel-Weg eingehängt ist). „Prüfen" lädt `<Authority>/.well-known/openid-configuration` (über
   `MATIDENTITY_INTERNAL_URL`, wenn gesetzt) und meldet Fehler in Worten. Nicht eingeschaltet: Zustand „Nicht verbunden", Satz „Eine
   Anmeldung für alle Apps, Rechte je Person", Verweis auf die Hilfe der Variablen. „Trennen" nur, wenn die Bindung über `<mat-connections />`
   kam (prüfen: ob MatPlatform 2.7.0 eine Bindung dort lösen kann); sonst „über die Umgebung eingestellt".
3. **Karte Mail** (`MailCard`, `Order` 30): Zustand aus `IMail.StatusAsync`: `Connected` bei eigenem Server oder MatSMTP, `NotSetUp`
   ohne Weg. Fakten: „Mails gehen über <Weg>", „Ein eigener Mailserver hat Vorrang vor MatCloud", „Absender <Adresse>". Verweis auf
   `/Settings/Mail`, Knopf „Verbinden" ohne Weg. „Prüfen": neue optionale Methode `IMailTransport.CheckAsync(ct)` (verbinden und
   anmelden, nichts senden) für `SmtpTransport` und `MatSmtpTransport`; dazu der letzte Fehlschlag der letzten 24 Stunden aus dem Protokoll.
4. **Karte NAS** (`NasCard`, `Order` 40): nur Ziele der Art `Smb`. Fakten: „Sicherung <Zeitplan> auf \\<Host>\<Freigabe>", „Letzte
   Sicherung <Zeit> · <Größe>", „<n> Sicherungen aufbewahrt · <Summe>" (aus `ListFilesAsync`, nur beim Prüfen gelesen und gemerkt);
   `Strip` mit den letzten sieben Tagen aus `RunsAsync` (erfolgreich, gescheitert, kein Lauf). „Prüfen" ruft `IBackupTargets.CheckAsync`.
   Ohne NAS-Ziel: „Nicht verbunden", „Verbinden" führt auf das Formular eines neuen Ziels der Art `Smb`. „Trennen" führt auf die Seite
   des Ziels; gelöscht wird dort, nicht auf der Karte.
5. **Karte Geräte** (`DevicesCard`, `Order` 60, `Wide`): Zahl der Geräte, die drei zuletzt benutzten als Zeilen („MatBiz · <Gerät>",
   Plattform und „zuletzt …", E-Mail der Person, „Trennen" mit Rückfrage), darunter der Hinweis „Neues Gerät: im Client »Server
   verbinden« wählen, dann hier im Browser bestätigen." Verweis „Alle Geräte" auf eine Liste aller Geräte der Installation
   (`/Settings/Connections/Devices`, Liste aus K-12). Kein Gerät: „Nicht verbunden" mit demselben Hinweis.
6. **Zuletzt geprüft** je Karte als Einstellung des Kerns (`connections.<id>.checkedAt`, `.checkState`, `.checkMessage`), wie C-04 es für
   MatCloud tut; „Alle prüfen" (C-04) prüft die vier Karten mit.
7. Texte in `connections.de.json`/`.en.json`; Audit `connections.device.revoked` (K-14) beim Trennen eines fremden Geräts.

### Dienste (Business)

- Die vier Karten im Host (`src/MatBiz/Connections/Cards/`), jede mit `services.AddConnectionCard<T>()` angemeldet; sie rufen nur die
  Dienste der Pakete oben. Für die Zahl der verknüpften Konten bekommt `IAccounts` die Methode `CountLinkedAsync()`.
- „Trennen" eines fremden Geräts ruft `IDevices.RevokeAnyAsync(deviceId)` aus K-16 (nur Verwalter, mit Audit-Eintrag);
  `RevokeAsync` bleibt für die eigenen Geräte.

### Schnittstellen

| | |
|---|---|
| Seiten | `/Settings/Connections` (vier Karten mehr), `/Settings/Connections/Devices` |
| API | keine neue; `GET /api/connections` des Plattform-Vertrags bleibt unverändert |
| Rechte | Verwalter der Installation (wie C-04) |
| Einstellungen | global: `connections.identity.*`, `connections.mail.*`, `connections.nas.*`, `connections.devices.*` (Zustand der letzten Prüfung) |

## Nicht im Umfang

- Seite, Vertrag und Karte MatCloud: C-04; Mail und Sicherungen über MatCloud: C-05 (ergänzt die Karte Mail um den Weg MatCloud).
- Karten MatAi (C-06), MatPaper (C-07), MatDo (C-08): bei ihren Paketen.
- Anmeldung über MatIdentity, Einstellungen der Mail, Ziele und Pläne der Sicherung, Geräte-Anmeldung: C-02, K-20, K-19, K-16.

## Fertig, wenn

- [x] `ConnectionCardTests.Each_card_says_its_state_with_and_without_its_service` (je Karte zwei Fälle: eingerichtet, nicht eingerichtet).
- [x] `ConnectionCardTests.Checking_identity_reads_the_discovery_document_and_says_a_failure_in_words` (Fake `HttpMessageHandler`).
- [x] `ConnectionCardTests.Checking_mail_signs_in_without_sending` (Test-SMTP aus K-20; der Empfänger sieht keine Nachricht).
- [x] `ConnectionCardTests.The_nas_card_shows_seven_days_and_only_smb_targets`.
- [x] `ConnectionCardTests.An_administrator_disconnects_a_device_of_another_person_and_its_key_stops_working` (danach `401`).
- [x] Der Zähler „<n> von <m> verbunden" zählt die neuen Karten; „Alle prüfen" ruft jede Karte einmal.
- [x] Ende zu Ende (Rahmen aus F-06): Seite mit allen Karten bei 1440 px und 390 px ohne Querscrollen; die festen Wörter stehen da, nirgends
      „Entfernen", „Netzwerkfreigabe" oder „Abmelden" auf einer Karte.
- [x] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung.

## Hinweise

- C-04 sagt noch „Fehlt später die Karte eines der genannten Pakete, legt der Agent eine Vorschlagsdatei an"; für MatIdentity, Mail, NAS
  und Geräte ist dieses Paket die Antwort. Die vier Karten gehören nur diesem Paket: K-16 liefert für „Geräte" nur die Dienste
  (`ListAllAsync`, `RevokeAnyAsync`), C-05 ergänzt in `MailCard` nur die Zeilen zu MatCloud; keines der beiden baut eine eigene Karte.
- Das Wort ist „NAS" (das NAS), das Feld heißt „Freigabe". Eine lokale Sicherung im Volume ist keine Verbindung und keine Karte.
- Eine Karte fragt beim Öffnen der Seite nichts nach außen; nur „Prüfen" tut das (wie C-04 für MatCloud).

## Umsetzung (23.12.2026)

- **Contracts** 0.45.0, Ordner `Connections`: `ConnectionCardDto` bekommt `Size`, `Rows` (höchstens drei), `Strip` (höchstens sieben Tage), `Hint` (ein
  Satz, was zu tun ist; er steht bei `Problem` als Warnung da), `CheckHere` („Prüfen" auf der Karte selbst) und `DisconnectHref` („Trennen" führt auf
  diese Seite, auf der Karte endet nichts). Alles hat eine Vorgabe: Eine Karte ohne diese Angaben sieht aus wie vorher, auch die von MatCloud.
  `ConnectionCheckDto.Note`: eine kurze Notiz der Prüfung für die eigene Karte (welcher Server, wie viele Sicherungen), nie ein Geheimnis.
- **Kern:** `ConnectionsService.CheckAsync(id)` (eine Karte, für `?handler=CheckOne`), `ConnectionChecks.SaveAsync(id, state, messageKey, note)` mit der
  vierten Einstellung `connections.<id>.checkNote`; `IMailTransport.Server` und `.CheckAsync` (Vorgabe: nichts zu prüfen), `MailErrors.KeyOf` (ein
  Fehlschlag als Textschlüssel ohne Worte des Servers), `MailSettingsService.CheckedServer`/`CheckServerAsync`; `IAccounts.CountLinkedAsync`;
  `IDevices.ListDefinition`/`ListAsync` (K-12).
- **Host**, Ordner `Connections/Cards`: `IdentityCard` mit `IdentityProbe`, `MailCard`, `NasCard` (liest über `NasBackups` in `Backup`), `DevicesCard`; Seite
  `/Settings/Connections/Devices`.
- **Eine Prüfung gilt nur für das, was sie geprüft hat:** Wird Mailserver, NAS-Ziel oder die Adresse von MatIdentity geändert, ist die alte Prüfung weg (die
  Notiz nennt, was gefragt wurde).
- **Prüfen:** MatIdentity und Mail haben zehn Sekunden, jedes NAS-Ziel ebenso. SMB lässt sich nicht abbrechen; ein NAS, das hängt, läuft in einem eigenen
  Bereich zu Ende, und niemand wartet darauf. Warum ein NAS nicht antwortet, sagt „Prüfen" auf der Seite des Ziels; die Karte sagt nur, dass es so ist.
- **Ins Protokoll** kommt nur die Art des Fehlers. Der HTTP-Client der Prüfung von MatIdentity schreibt selbst nichts: Bei einer Antwort, die kein HTTP ist,
  stünden deren Worte in der Ausnahme.
- **Wochenstreifen:** Der neueste beendete Lauf eines Tages zählt, in der Zeitzone der Installation. Läufe gehören über Plan und Zielnamen zu einem NAS.
- **Ende zu Ende:** `tests/e2e/flows/48-connection-cards.mjs` mit einem kleinen SMTP-Server auf 127.0.0.1, einem NAS, das es nicht gibt, und drei Geräten, bei
  1440 px hell und 390 px dunkel.
- **Eine neue Karte** (C-06, C-07, C-08): `IConnectionCard` mit `Hint` für den einen Satz, `CheckHere = true` für „Prüfen" auf der Karte, `DisconnectHref` für
  die Seite mit „Trennen" und der Rückfrage. Nach einem Fehlschlag führt der Knopf der Karte dorthin, wo man ihn behebt. Die Liste aller Geräte steht im
  Kern bereit (`IDevices.ListAsync`).

Abweichungen:

- **MatCloud bleibt `Normal`** statt `Tall`: Die Karte sollte aussehen wie vorher, und so füllen die fünf Karten zwei Reihen ohne Lücke. `Tall` gibt es im
  Vertrag und im Stil, ein Test zeichnet es; noch nutzt es keine Karte.
- **Eine Zeile Stil** in `app.css` (`.biz-tall`): MatUi kann eine Karte über zwei Spalten ziehen, nicht über zwei Reihen. `LayoutTests` nennt sie als Ausnahme.
- **Zeilen als Liste** (`mat-itemlist`) statt Tabelle mit `data-label`: So zeigt es das Mockup, und bei 390 px passt sie ohne Umbau.
- **Kein „Trennen" bei MatIdentity:** `identity.oidc` lässt sich in MatPlatform 2.7.0 nicht von Hand setzen oder lösen; die Karte sagt „Über die Umgebung
  eingestellt".
- **„Endet die Sitzung in MatIdentity, endet sie auch hier"** statt „Abmelden in MatIdentity gilt auch hier": „Abmelden" darf auf keiner Karte stehen.
- **Der Weg über MatCloud** macht die Karte Mail nicht „verbunden", er zählt schon bei MatCloud; sie sagt den Weg und bietet „Verbinden" an.
- **Der letzte Fehlschlag** steht mit der Zeit da, ohne Grund (der kann Worte des Servers enthalten und steht im Protokoll der Mails), und nur für die Firma,
  in der man gerade arbeitet.
- **Geräte haben kein „Prüfen"** und keine Einstellungen `connections.devices.*`: Ein Gerät fragt MatBiz, nie umgekehrt; wann es das zuletzt tat, steht in der Zeile.
- **Eine gescheiterte Sicherung** ist eine Zeile und ein Tag im Streifen, die Marke der Karte sagt nur, ob die Verbindung steht (wie bei MatCloud).
- Der Text der Karte Mail sagt „Mails gehen über einen eigenen Mailserver", nicht dessen Adresse.
