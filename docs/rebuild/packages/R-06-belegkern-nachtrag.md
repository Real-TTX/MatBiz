---
id: R-06
title: Belegkern: falsche Entwürfe und Sperre der ganzen Kette
phase: R
lane: server
repo: MatBiz
size: S
depends: [V-04]
status: fertig
---

# R-06 · Belegkern: falsche Entwürfe und Sperre der ganzen Kette

## Ziel

Zwei Fehler im Rabatt als Betrag sind behoben, die die Prüfung von R-01 gefunden hat. Eine falsche Menge in einem Entwurf verschiebt den Rabatt
keines anderen Belegs mehr, und zwei Leute, die zugleich an derselben Kette arbeiten, bekommen dieselben Beträge wie nacheinander.

## Vorher lesen

- `docs/rebuild/packages/V-04-belegkern.md`, Abschnitt „Umsetzung", die Entscheidungen aus der Prüfung (offene Mengen, Rabatt, Sperrregel).
- `src/MatBiz.Domain/Documents/DocumentLedger.cs` und `DiscountShare.cs` (die Regeln, ohne Datenbank).
- `src/MatBiz.Kernel/Documents/DocumentService.Chain.cs` (`CreateSuccessorAsync`, `SuccessorDiscountAsync`) und `DocumentService.Issue.cs`
  (`LockAsync`).
- `tests/MatBiz.Domain.Tests/Documents/ChainWalk.cs` und `RuleBook.cs` (zufällige Ketten gegen die Regeln).

## Umfang

1. **Falscher Entwurf.** Ein Entwurf zählte für den Rabatt der anderen mit seiner Menge, wie sie dasteht, und mit seinem gespeicherten
   Betrag, auch wenn er so nie ausgestellt werden kann:
   - Auftrag über 2 × (10 × 100,00) abzüglich 200,00. Rechnung 1 nimmt die erste Position (100,00), dann tippt jemand 100 statt 10. Rechnung 2
     über die zweite bekam 1000,00 Rabatt und stand auf 0,00. Richtig sind 100,00 Rabatt und 900,00.
   - Auftrag über 10 × 100,00 abzüglich 100,00. Rechnung 1 über 5 wird auf −5 gedreht. Rechnung 2 über alle 10 bekam 50,00. Richtig sind 100,00.

   Für den Rabatt, und nur für ihn, bleibt ein solcher Entwurf mit Stücken und Betrag außen vor. Die Regel liegt in der Domain
   (`DocumentLedger.ForDiscount`), der Kern und `RuleBook` benutzen dieselbe.
2. **Sperre der ganzen Kette.** Gesperrt waren nur die unmittelbaren Quellen. Wurde Rechnung 2 aus dem Auftrag erzeugt, während jemand die
   Stornierung von Rechnung 1 ausstellte, las sie die Mengen von vorher und die Beträge von nachher und bekam 200,00 statt 100,00. `LockAsync`
   nimmt jetzt alle Belege, auf die ein Beleg zurückgeht; `UpdateAsync` und `DeleteDraftAsync` nehmen dieselbe Sperre.

## Nicht im Umfang

- Offene Mengen: Ein überschriebener Entwurf hält sie wie bisher, bis er berichtigt oder gelöscht ist.
- Ein von Hand geänderter Rabatt und eine verringerte Menge: Der Beleg bleibt, wie er eingegeben ist, die nächsten Teile holen es auf (V-04).
- Versucht und verworfen: Entwürfe nach dem Wert ihrer Stücke zählen; ihre Menge auf die der Position kappen; jeden Entwurf mit einer umgedrehten
  Position weglassen. Alle drei machen aus richtigen oder verringerten Entwürfen neue Fehler.

## Fertig, wenn

- [x] Beide Beispiele stehen als Test mit Datenbank (`DocumentChainTests.A_wrong_draft_of_a_bill_moves_no_discount_of_another`).
- [x] `ChainWalk` geht 4000 eigene Ketten mit Entwürfen von Rechnungen (überschrieben, auch so, dass die Menge nur neben den anderen Entwürfen zu
      groß ist, umgedreht, verringert) auf 2 Cent durch, 6 weitere der Kern mit Datenbank.
