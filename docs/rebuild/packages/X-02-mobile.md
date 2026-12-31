---
id: X-02
title: MatBizMobile
phase: X
lane: mobile
repo: MatBizMobile
size: L
depends: [K-16]
status: fertig
---

# X-02 · MatBizMobile

## Ziel

MatBiz auf iPhone und iPad, später Android: erfassen und freigeben statt alles können. Vier Dinge für unterwegs: „Heute“ mit
Kennzahlen und „Zu erledigen“, einen Beleg scannen, ein Angebot beim Kunden schreiben, einen Bestand nachsehen. Dies ist ein
Ausblick; vor dem Start wird er in Pakete je Bildschirm zerlegt.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitte 5.4, 5.5 und 7; Mockup `docs/rebuild/mockups/10-phone.html`; `Matthix.Apps/docs/NAMING.md`.
- MatKit (`origin/main`, Tag `v0.2.0`): `README.md`, `Sources/MatKit/DeviceSignIn.swift` (`start`, `poll`, `waitForToken`),
  `KeychainStore`, `MatClient`, `MatLayout`, `MatAppHeader`. MatDoMobile (`origin/main`): `CLAUDE.md` als Muster für den Aufbau.

## Umfang

Warum später: Die App ist ein Client der Client-API. Sie lohnt erst, wenn die Module dahinter stehen und der Desktop-Client gezeigt
hat, dass `me`, `changes` und die Endpunkte der Module für einen fremden Client reichen.

1. Repo `MatBizMobile` nach dem Gerüst von MatDoMobile: `ios/` (SwiftUI, iOS 17, XcodeGen, MatKit über seinen Tag), `android/` als
   Platzhalter, `CLAUDE.md`, Symbol aus dem Web-Repo, Kopf der Einstellungen mit Logo und Namen (`MatAppHeader`).
2. Verbinden: Adresse des Servers, Anmelden im Browser über `device/start` und `device/poll`, Schlüssel im Schlüsselbund, Firmenwahl.
   Die gewählte Firma geht als Kopfzeile `X-MatBiz-Company` mit jedem Aufruf. Die Reiter folgen `GET me`: Ein ausgeschaltetes Modul hat
   keinen Reiter.
3. „Heute“: Kacheln und „Zu erledigen“ mit den Aktionen des Servers. Scannen: Kamera oder Datei, Hochladen als Eingangsrechnung
   (W-04); der Server erkennt, die App zeigt den Vorschlag zum Bestätigen.
4. Angebot vor Ort: Kontakt, Positionen aus Artikeln, Summen vom Server (`POST calculate`), als Entwurf speichern, senden (V-11).
5. Lager: Artikel suchen oder Strichcode scannen, Bestand je Lagerort, Zugang und Abgang buchen.
6. iPad: Seitenleiste statt Reiter, Liste und Detail nebeneinander (`MatLayout`). Auslieferung über TestFlight.

## Nicht im Umfang

Ausstellen, Mahnlauf, Steuer, Einstellungen (Web und Desktop); Schreiben ohne Netz; Android; Stempeln (E-13) und Aufmaß (E-07) später.

## Fertig, wenn

- [ ] Die Zerlegung in Pakete je Bildschirm liegt vor; der Inhaber hat das GitHub-Repo und die Bundle-Id angelegt.
- [ ] Anmelden im Browser gegen einen Test-Server, Schlüssel im Schlüsselbund, Abmelden entfernt ihn; UI-Test auf iPhone und iPad.
- [ ] Die vier Bildschirme laufen gegen die Demodaten „Klangwerk“; ein ausgeschaltetes Modul ist in der App nicht zu sehen.
- [ ] Ein gescannter Beleg erscheint im Web als Eingangsrechnung mit Vorschlag; nichts wird ohne Bestätigung gebucht.
- [ ] Texte deutsch und englisch; `Matthix.Apps`: `data/inventory/MatBizMobile.json`, Variante in `catalog/families.json`, `node tools/build.mjs`.

## Hinweise

- Voraussetzungen außer `depends`: V-09, W-01, W-04, K-17 und K-18 für die vier Bildschirme; der Mac mini als Build-Maschine.
- Spur `mobile`: Das Repo `MatBizMobile` bekommt seinen Branch ab dessen `dev`; der Stand dieses Pakets ist ein eigener Commit in
  MatBiz `next`. Die Regeln kommen aus MatKit und MatDoMobile, nicht aus MatDesktop.
- Offene Fragen: Reicht die Client-API (Datei als Eingangsrechnung hochladen, Aktionen an „Zu erledigen“)? Rechnet die App Summen
  selbst mit einem Swift-Port von `MatBiz.Domain` gegen gemeinsame Testfälle (`MatDesign/docs/DOMAIN-PACKAGES.md`) oder fragt sie
  immer den Server? Über welchen Weg kommen Mitteilungen (Push)?
- Entscheidung des Inhabers: zuerst iOS und nur diese vier Aufgaben. Der Plan nimmt das an.
