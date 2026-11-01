# Geparkte Module

Seit 2026-11-01 liegt der Fokus auf dem Handel (Artikel, Lager, Vertriebskanäle; siehe `docs/ROADMAP.md`, Phase 4c). Diese Module sind dafür aus dem
Build genommen, ihr Code bleibt hier erhalten:

| Modul | Ordner | Tests |
|---|---|---|
| Finanzen & Buchhaltung | `Modules/MatBiz.Modules.Accounting` | `tests/AccountingTests.cs` |
| Projekte | `Modules/MatBiz.Modules.Projects` | `tests/ProjectsTests.cs` |
| Personal & Zeiterfassung | `Modules/MatBiz.Modules.Hr` | `tests/HrTests.cs` |
| Service & Wartung | `Modules/MatBiz.Modules.Service` | `tests/ServiceTests.cs` |
| Produktion | `Modules/MatBiz.Modules.Production` | `tests/ProductionTests.cs` |

Nichts hier wird gebaut, geladen oder getestet. Ihre Schemas in einer bestehenden Datenbank bleiben unangetastet liegen.

## Ein Modul zurückholen

1. Ordner zurück nach `src/Modules/`, die Tests nach `tests/MatBiz.Tests/Integration/` (`git mv`).
2. Je eine Zeile in `src/MatBiz.Web/MatBiz.Web.csproj`, `tests/MatBiz.Tests/MatBiz.Tests.csproj`, `MatBiz.slnx` und `Dockerfile` (die `COPY` der csproj).
3. In `tests/MatBiz.Tests/Contracts/ContractTests.cs` das Modul in die beiden Registrys und seinen Pfad in die Prüfung der API aufnehmen, dann die Tests mit
   `MATBIZ_UPDATE_CONTRACTS=1` laufen lassen und `tests/contracts` committen.
4. Die Module haben seit dem Parken keine Änderungen der Plattform mitbekommen: Build und Tests zeigen, was nachzuziehen ist.