- [x] Wer eine Kette ändert, wartet auf ihren ersten Beleg, an allen fünf Stellen; die Rechnung neben der Stornierung bekommt 100,00
      (`DocumentLockTests`).
- [x] Die neuen Tests fallen durch, wenn man die Regel, den Weg über Belege dazwischen oder die Sperre herausnimmt.

## Umsetzung

- **Regel:** Ein Entwurf ist falsch, wenn er mehr hat, als die festgeschriebenen Belege (Gegenbelege eingeschlossen) von einer Position lassen, auf die
  er zurückgeht, oder wenn er kein Stück des Belegs hält. Geprüft wird jede Position auf dem Weg bis zum Beleg, um dessen Rabatt es geht. Nur diesen
  selbst zu fragen reicht nicht: Aus einem Angebot über 9 kommt ein Auftrag über 4 und daraus ein Entwurf über 2, in den jemand 7 tippt; 7 passen
  in das Angebot, aber nicht in den Auftrag. Das haben die zufälligen Ketten gefunden.
- **Zusammen zu viel:** Zwei Entwürfe nehmen je 5 von 10 Stück, in einen werden 10 getippt. Allein passen die 10 in die Position, neben dem anderen
  nicht. Dann zählt keiner der Entwürfe, die Stücke dieser Position halten. Ein Entwurf, der schon allein falsch ist, nimmt keinen anderen mit.
- **Geliefert vor einer Korrektur:** 10 bestellt, 10 geliefert, dann 4 vom Auftrag zurückgenommen. Die Lieferung steht, also ist eine Rechnung über
  ihre 10 Stück richtig, wie bei den offenen Mengen (`Standing`). Für Entwürfe unmittelbar aus dem Auftrag gelten die 6.
- **Was bleibt:**
  - Ist von mehreren Positionen eines Entwurfs nur eine umgedreht, zählt er mit den übrigen Stücken und seinem ganzen Betrag. Das ist derselbe
    Fall wie eine verringerte Menge.
  - Eine überschriebene Menge, die in die Position passt und nur wegen etwas anderem zu viel ist, zählt weiter: neben dem Entwurf einer Korrektur
    (Auftrag über 10, Korrekturentwurf über 5, Rechnungsentwurf 5 → 10), oder weil erst ein Beleg weiter vorn nichts mehr hat (die Hälfte des
    Angebots ist schon unmittelbar berechnet, der Entwurf aus dem Auftrag geht von 5 auf 10). Mit 2 × (10 × 100,00) abzüglich 200,00 bekommt die
    zweite Position dann 150,00 statt 100,00, solange der Fehler im Entwurf steht.
- **Sperre:** eine Abfrage mit `WITH RECURSIVE` über `DocumentLink`, die die Vorgänger findet und in der Reihenfolge der Datenbank-Id sperrt. Die Menge
  der Vorgänger kann sich dazwischen nicht ändern: `SaveWithLinksAsync` schreibt die Verknüpfungen in derselben Transaktion wie den Beleg, nur aus
  festgeschriebenen Quellen, und nur `DeleteDraftAsync` entfernt welche, die des gelöschten Entwurfs, aus dem nichts entstanden sein kann.
- **Kosten:** eine Abfrage mehr beim Speichern und Löschen eines Entwurfs; beim Erzeugen und Ausstellen keine. Gemessen an einer Datenbank auf einem
  anderen Rechner (300-mal ein Entwurf mit zehn Positionen, zwei Vorgänger) 11,8 ms mit der Sperre und 11,7 ms ohne. Dazu wartet, wer speichert,
  solange jemand in derselben Kette ausstellt, also so lange, wie PDF und E-Rechnung dieses Belegs brauchen. Andere Ketten warten nicht.
- **Folge für Module:** `UpdateAsync` und `DeleteDraftAsync` beginnen ihre eigene Transaktion, wie das Erzeugen und das Ausstellen schon bisher. Aus einem
  Handler, der in einer Transaktion des Kerns läuft, ruft man sie nicht auf; er hielte die Sperren in einer anderen Reihenfolge.
- **Geändert:** `MatBiz.Domain` (`DocumentLedger.ForDiscount` neu). `MatBiz.Contracts` und `MatBiz.Rendering` sind unverändert.
