# Plugins für MatBiz entwickeln

Plattform-API **1.0** (`MatBiz.Sdk`, `PlatformInfo.ApiVersion`). Ein Plugin nennt in `plugin.json` den Bereich, mit dem es läuft (`">=1.0 <2.0"`, `"^1.0"`).
Innerhalb einer Hauptversion bleibt das SDK rückwärtskompatibel; eine inkompatible Änderung erhöht die Hauptversion.

## Zwei Arten

### Assembly-Plugin (Backend/UI im Prozess)

Eine .NET-10-Bibliothek (Razor Class Library), die **nur `MatBiz.Sdk`** referenziert und genau **ein** `IMatBizModule` mit der Id des Manifests enthält.
Sie kann alles, was ein eingebautes Modul kann:

| Was | Wie (in `Describe`) |
|---|---|
| Rechte | `module.Permission("acme-hello.view", "…", "…", PlatformRole.User)` – Präfix = Id |
| Ereignisse veröffentlichen | `module.Event<Payload>("acme-hello.thing.done", 1, "…")`, dann `db.Publish(...)` im `ModuleDbContext` |
| Ereignisse empfangen | `module.On<Handler>("crm.customer.created")` – Handler implementiert `IEventHandler`, muss Duplikate vertragen |
| Datenbank | `module.Database<HelloDbContext>("acme_hello")` – eigenes Schema, eigene EF-Migrationen im Plugin |
| Einstellungen | `module.Setting(new SettingDefinition(...))` – Formular in Administration › Module |
| Menü | `module.Menu("Erweiterungen", 90, new MenuEntry("…", "/acme-hello", "sparkles", "acme-hello.view"))` |
| Seiten | Razor Pages unter `Areas/<id>/Pages` (Layout und Controls der Plattform) |
| API | `MapApi(api)` – `api` ist schon `/api/v1/<id>`; `.RequirePermission("…")` je Endpunkt |
| Dashboard, Suche, Freigaben | `DashboardTile<T>()`, `Search<T>()`, `Share<T>()` |

Verboten (die statische Prüfung beim Hochladen lehnt das Paket ab): Verweise auf `MatBiz.Web` oder andere Module, `System.Diagnostics.Process`,
`System.Reflection.Emit`, P/Invoke und `NativeLibrary`, `AssemblyLoadContext`, `Assembly.Load*`, `Environment.Exit`. Die Dateien werden bei jedem Start
gegen den SHA-256 der Installation geprüft. **Wichtig:** Code im Prozess lässt sich in .NET nicht wirksam sandboxen; die Prüfung ist eine Hürde, keine
Garantie. Installiere Assembly-Plugins nur aus vertrauenswürdiger Quelle, sonst als Integrations-Plugin (Administration › Sicherheit kann
Assembly-Plugins ganz abschalten).

Paket: ein ZIP mit `plugin.json` im Wurzelverzeichnis und der/den DLL(s) des Plugins – ohne SDK und Framework (`scripts/package-plugin.ps1`).

```json
{
  "id": "sample-hello",
  "name": "Hallo-Plugin (Beispiel)",
  "version": "1.0.1",
  "kind": "assembly",
  "author": "MatBiz",
  "description": "…",
  "platform": ">=1.0 <2.0",
  "entryAssembly": "MatBiz.Plugins.Sample.dll",
  "permissions": ["sample-hello.view", "crm.customers.read"]
}
```

Migrationen eines Plugins: `dotnet ef migrations add Initial -p plugins/<Plugin> -s plugins/<Plugin> -c <Context> -o Data/Migrations` (mit einer
`ModuleDesignTimeFactory<TContext>("schema")` im Plugin).

### Integrations-Plugin (außerhalb, Sandbox über HTTP)

Ein eigener Dienst in beliebiger Sprache. Er wird nur mit `plugin.json` installiert und beim Aktivieren mit einem **Mandanten** verbunden:

- MatBiz erzeugt einen **API-Schlüssel** mit genau den Rechten aus `permissions` und einen **Webhook** auf `baseUrl + webhookPath` für die `events`.
  Schlüssel und Webhook-Geheimnis werden einmal angezeigt.
