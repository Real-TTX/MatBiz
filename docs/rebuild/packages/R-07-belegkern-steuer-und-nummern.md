---
id: R-07
title: Belegkern: Preise des Kleinunternehmers, Satz, Zähler und Hinweistext
phase: R
lane: server
repo: MatBiz
size: M
depends: [S-01, E-01]
status: fertig
---

# R-07 · Belegkern: Preise des Kleinunternehmers, Satz, Zähler und Hinweistext

## Ziel

Vier Fehler am Beleg sind behoben, die die Prüfung von S-01 und E-01 gefunden hat: Der Kunde eines Kleinunternehmers zahlt den Preis des Artikels,
ein Leistungszeitraum über einen Satzwechsel bekommt den richtigen Satz, und ein ausgestellter Beleg behält seinen Zähler und seinen Hinweistext.

## Vorher lesen

- `docs/rebuild/packages/S-01-*.md`, Abschnitt „Für die nächsten Pakete" (Eigenes kleines Paket) und die Punkte für die Steuerberatung.
- `docs/rebuild/packages/V-04-belegkern.md`, Abschnitt „Umsetzung"; `docs/rebuild/packages/V-02-*.md` (Artikelpreise).
- `src/Modules/MatBiz.Items/Business/ItemReader.cs` (`LineAsync`), `ItemService.cs` (`Net`), `src/MatBiz.Domain/Items/ItemMath.cs`.
- `src/MatBiz.Kernel/Documents/DocumentService.Compute.cs`, `DocumentService.Issue.cs`, `src/MatBiz.Web/Documents/DocumentLinePage.cs`, `InvoiceMapping.cs`.
- `NumberGaps` und die Prüfung der Nummern im Modul Steuer.

## Umfang

1. **Preise des Kleinunternehmers.** Ein Artikel zu 449,00 brutto steht auf einem Nettobeleg eines Kleinunternehmers mit 377,31, der Kunde zahlt zu
   wenig. Ein Kleinunternehmer weist keine Steuer aus: Brutto und Netto sind bei ihm derselbe Betrag, in beide Richtungen, auch bei Staffeln, in der
   Marge des Artikels und überall, wo sonst ein Preis umgerechnet wird.
2. **Satz bei einem Leistungszeitraum.** Der Satz richtet sich nach `SupplyDateTo ?? SupplyDate ?? DocumentDate`, überall gleich (Beleg, Auswahl an der
   Position, Einlesen von Eingangsrechnungen, Preisumrechnung). Wechselt der Satz innerhalb des Zeitraums, sagt es der Entwurf in einem Satz.
3. **Zähler der Nummer.** Beim Ausstellen werden Nummernkreis, Zähler und Zählzeitraum am Beleg gespeichert. Die Suche nach Lücken gruppiert danach und
   nicht mehr nach dem Muster von heute. Belege von vorher haben die Angaben nicht: Für sie bleibt die heutige Regel.
4. **Hinweistext.** Beim Ausstellen werden Schlüssel, Sprache und Wortlaut der Steuerhinweise gespeichert. Der Beleg zeigt sie, auch wenn das Modul
   Steuer aus ist oder jemand den Text später ändert; ein Gegenbeleg übernimmt sie.

## Nicht im Umfang

- Ein Datum am Schalter „Kleinunternehmer" der Firma (S-04).
- Teilleistungen mit verschiedenen Sätzen auf einer Position.

## Fertig, wenn

- [x] 449,00 brutto bleiben beim Kleinunternehmer 449,00, auf Netto- und Bruttobelegen; eine Firma mit Steuer rechnet wie bisher um.
- [x] Leistung 16.12.2026 bis 15.01.2027 mit einem Satz von 20 % ab 01.01.2027: 1.000,00 ergeben 200,00 Steuer, Seite und Beleg nennen denselben Satz.
- [x] Die beiden Beispiele aus S-01 (Wechsel von Monat auf Jahr, Muster A, B, A) melden keine falsche Lücke; eine echte Lücke wird gemeldet.
- [x] Modul Steuer aus: Rechnung und Gutschrift zeigen den eigenen Text; die Prüfsummen alter Belege bleiben gültig (`VerifyAsync`).
- [x] Jede neue Regel hat einen Test, der ohne sie durchfällt (unten: was die Tests belegen).

## Umsetzung

**Preise des Kleinunternehmers**

