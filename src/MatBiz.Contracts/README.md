# MatBiz.Contracts

Was der Server von MatBiz seinen Seiten, seiner API und seinen Clients sagt: DTOs, Namen von Modulen, Rechten und Features,
Ereignisse, die Lese-Verträge zwischen Modulen und der API-Client. Kennt nur `MatBiz.Domain`.

- Der Server nimmt das Paket als Projekt, der Desktop-Client (MatBizDesktop) und später MatCloud als NuGet-Paket `MatBiz.Contracts`
  aus GitHub Packages (`https://nuget.pkg.github.com/Real-TTX/index.json`, `MatDesign/docs/DOMAIN-PACKAGES.md`), mit fester Version.
- Die Version steht von Hand in `MatBiz.Contracts.csproj` (SemVer). Eine veröffentlichte Version ändert sich nie; wer `MatBiz.Domain`
  anhebt, hebt `MatBiz.Contracts` im selben Commit mit an.
- Veröffentlicht wird vom Workflow `domain` im Repo MatBiz (Tag `MatBiz.Contracts/v<version>`).
