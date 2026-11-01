# MatBiz für den Handel einrichten (Beispiel Topas-Hifi)

Ziel: Artikel und Bestand werden **nur noch in MatBiz** gepflegt. Shopify und eBay bekommen sie automatisch, Kleinanzeigen, Audio-Markt und das
HiFi-Forum über die Browser-Erweiterung. Ein verkauftes Einzelstück verschwindet überall, jede Bestellung wird ein Auftrag, die Rechnungen gehen als
DATEV-Datei an den Steuerberater. Die Schritte in dieser Reihenfolge; jeder lässt sich später ändern.

## 1. Grundeinstellungen

1. **Administration › Module**: Vertriebskanäle, Artikel, Lager, Vertrieb, Rechnungen, CRM eingeschaltet lassen.
2. **Administration › Module › Rechnungen › Einstellungen**: Firmenname, Anschrift, Steuernummer/USt-IdNr., Bankverbindung (Pflichtangaben auf der
   Rechnung). Unter *DATEV-Export* Berater- und Mandantennummer und die Erlöskonten – **mit dem Steuerberater abstimmen**, besonders das Konto für
   die Differenzbesteuerung (§ 25a).
3. **Administration › Wertelisten › Zustand**: die Zustände prüfen (Neu, Vorführgerät, B-Ware, Gebraucht, Defekt); eigene ergänzen.
4. **CRM › Kunden**: einen Kunden „Online-Kunden“ anlegen und seine Kundennummer unter **Administration › Module › Vertrieb & Aufträge ›
   Einstellungen › Kunde für Bestellungen aus Kanälen** eintragen. Auf ihn laufen alle Bestellungen aus den Kanälen, der Käufer steht in der
   Lieferadresse.

## 2. Daten aus WISO Mein Büro übernehmen

1. In WISO Kunden und Artikel als CSV exportieren.
2. MatBiz **Import & Export › Import**: die Datei wählen, die Spalten zuordnen (MatBiz erkennt die üblichen Namen wie *Bezeichnung*, *VK netto*,
   *EAN*, *Hersteller*), erst **prüfen**, dann importieren. Für Gebrauchtware gibt es die Spalten *Zustand*, *Seriennummer*, *Einzelstück* und
   *Differenzbesteuerung* (ja/nein).

## 3. Kanäle einschalten

**Administration › Module › Vertriebskanäle › Einstellungen**: je Kanal „… nutzen“ einschalten und, wenn gewünscht, einen **Preisaufschlag in %**
(z. B. für eBay-Gebühren). Darunter der **Fußtext jeder Anzeige** (Abholung, Versand, Gewährleistung).

### Shopify (bis der MatCMS-Shop fertig ist)

1. Im Shopify-Admin *Einstellungen › Apps › Apps entwickeln*: eine App anlegen mit den Admin-API-Rechten **Produkte**, **Inventar** und
   **Bestellungen** (lesen und schreiben); installieren und das **Admin-API-Zugriffstoken** (`shpat_…`) kopieren.
2. In MatBiz Shop-Adresse (`name.myshopify.com`) und Token eintragen.
3. **Vertriebskanäle › Aus Shopify übernehmen**: Produkte mit gleicher Artikelnummer (SKU) oder EAN werden **verknüpft**, die anderen samt Bildern
   als Artikel **übernommen**. Danach nur noch in MatBiz pflegen – jede Änderung geht an Shopify.

### eBay

1. Im [eBay Developer Program](https://developer.ebay.com/my/keys) eine App anlegen; **App-ID** und **Cert-ID** eintragen.
2. Unter *User Tokens* einen **RuName** anlegen, als *Auth accepted URL* die Adresse von **Vertriebskanäle › eBay verbinden** (steht dort) – für
   das echte eBay muss MatBiz über **https** erreichbar sein. Den RuName eintragen.
3. Bei eBay die **Geschäftsrichtlinien** (Zahlung, Rücknahme, Versand) und einen **Artikelstandort** anlegen; ihre Ids und eine
   **Standard-Kategorie** (z. B. 14969 Verstärker) eintragen.
4. **Vertriebskanäle › eBay verbinden › Mit eBay verbinden** und mit dem Verkäuferkonto anmelden. Die Verbindung hält 18 Monate.

Zum Ausprobieren erst *Sandbox* einschalten (eigene Sandbox-App und -Konto bei eBay).

### Kleinanzeigen, Audio-Markt, HiFi-Forum: die Browser-Erweiterung

1. **Administration › API-Schlüssel**: einen Schlüssel mit den Rechten *Kanäle ansehen*, *Auf Kanälen anbieten* und *Artikel ansehen* anlegen.
2. Chrome: `chrome://extensions`, *Entwicklermodus* an, *Entpackte Erweiterung laden*, den Ordner `browser-extension` wählen.
3. In den Optionen der Erweiterung die MatBiz-Adresse und den Schlüssel eintragen, *Verbindung prüfen*.

## 4. Der Alltag

- **Artikel anlegen**: *Artikel › Neuer Artikel*. Titel, Beschreibung (Werkzeugleiste, Vorschau), Bilder hineinziehen (das oberste ist das
  Hauptbild), Preis, bei Gebrauchtware Zustand, Seriennummer, *Einzelstück* und ggf. *Differenzbesteuerung*; den Bestand eintragen. Rechts die
  **Vertriebskanäle** einschalten und **Speichern und veröffentlichen**.
- **Shopify und eBay** stellt MatBiz innerhalb von zwei Minuten ein. **Kleinanzeigen, Audio-Markt, HiFi-Forum**: auf der Seite des Kanals die
  Erweiterung öffnen, *Formular ausfüllen*, prüfen, selbst absenden, dann *Ist online*.
- **Verkauft**: Bestellungen aus Shopify und eBay holt MatBiz alle zehn Minuten; ein Verkauf über Kleinanzeigen & Co. wird in der Erweiterung
  (oder auf der Seite des Artikels unter *Vertriebskanäle*) als **verkauft** gemeldet. In beiden Fällen enden die anderen Angebote eines
  Einzelstücks, und der Vertrieb legt einen **bestätigten Auftrag** an – das Lager reserviert. Was auf Kleinanzeigen & Co. noch zu löschen ist,
  zeigt die Erweiterung unter *Beenden*.
- **Rechnung**: aus dem Auftrag eine Rechnung erstellen und ausstellen; differenzbesteuerte Positionen tragen den Pflichthinweis.
- **Monatsende**: *Finanzen › DATEV-Export*, Zeitraum wählen, Datei an den Steuerberater.

## 5. Was vor dem Echtbetrieb einmal geprüft werden sollte

- Shopify mit einem Entwicklungs-Shop: Einstellen, Ändern (Preis, Bild), Beenden, eine Testbestellung.
- eBay in der Sandbox: Verbinden, Einstellen, Beenden, eine Testbestellung.
- Die Erweiterung auf den echten Seiten von Kleinanzeigen, Audio-Markt und HiFi-Forum (die Formulare der Seiten können sich ändern).
- Die DATEV-Datei probeweise vom Steuerberater einlesen lassen.