- Eine Regel in der Domäne: `PriceRates` (Profil, Kleinunternehmer ja/nein, Tag). `Of(Satzklasse)` ist bei einem Kleinunternehmer immer 0, `Convert` rechnet damit um. Der Kern gibt sie mit
  `ITaxProfiles.PriceRatesAsync(Tag)` heraus. Wer einen gespeicherten Preis zwischen netto und brutto umrechnet, fragt dort.
- Es fragen dort: `ItemReader.LineAsync` (damit Editor, Schnittstelle `items/{id}/line`, Staffeln, Preisgruppen, Abos) und die Marge in Liste und Ansicht des Artikels. Das Margenbuch der
  Gebrauchtware bildet dieselbe Regel mit dem Stand der Firma auf der Rechnung.
- Nichts zu ändern war bei: Umrechnen vereinbarter Preise und Wechsel netto/brutto im Editor, Auswertungen, E-Rechnung und Einkauf (sie nehmen den Satz, den der Beleg hat, beim Kleinunternehmer 0),
  Konditionen (nur netto). Ein Einlesen von Artikelpreisen gibt es noch nicht.
- Bei 0 % bleibt der Preis mit allen Nachkommastellen, wie er ist (`ItemMath.Convert` rundete ihn vorher auf Cent).
- `GET me` nennt `company.smallBusiness`: Das Programm für Windows und Mac rechnet Artikelpreise selbst um und braucht die Angabe (`A_client_hears_whether_the_company_is_a_small_business`).
- Ausland und steuerfreie Fälle zahlen wie bisher: Ein Bruttopreis wird dort mit dem Satz im Inland umgerechnet (`A_customer_abroad_pays_what_he_paid_before`).

**Satz bei einem Leistungszeitraum**

- `SupplyDay.Of(Datum, von, bis)` ist die eine Stelle. Es nutzen sie Belegkern, Seite der Position, Einlesen von Eingangsrechnungen, Preisumrechnung, Margenbuch, Eingangsrechnungen und `TaxDay`.
- Der Preis eines Artikels gilt weiter nach dem Belegdatum (Staffel, Zeitraum des Preises), nur der Satz der Umrechnung nach dem Tag der Leistung: `SupplyDay` an `ItemLineRequest` und
  `PriceRequest`, `supplyDay` an der Schnittstelle. Ändert jemand den Leistungszeitraum, folgen die Preise der Artikel; ein getippter bleibt.
- Ändert sich der Satz im Zeitraum, hat der Entwurf einmal den Hinweis `supply_rate_changes`. Er hält nichts an. Ein Satz, der im Zeitraum kommt und wieder geht, zählt auch (`TaxEngine.RateChanges`).
  Steht nur „Leistung bis" da, beginnt der Zeitraum am Belegdatum, wie beim Ausstellen.
- Gegenbelege behalten den Satz ihres Originals.
- **Sammelrechnung:** Die Prüfung, ob mehrere Quellen in einen Beleg passen (`sources_differ`), fragt den Tag, nach dem der neue Beleg rechnet, also den letzten. Speisen vom Dezember mit 19 % und Getränke
  vom Januar gehen nicht mehr zusammen, sonst bekämen die Speisen 7 %. Umgekehrt gehen Getränke vom Dezember und Speisen vom Januar jetzt zusammen: Am letzten Tag behält jede Position ihren Satz.
  Deshalb sind in `DocumentChainTests.Sources_are_merged_only_when_every_rate_holds_at_the_common_date_of_supply` die zwei Prüfungen zu diesem Paar umgedreht (vorher abgelehnt, jetzt 19,00 + 14,00 =
  33,00), und das gespiegelte Paar wird abgelehnt. Quellen, deren eigener Zeitraum über den Wechsel geht, lassen sich wieder zusammen berechnen.
- **Kopie:** Ob ein Preis der des Artikels war, wird mit den Leistungstagen des Originals geprüft (Seite und `prepare` mit anderem Kontakt), nicht nur mit seinem Datum. So folgt er dem Satz der Kopie.
- Eine Art ohne Leistungsdatum (Angebot, Auftrag) rechnet auch den Preis nach dem Belegdatum um, selbst wenn eine App einen Leistungstag schickt.

**Zähler der Nummer**

