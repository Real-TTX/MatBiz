---
id: X-01
title: MatBiz als Modul in MatCloud
phase: X
lane: matcloud
repo: MatBiz
size: L
depends: [C-04, V-12, W-05]
status: offen
---

# X-01 · MatBiz als Modul in MatCloud

## Ziel

Ein Betrieb ohne eigenen Server nutzt MatBiz in seinem MatCloud-Konto: dieselben Seiten und dieselbe API wie im eigenen Container,
unter `/Biz`, mit dem Speicher des Kontos (Stufe 3 aus ARCHITECTURE 8). Dies ist ein Ausblick, kein fertiger Auftrag: Vor dem Start
wird das Paket in zwei bis drei Pakete mit eigenem „Fertig, wenn“ zerlegt.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 3, 5.1 und 8; `research/04-matcloud.md`, Abschnitt 3; MatDesign `docs/PRODUCT-MODULES.md`.
- MatCloud, Stand `origin/dev`: `CLAUDE.md`, `docs/MODULES.md` („A module from a product's repository“: sechs Schritte, vier Regeln aus
  `ModuleRuleTests.cs`), `src/MatCloud.Modules/ICloudModule.cs`, `HostServices.cs`, `src/MatCloud/Modules.cs`. Muster: ThixContacts.

## Umfang

Warum später: Kern, Verkaufskette (V-12) und Auswertungen (W-05) müssen im eigenen Container im Einsatz sein, bevor eine zweite Art
zu laufen dazukommt. Die Naht `IBizHost` ist seit F-02 da, damit dies kein Umbau wird.

1. Prüfung vorab: Startet `MatBiz.Web` ohne den Host `MatBiz`? Ergebnis: die Stellen, die Konten, Sitzungen oder `/data` voraussetzen.
2. `src/MatBiz.CloudModule`: `BizModule : ICloudModule` (`AppId = "matbiz"`, `Home = "/Biz"`), Verweis nur auf `MatCloud.Modules` 1.5.0
   mit `PrivateAssets="all"`. `CloudBizHost` macht aus dem `Actor` von MatCloud den Handelnden von MatBiz; Dateien über `IModuleFiles`,
   Platz über `ICloudStorage.ProblemAsync` (Meldung bei 507 wörtlich), `DeleteDataAsync` und `UsageAsync` über alle Schemas.
3. Daten: jeder `DbContext` der Module in `DbContexts`, auf `IModuleDatabase.ConnectionString`, Historie im eigenen Schema; der Host
   setzt das Schema-Präfix aus K-01 auf `matbiz_` (alle Module teilen eine Datenbank, also `matbiz_contacts`, `matbiz_stock` …).
4. Veröffentlichen: `MatBiz.Web` und `MatBiz.CloudModule` mit einer Version nach GitHub Packages, Tag `MatBiz.Module/v<x>`.
5. PR in MatCloud nach dessen Regeln, Branch ab dem `dev` von MatCloud (der Stand dieses Pakets ist ein eigener Commit in MatBiz `next`): `<MatBizModuleVersion>` in `Directory.Build.props`, `PackageReference` in `MatCloud.csproj`,
   Paket-Id in `nuget.config`, eine Zeile in `InstalledModules.Install()`, Marke in `AppBrands` (C-03); dort kein Code von MatBiz.
6. Client: Verbindungsart „MatCloud“ in MatBizDesktop (App-ID `biz`), dieselbe Client-API unter `/api/v1/matbiz/…` hinter `ForApp`.

## Nicht im Umfang

Mail und Sicherung des eigenen Servers über MatCloud (C-04, C-05); App-IDs (C-03); Umzug einer Installation in die Cloud (braucht X-06).

## Fertig, wenn

- [ ] Die Zerlegung liegt als Paketdateien vor, und der Inhaber hat der Reihenfolge zugestimmt.
- [ ] `MatBiz.Web` startet in einem Testhost ohne das Projekt `MatBiz`; ein Architekturtest hält das fest.
- [ ] `ModuleRuleTests` in MatCloud sind grün, der Start meldet kein `SchemaProblem`; der Durchlauf aus V-12 läuft gegen MatCloud.
- [ ] Ein Konto über seinem Platz bekommt die Meldung von MatCloud wörtlich; Löschen eines Kontos entfernt alle Daten von MatBiz.
- [ ] MatBizDesktop verbindet sich mit „MatCloud“ und zeigt dieselben Module.

## Hinweise

- Voraussetzungen außer `depends`: C-03 mit MatCloud veröffentlicht, `MatBiz.Domain` und `MatBiz.Contracts` als Pakete (F-03).
- Schemas: MatBiz nennt jedes Schema wie sein Modul (`contacts`, `stock`). In der einen Datenbank von MatCloud stießen solche Namen
  mit anderen Modulen zusammen; deshalb nimmt `BizDbContext` seit K-01 ein Schema-Präfix vom Host (Vorgabe keins, in MatCloud `matbiz_`).
- Offene Fragen: Ist eine Firma ein Konto, oder teilen sich mehrere Konten eine Firma? Laufen Outbox, Abos und Mahnlauf über
  `ICloudModule.MaintainAsync` oder als eigene Hintergrunddienste?
- Entscheidung des Inhabers: ob, wann und mit welchem Tarif (Free hat 1 GB). Der Plan nimmt an: nach der ersten echten Installation.
