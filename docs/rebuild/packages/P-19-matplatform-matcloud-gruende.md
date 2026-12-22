---
id: P-19
title: MatPlatform nennt Gründe statt Sätze (MatCloudConnection)
phase: P
lane: matui
repo: MatDesign
size: S
depends: [C-04]
status: vorschlag
---

# P-19 · MatPlatform nennt Gründe statt Sätze (MatCloudConnection)

## Ziel

`MatCloudConnection` sagt einer App, **warum** etwas nicht ging, mit einem festen Grund statt mit einem deutschen Satz, und hält die Regeln für
eine eingegebene Adresse selbst ein. Danach fällt in MatBiz weg, was C-04 darum herum gebaut hat.

## Warum

MatBiz ist zweisprachig und zeigt nie, was die Gegenseite wörtlich antwortet. MatPlatform 2.7.0 liefert nur Sätze auf Deutsch, und in
`MatCloudException.Message` steht mal ein eigener Satz, mal der Text aus der Antwort des Servers. C-04 hat die Kopie nicht angefasst und liegt
deshalb mit eigenen Regeln davor (`src/MatBiz/Connections`). Jede andere App mit MatPlatform hat dieselbe Lücke.

## Grober Umfang

- **Grund statt Satz:** ein Aufzählungswert in `MatCloudStatus` und `MatCloudException` (Code abgelaufen, abgelehnt, Gerät entfernt, Schlüssel nicht
  lesbar, App ausgeschaltet, nicht erreichbar, keine MatCloud, überlastet). Der Satz bleibt für Apps, die ihn schon zeigen. MatBiz erkennt den Grund
  heute an Wörtern des Satzes (`MatCloudAccount.EndOfSignIn`).
- **Eigener Satz und Satz des Servers getrennt:** Eine App entscheidet selbst, ob sie den Text der Gegenseite zeigt.
- **Ausgeschaltet (403) als Zustand:** heute eine Ausnahme bei jedem Aufruf. MatBiz merkt sich den Zustand in der letzten Prüfung.
- **Abgelaufener Code bei verlorener Verbindung:** Der Zustand springt auf `Lost` zurück, der Satz zum Code geht dabei verloren.
- **Adresse prüfen:** `NormalizeServer` weist Adressen mit Benutzer (`name@`), Abfrage oder Anker nicht ab, und der Client folgt Weiterleitungen.
  MatBiz prüft vorher (`CloudAddress`) und stellt Weiterleitungen beim Client ab (`HostConnectionServices`).
- **Größe der Antwort:** Eine Antwort wird unbegrenzt gelesen. MatBiz begrenzt sie auf 1 MB (`CloudAnswers`).
- **Hintergrund-Abfrage:** `pollInBackground` hört beim ersten Fehler einer überlasteten MatCloud auf und meldet das Ergebnis niemandem. Gebraucht
  wird ein Rückruf „verbunden" (genau einmal). MatBiz fragt deshalb selbst (`CloudSignIn`); der Takt aus der Antwort (`IntervalSeconds`) fehlt dafür
  in `MatCloudLinkStart`.
- **Kaputte `matcloud.json`:** Eine nicht lesbare Datei wirft eine `JsonException` bis in die Seite. Sie soll „verloren" bedeuten.
- **Trennen ohne Verbindung:** `DisconnectAsync` wirft eine `DirectoryNotFoundException`, solange es den Ordner `matplatform` nicht gibt.
- **`<mat-connections />`:** Die Zeile für MatCloud kennt eine Verbindung über `MatCloudConnection` nicht und zeigt „Nicht verbunden",
  darunter ein zweites Formular „Sichert und sendet über das Konto bei" mit Adresse und Schlüssel. Eine App mit eigener Seite dafür soll beides
  abschalten können.

## Abhängigkeiten

C-04 (die Seite in MatBiz). Kein Paket wartet darauf. Danach die Kopie in MatBiz mit `tools/matplatform-copy.js` erneuern.

## Offene Fragen

- **Entscheidung des Inhabers:** Die Kopie steckt in jeder Mat-App. Alle gleich nachziehen oder erst MatBiz?
