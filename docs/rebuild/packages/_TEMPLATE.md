---
id: V-09
title: Modul Rechnungen
phase: V
lane: server
repo: MatBiz
size: L
depends: [V-06, V-08]
status: offen
---

# V-09 · Modul Rechnungen

<!--
Vorlage für ein Arbeitspaket. Regeln:
- Der Kopf oben ist maschinenlesbar (plan.mjs). `id`, `title`, `size`, `depends` stehen genau so in PLAN.md.
  lane: server | matui | matdesktop | desktop | matcloud | katalog.  status: offen | in-arbeit | fertig | blockiert | vorschlag | entfallen.
- Deutsch, vollständige Sätze, echte Umlaute. Namen im Code englisch.
- Der Text muss für einen Agenten reichen, der nur CLAUDE.md, ARCHITECTURE.md und dieses Paket kennt. Keine Verweise auf Gespräche.
- Konkret: Pfade, Typnamen, Endpunkte, Tabellen, Rechte, Ereignisse. Was nur vermutet ist, heißt „prüfen".
- 60 bis 140 Zeilen. Diese Kommentare entfernen.
-->

## Ziel

Zwei, drei Sätze: was nach diesem Paket geht und warum es gebraucht wird.

## Vorher lesen

- `docs/rebuild/ARCHITECTURE.md`, Abschnitt …
- Vorlage in Generation 2 (Branch `gen2`): `src/Modules/…/Services/….cs`, `tests/…`
- andere Repos: `MatBill/src/…` (Stand `origin/dev`)

## Umfang

Nummerierte Schritte in der Reihenfolge, in der sie gebaut werden. Bei Größe L mit Schnitten („Sitzung 1: …"), nach denen der Stand
jeweils lauffähig ist.

1. …
2. …

### Daten

Tabellen mit ihren wichtigen Spalten (Schema = Modul-Id), Regeln, die die Datenbank hält.

### Dienste (Business)

Öffentliche Dienste mit ihren Methoden in einer Zeile, DTOs in `MatBiz.Contracts`.

### Schnittstellen

| | |
|---|---|
| Seiten | `/…` |
| API | `GET/POST /api/apps/v1/…` |
| Rechte | `modul.recht` |
| Ereignisse | `modul.ding.geschehen` (veröffentlicht), `…` (behandelt) |
| Einstellungen | … |
| Erweiterungspunkte | … |

## Nicht im Umfang

Was naheliegt, aber in ein anderes Paket gehört (mit dessen Id).

## Fertig, wenn

- [ ] prüfbare Aussage, am besten mit dem Namen des Tests
- [ ] Texte deutsch und englisch, Architekturtests grün, Build ohne Warnung
- [ ] …

## Hinweise

Fallen, Entscheidungen des Inhabers, die das Paket berühren, rechtliche Quelle.
