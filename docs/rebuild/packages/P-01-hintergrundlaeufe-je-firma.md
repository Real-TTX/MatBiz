---
id: P-01
title: Hintergrundläufe je Firma
phase: P
lane: server
repo: MatBiz
size: M
depends: [K-05, K-07]
status: vorschlag
---

# P-01 · Hintergrundläufe je Firma

## Ziel

Eine gemeinsame Naht für alles, was MatBiz ohne Menschen tut: Zeitplan (alle n Minuten, täglich um, monatlich am), je Firma als
System-Akteur, nie zweimal gleichzeitig, mit letztem Lauf, Ergebnis und Fehler in einer Tabelle und einer Seite, die das zeigt.

## Warum

K-17, K-19 (`BackupScheduler`), K-20 (`MailSender`), E-04 (`SubscriptionScheduler`), V-10 und C-07 bauen je einen eigenen Dienst;
K-05 bietet `Job<TJob>(TimeSpan every)` nur für Module mit festem Abstand. Jeder löst Akteur, Firma für Firma, Sperre und Nachholen
nach einem Neustart anders; K-17 sagt selbst, dass ein allgemeiner Planer fehlt.

## Grober Umfang

- `IBizJob` im Kern (`Key`, `Schedule`, `Scope` Installation oder Firma, `RunAsync(BizJobContext, ct)`); Erklärung im Manifest über
  `Job<T>(Schedule)` (ersetzt den festen Abstand aus K-05) und für den Kern über `services.AddKernelJob<T>()`.
- `BizScheduler` als ein `BackgroundService` über `kernel.JobRun` (`JobKey`, `CompanyId?`, `NextRunAt`, `LastRunAt`, `LastResult`,
  `LastError`, `LockedUntil`); Lauf mit `IBizHost.RunAs(BizActor.System(companyId))`, nur wo das Modul an ist; ein Fehler hält keinen auf.
- Seite `/Settings/Jobs` (Liste, „Jetzt ausführen"), Ereignis `kernel.job.failed` für P-02; die Dienste oben einzeln umstellen.

## Abhängigkeiten

K-05 (Manifest, `IModuleJob`), K-07 (Systemakteur, Ereignisse). Danach profitieren K-17, K-19, K-20, E-04, V-10 und C-07.

## Offene Fragen

- Läuft MatBiz je mit mehr als einer Instanz gegen eine Datenbank (MatCloud, X-01)? Davon hängt ab, wie ernst die Sperre sein muss.
- Zeitzone der Zeitpläne: die der Firma (K-02) oder die der Installation? K-19 rechnet mit der Installation.