- `ui`-Seiten erscheinen im Menü unter „Erweiterungen“ und werden in einem **Sandbox-Frame** (`allow-scripts allow-forms`, kein Same-Origin) geladen,
  mit `?tenant=<id>`.
- Deaktivieren widerruft den Schlüssel und entfernt den Webhook.

```json
{
  "id": "remote-sample",
  "name": "Integrations-Beispiel",
  "version": "1.0.0",
  "kind": "remote",
  "platform": "^1.0",
  "baseUrl": "https://integration.example.com",
  "webhookPath": "/matbiz/webhook",
  "permissions": ["crm.customers.read"],
  "events": ["crm.customer.created", "crm.customer.updated"],
  "ui": [{ "title": "Integration", "path": "/matbiz/ui", "icon": "plug" }]
}
```

## Eigene Felder und Wertelisten

Ein Modul (oder Assembly-Plugin) erlaubt eigene Felder für eine Datensatzart und bringt Wertelisten mit; die Administration pflegt Felder
(Administration › Eigene Felder) und Werte (Administration › Wertelisten) je Mandant.

```csharp
module
    .CustomFields("crm.customer", "Kunde")
    .Lookup("crm.industry", "Branche", ("handel", "Handel"), ("it", "IT & Software"));
```

- **Speichern**: eine jsonb-Spalte im eigenen Datensatz (z. B. `CustomValues`) – die Werte bleiben in der Datenhoheit des Moduls.
- **Prüfen**: `ICustomFields.ValidateAsync(type, werte, bisherigesJson)` – Pflicht, Länge, Zahl, Datum, Auswahl nur aus der Liste, Verweis mit Id;
  die Werte kommen aus dem Formular (`CustomFieldPost.Read(Request.Form)`, Feldnamen `cf.{key}`) oder aus der API (`customFields`-Objekt).
  Nicht gesendete Felder bleiben, wie sie sind; Fehler unter `cf.{key}`.
- **Formular**: `<partial name="_CustomFields" model="Model.CustomForm" />` mit `ICustomFields.FormAsync(...)`; **Anzeige**:
  `<partial name="_CustomValues" model="Model.CustomValues" />` mit `ICustomFields.DisplayAsync(...)`.
- **API und Ereignisse** geben die Werte als `customFields` mit: Text und Datum (`yyyy-MM-dd`) als Zeichenkette, Zahl als Zahl, Ja/Nein als Boolean,
  Auswahl als Schlüssel, Mehrfachauswahl als Array, Verweis als `{"id": 42, "label": "…"}`.
- **Wertelisten** liest `ILookups.ValuesAsync("crm.industry")`; gespeichert wird immer der Schlüssel. `GET /api/v1/platform/lookups/{key}` und
  `GET /api/v1/platform/fields/{type}` beschreiben beides für Integrationen; `GET /api/v1/platform/records?type=…&q=…` sucht Datensätze für Verweise
  (über die Suche des Moduls, das die Datensatzseite besitzt).

## Lebenszyklus

1. **Hochladen** (Administration › Plugins): Manifest, Plattform-Version, Rechte und Ereignisse (müssen existieren), Paketgröße, Pfade, statische Prüfung.
2. **Installiert**: die Dateien liegen in `/data/plugins/<id>/<version>/`.
3. **Aktivieren**: ein Administrator bestätigt alle Rechte. Ein Assembly-Plugin wird beim **nächsten Start** geladen (Knopf „Jetzt neu starten“; der
   Container startet dank `restart: unless-stopped` neu), ein Integrations-Plugin ist sofort verbunden.
4. **Aktualisieren**: eine **höhere** Version desselben Plugins hochladen. Verlangt sie neue Rechte, wird sie deaktiviert, bis ein Administrator sie
   bestätigt. Die alte Version bleibt für **„Zurücksetzen“**.
5. **Deaktivieren** und **Entfernen** (optional mit dem Schema des Plugins).
6. Ein Plugin, das beim Start nicht lädt (Hash, Abhängigkeit, Migration, Ausnahme), wird mit Grund als *Fehler* markiert; MatBiz startet trotzdem.

Jeder Schritt steht im Audit-Log und wird als Ereignis `platform.plugin.changed` veröffentlicht.
