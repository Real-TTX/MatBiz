---
id: P-09
title: Geräteschlüssel nach Entzug in MatIdentity
phase: P
lane: server
repo: MatBiz
size: S
depends: [K-16, C-02]
status: vorschlag
---

# P-09 · Geräteschlüssel nach Entzug in MatIdentity

## Ziel

Wird einer Person in MatIdentity der Zugang entzogen, hören auch ihre Geräte auf: Der Schlüssel `mbz_…` einer verknüpften Person gilt
nur, solange sie sich binnen 30 Tagen im Browser bestätigt hat; ein Back-Channel-Logout der ganzen Person beendet ihre Geräte sofort.

## Warum

K-16 gibt jedem Gerät einen Schlüssel, der gilt, bis jemand „Trennen" drückt oder das lokale Konto gesperrt wird. C-02 beendet beim
Back-Channel-Logout nur Sitzungen im Browser. Wer in MatIdentity entfernt wird, behält auf seinem Laptop Zugriff auf die Daten der Firma,
entgegen dem Satz „Abmelden in MatIdentity gilt auch hier" auf der Karte (C-10).

## Grober Umfang

- `Device` (K-16) bekommt `ConfirmedAt`; jede Anmeldung derselben Person im Browser über MatIdentity setzt ihn neu.
- Der Schlüssel-Handler antwortet für eine Person mit `IdentitySubject` und `ConfirmedAt` älter als die Frist mit `401` und
  `code: reconfirm_required`; der Client (D-02) zeigt „Bitte im Browser bestätigen" und startet die Anmeldung neu, ohne die Verbindung
  zu verlieren. Frist als Einstellung `devices.reconfirmDays` (Vorgabe 30). Lokale Konten bleiben, wie sie sind.
- Back-Channel-Logout nur mit `sub` (C-02, `EndSessionsAsync`) widerruft zusätzlich alle Geräte der Person; mit `sid` nur die Sitzung.

## Abhängigkeiten

K-16 (Geräte), C-02 (MatIdentity, Back-Channel). Berührt D-02 (Zustand im Client) und C-10 (Text der Karte).

## Offene Fragen

- Reicht die Frist, oder fragt MatBiz MatIdentity regelmäßig (`people.scim`, C-02)? Bestätigt eine Anmeldung alle Geräte der Person?
- Gilt die Regel auch für Schlüssel fremder Programme (`mbk_`, K-04)? Vorschlag: nein, sie gehören der Firma.
