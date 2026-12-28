# Changelog

## 1.1.2.0
- Ergänzt die Plugin-DLL explizit in `meta.json` unter `assemblies`.
- Vereinheitlicht Plugin-, Assembly- und Dateiversion auf `1.1.2.0`.
- Erweitert die Release-Prüfung: GUID, Assembly-Eintrag, DLL und kopierte `meta.json` werden vor dem Verpacken validiert.

## 1.1.1.0
- Ergänzt die Jellyfin-Plugin-Metadaten `meta.json` im Quellcode.
- Übernimmt `meta.json` beim Publish automatisch in das Plugin-Paket.
- Vereinheitlicht die Paketversion mit AssemblyVersion und FileVersion.

## 1.0.10.0
- Aktualisiert den SQLite-Unterbau auf Microsoft.Data.Sqlite.Core 10.0.13 und SQLitePCLRaw 3.0.5 mit SQLite 3.55.0, um bekannte Schwachstellen veralteter nativer SQLite-Bundles zu vermeiden.
- Härtet SQLite-Verbindungen mit privatem Cache, `trusted_schema=OFF`, `secure_delete=ON` und verbindungsweitem `synchronous=FULL`.
- Verhindert beim Medienscan das Folgen von Symlinks/Reparse-Points und behandelt verzögerte Verzeichnis-Enumerationsfehler korrekt.
- Validiert gespeicherte Scan-Pfade als absolute, existierende Verzeichnisse und behandelt ungültige Einstellungsanfragen sauber.

# Changelog

## 1.0.9.0
- Ersetzt die JSON-Datei als primären Speicher durch SQLite (`DuplicateFinder/duplicatefinder.sqlite3`).
- Speichert den aktuellen Ergebnisstand und die Scan-Historie als transaktional aktualisierte SQLite-Zustandszeile.
- Importiert beim ersten Start vorhandene `state.json`-Daten automatisch in die SQLite-Datenbank.
- Aktiviert WAL und FULL synchronous für robustere lokale Schreibvorgänge.
- Die JSON-Nutzlast bleibt vorerst serialisiert; normalisierte Tabellen und SQL-basierte Filter sind ein späterer Ausbau.
- Medieninhalte werden weiterhin nicht verändert.


## 1.0.8.0
- Ergänzt Filter für Medientyp, Auflösung, Videocodec, Trefferwert und Dateigröße.
- Ergänzt Excel-kompatiblen Export im SpreadsheetML-2003-Format (XML), ohne zusätzliche Laufzeitabhängigkeit.
- CSV-Export bleibt verfügbar.

- Dateien können direkt über ihren Jellyfin-Item-Link geöffnet werden.
- Umschaltbare Poster- und kompakte Listenansicht; manuelle Scan-Ergebnisse zeigen einen neutralen Poster-Platzhalter.
- Bildabruf erfolgt über die Jellyfin-Web-API; keine Bilddateien werden lokal kopiert oder verändert.

## 1.0.3.0
- Direkter Scan der in Jellyfin indexierten Filme und Episoden über ILibraryManager.
- Dashboard bietet getrennte Aktionen für Jellyfin-Bibliothek und manuelle Scan-Pfade.
- Scan bleibt vollständig read-only; manuelle Pfade werden weiterhin zusätzlich berücksichtigt.

## 1.0.2.0
- Ähnlichkeitsbasiertes Dateinamen-Matching mit konfigurierbarem Schwellwert.
- Episoden werden weiterhin getrennt anhand ihrer Episodenkennung verglichen.
- Dateigröße kann als zusätzlicher Hinweis in der Gruppenerklärung erscheinen.
- Einstellungen für Ähnlichkeit und Größenhinweis im Dashboard ergänzt.

# Changelog

## 1.0.1.0
- Added administrator-only CSV export for duplicate groups and technical media details.
- Fixed dashboard JavaScript initialization and settings loading.
- Added debounced search and a CSV export action.
- Kept the scanner strictly read-only.

## 1.0.0.0
- Initial development snapshot.


### 1.0.4.0 – Metadatengewichtete Trefferbewertung
- Vorhandene externe Medien-IDs werden als stärkster Identitätsschlüssel priorisiert; die automatische Übernahme aus Jellyfin ist noch offen.
- Treffergruppen erhalten einen Score aus Titelähnlichkeit, Laufzeit, Auflösung, Videocodec und Audiostream-Anzahl.
- Dashboard zeigt den Trefferwert je Gruppe.
- Hash-Treffer und externe IDs werden vor unscharfen Dateinamentreffern priorisiert, damit Dateien nicht mehrfach gruppiert werden.

### Version 1.0.5.0 – Persistenz und Scan-Historie
- Scan-Ergebnisse, letzter Scan und die letzten 30 erfolgreichen Scan-Zusammenfassungen werden als JSON im Jellyfin-Datenverzeichnis `DuplicateFinder/state.json` gespeichert.
- Ergebnisse und Historie werden beim Start des Plugins wieder geladen.
- Neuer API-Endpunkt `GET /DuplicateFinder/History` und Anzeige der Scan-Historie im Dashboard.
- Schreibvorgänge erfolgen über temporäre Datei und atomaren Austausch; Mediendateien werden weiterhin ausschließlich lesend geöffnet.


## 1.0.6.0
- Übernimmt Jellyfin-Item-ID, Titel, Jahr, Provider-IDs (IMDb/TMDb/TVDb) und Episodenpositionen für Bibliothekseinträge in den Scan.
- Externe-ID-Treffer werden bei Episoden zusätzlich nach Staffel- und Episodennummer getrennt.
- Dateiname-Matching berücksichtigt nun Serienname und Jellyfin-Staffel-/Episodenwerte, wenn vorhanden.
- Provider-ID-Auslesung erfolgt defensiv per Reflection, um Unterschiede zwischen Jellyfin-Modellversionen abzufedern.


## 1.1.0.0
- Dashboard in vier Bereiche gegliedert: Übersicht, Duplikate, Scan-Verlauf und Einstellungen.
- Kennzahlen für Gruppen, Trefferdateien und Datenvolumen ergänzt.
- Filter- und Suchleiste übersichtlicher gestaltet.
- Echte Tabellenansicht neben der Posteransicht ergänzt.
- Scan-Aktionen, Export und Einstellungen in die neue Oberfläche integriert.
- Read-only-Verhalten beibehalten; keine Dateioperationen zum Löschen, Verschieben oder Umbenennen.
