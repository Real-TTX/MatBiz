---
id: P-15
title: Webhook-Ziele auf gehosteten Servern einschränken
phase: P
lane: server
repo: MatBiz
size: S
depends: [K-07, E-14]
status: vorschlag
---

# P-15 · Webhook-Ziele auf gehosteten Servern einschränken

## Ziel

Auf einer gehosteten Installation (MatCloud, ein Server für viele Kunden) ruft MatBiz keine Adressen im eigenen Netz des Betreibers: die
Webhooks des Kerns (K-07) und die Webhooks von Regeln (E-14) gehen dort nur an öffentliche Adressen. Auf einem Server im eigenen Haus bleibt
alles, wie es ist.

## Warum

K-07 und E-14 prüfen eine Adresse nur auf `http` oder `https`, damit Nachbar-Apps im eigenen Netz erreichbar bleiben (ein Server im Büro ruft
seine eigenen Dienste). Auf einem gehosteten Server ist dieselbe Freiheit ein Weg in das Netz des Betreibers: Wer `kernel.webhooks.manage`
hat, lässt MatBiz `http://10.0.0.5/…` oder `http://169.254.169.254/…` aufrufen (Server-Side Request Forgery). Die Antwort liest MatBiz zwar
nicht, der Aufruf selbst kann aber schon etwas auslösen. Die Prüfung von E-14 hat das gesehen; die Entscheidung war, es hier zu regeln statt
die Adressen im eigenen Netz überall zu verbieten.

## Grober Umfang

- Eine Einstellung der Installation (nicht je Firma) `kernel.webhooks.publicOnly`, Vorgabe aus; MatCloud schaltet sie beim Einrichten ein.
- Ist sie an: beim Speichern (Webhook, Regel) und noch einmal beim Senden (`WebhookSender`) die Adresse auflösen und ablehnen, was auf eine
  private, lokale, Link-Local- oder Multicast-Adresse zeigt (IPv4 und IPv6, auch nach DNS-Auflösung; DNS-Rebinding: die geprüfte Adresse
  ist die, an die verbunden wird, über einen `ConnectCallback` des `SocketsHttpHandler`).
- Fehlercode `address_not_public` am Feld der Adresse; im Protokoll der Zustellung derselbe Grund.
- Tests mit `127.0.0.1`, `10.x`, `169.254.169.254`, `[::1]`, einem Namen, der auf eine private Adresse zeigt, und einer öffentlichen Adresse.

## Abhängigkeiten

K-07 (Webhooks und `WebhookSender`), E-14 (Webhooks von Regeln über die Warteschlange des Kerns).

## Offene Fragen

- Gilt die Einstellung auch für andere Aufrufe nach außen (MatAi, Kataloge, C-09), oder bekommen sie je ein eigenes Paket?
