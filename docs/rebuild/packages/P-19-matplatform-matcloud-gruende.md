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
- **Letzte Frage vor dem Ablauf:** `GetStatusAsync` gibt einen Code auf, sobald nach dem Ablauf jemand hinsieht, und `PollAsync` ruft es nach jeder Frage
  auf. MatCloud gibt den Schlüssel eines rechtzeitig bestätigten Codes aber auch danach noch heraus. MatBiz hält den Zustand in den letzten Sekunden
  selbst und fragt nach dem Ablauf noch einmal (`CloudSignIn.StatusAsync`). Offen bleibt nur eine Frage, die vor dem Ablauf beginnt und erst danach ohne
  Antwort endet. Das gehört in `MatCloudConnection`: erst fragen, dann aufgeben.
- **Abbruch durch den Aufrufer:** `PollAsync` und `DisconnectAsync` nehmen dessen Abbruch auch für das Ablegen des Schlüssels. MatBiz gibt ihn deshalb
  nicht weiter.
- **Ergebnis verschwiegen:** `DisconnectAsync` sagt nicht, ob MatCloud das Gerät abgemeldet hat, und `PollAsync` nicht, dass niemand geantwortet hat.
  MatBiz liest beides an der Antwort ab (`CloudAnswer`).
- **Trennen ohne Verbindung:** `DisconnectAsync` wirft eine `DirectoryNotFoundException`, solange es den Ordner `matplatform` nicht gibt.
- **`<mat-connections />`:** Steht `cloud.account` im Manifest, kennt die Zeile eine Verbindung über `MatCloudConnection` nicht, zeigt „Nicht verbunden" und
  darunter ein Formular mit Adresse und Schlüssel. MatBiz nennt `cloud.account` deshalb nicht mehr im Manifest (C-04, niemand liest die Bindung). Eine
  App, die sie liest und trotzdem eine eigene Seite hat, braucht einen Schalter dafür.

## Abhängigkeiten

C-04 (die Seite in MatBiz). Kein Paket wartet darauf. Danach die Kopie in MatBiz mit `tools/matplatform-copy.js` erneuern.

## Offene Fragen

- **Entscheidung des Inhabers:** Die Kopie steckt in jeder Mat-App. Alle gleich nachziehen oder erst MatBiz?