- `Document.NumberCounter` und `NumberPeriod` (beide leer erlaubt) neben `NumberRange`, gesetzt, wo der Kern eine Nummer nimmt (`INumbers.TakeAsync`), also auch bei Arten mit Nummer ab dem Entwurf.
- `NumberGaps` zählt Belege mit Zähler je Nummernkreis und Zeitraum, egal welches Muster galt. Belege von vorher behalten ihre Regel. Eine Lücke wird nur zwischen zwei Belegen derselben Sorte gemeldet.
- Eine fehlende Nummer schreibt die Meldung mit dem heutigen Muster, sonst nach dem Vorbild der nächsten vorhandenen.

**Hinweistext**

- `Document.TaxNotes` (JSON: Schlüssel, Sprache, Wortlaut), geschrieben beim Ausstellen. Seite, Blatt, Link, Schnittstelle und E-Rechnung lesen ihn über `DocumentDto.Notes`.
- Ein Gegenbeleg übernimmt ihn beim Anlegen. Der Wortlaut gilt für seine Sprache: Wird der Gegenbeleg auf eine andere umgestellt, steht dort der Text von heute.
- `DocumentNoteDto.TaxCases` nennt die Steuerfälle der Zeilen. Die E-Rechnung findet den Grund einer Befreiung darüber und braucht das Modul Steuer nicht mehr dafür.

**Prüfsumme:** Zähler, Zeitraum und Wortlaut stehen darin, aber nur, wenn der Beleg sie hat. Ein Beleg von vorher behält seine Prüfsumme; der Test vergleicht mit einem Wert, den der Stand vor diesem
Paket errechnet hat.

**Datenbank:** eine Migration des Kerns (`DocumentNumberAndNotes`), drei Spalten, die leer sein dürfen. Contracts 0.60.0, Domain 0.33.0, nur Ergänzungen. Rendering ist unverändert.

**Bekannte Grenzen**

- Vorhandene Entwürfe eines Kleinunternehmers behalten den falsch umgerechneten Preis: Er sieht aus wie ein getippter. Den Artikel neu wählen, dann stimmt er. Ausgestellte Belege ändert niemand.
- Der Schalter „Kleinunternehmer" hat kein Datum (S-04): Umgerechnet wird nach dem Stand von heute, auch für ein Belegdatum von früher.
- Eine Lücke genau zwischen dem letzten alten und dem ersten neuen Beleg wird nicht gemeldet.
- Setzt jemand den Zähler im selben Zeitraum zurück und wechselt das Muster, zählen beide Reihen als eine: Eine Lücke der zweiten kann unbemerkt bleiben, eine falsche entsteht nicht.
- Belege von vorher haben keinen Wortlaut: Ist das Modul Steuer aus, zeigen sie weiter den Standardsatz.
- Schon gebuchte Margen bleiben, wie sie sind.
- Belege von vor R-07, deren Leistungstag einen anderen Satz hat als ihr Datum, haben einen Preis nach dem Belegdatum. In einem Entwurf oder einer Kopie davon gilt er als getippt und bleibt.
- `prepare` mit `copyOf` ohne Kontakt gibt die Preise des Originals zurück, wie vor R-07. Erst die Seite lässt sie beim Speichern dem neuen Datum folgen.

**Was die Tests belegen**

- Mit herausgenommener Regel fallen durch: Kleinunternehmer (0 %), letzter Tag, Zähler am Beleg, Wortlaut am Beleg, Prüfung der Sammelrechnung (Tag und Quelle nur mit Ende), Kopie auf der Seite und
  über `prepare`, Hinweis bei „Leistung bis" allein, Art ohne Leistungsdatum, `RateChanges`, Lücken nach Zähler, vier Nachkommastellen bei 0 %.
- Tests, die nur prüfen, dass etwas gleich bleibt, fallen dabei nicht durch: Kunde im Ausland, Wert der alten Prüfsumme, alte Belege ohne Zähler.

**Für die Steuerberatung**

1. Leistungszeitraum über einen Satzwechsel: Es gilt für alles der Satz des letzten Tags (§ 13 Abs. 1 Nr. 1 a, § 27 Abs. 1 UStG). Wer Teilleistungen abrechnet, braucht dafür eigene Belege. Gilt das auch
   für ein Abo, das im Voraus über den Wechsel hinweg abgerechnet wird?
2. Eine Eingangsrechnung mit dem alten Satz und einem Zeitraum, der unter dem neuen endet, wird nicht als Vorsteuer zu diesem Satz erkannt; jemand muss die Position prüfen. Richtig so?
3. Ein Kleinunternehmer mit Kunden im Ausland: Auch dort gilt der Preis des Artikels unverändert.
