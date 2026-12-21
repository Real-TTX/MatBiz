# MatBiz.Domain

Die reinen Regeln von MatBiz: Belegrechnung, Steuerfälle, Nummernmuster, Preisfindung, Lagerregeln. Ohne Dateien, ohne Uhr, ohne
Datenbank, ohne Reflection (trimmbar, `IsAotCompatible`).

- Der Server nimmt das Paket als Projekt, der Desktop-Client und jede andere App als NuGet-Paket `MatBiz.Domain` aus GitHub Packages
  (`MatDesign/docs/DOMAIN-PACKAGES.md`). Niemand kopiert Logik.
- Einzige Abhängigkeit sind reine Domain-Pakete derselben Art: `MatBill.Domain` 1.0.0, unverändert genutzt. Neue Regeln entstehen hier,
  nicht im Repo MatBill.
- Die Version steht von Hand in `MatBiz.Domain.csproj` (SemVer).

## Inhalt

| Typ | Regel |
|---|---|
| `Rounding` | kaufmännisches Runden auf n Stellen (ab der Hälfte weg von null) |
