# Jellyfin Duplicate Finder

## Release-Paket

Der Release-Workflow veröffentlicht die Plugin-DLL zusammen mit `meta.json`. Die Metadaten werden vor dem Verpacken gegen Git-Tag, Plugin-GUID und DLL-Datei geprüft.


Read-only plugin for finding likely duplicate movies and TV episodes in Jellyfin-managed media folders.

## Current development snapshot (1.1.1.0)

Implemented in this starter build:
- Admin-only API and embedded dashboard page.
- Configurable filesystem scan roots (configured in `PluginConfiguration`).
- Video container/file enumeration.
- Optional SHA-256 exact-file matching.
- Conservative normalized-filename grouping.
- Optional `ffprobe` metadata extraction: video codec, dimensions, frame rate, duration, audio tracks and subtitle tracks.
- In-memory scan result summary and group filtering.
- CSV export with file paths, sizes, codecs, dimensions, frame rate, duration, audio/subtitle tracks and optional hashes.
- Fixed the embedded dashboard script structure and added debounced search plus CSV export.

Still planned or incomplete:
- A graphical Jellyfin library picker and complete handling of multipart, virtual and remote media.
- Relationally normalized SQLite tables and SQL-backed filtering (current SQLite state is a serialized snapshot).
- Native `.xlsx` export; current Excel-compatible export uses SpreadsheetML 2003 XML.
- Scheduled/incremental scans and saved manual review decisions.
- Full Jellyfin runtime compatibility testing against the target server version.

These are explicitly planned follow-up milestones; this ZIP is source code, not a verified installable release.

## Safety model

The scanner opens media files with read-only access. It does not delete, move, rename, rewrite or otherwise modify media files. SHA-256 is disabled by default and only reads file contents when enabled.

## Requirements

- Jellyfin server API packages 12.4.0 / .NET 10 as used by the supplied YtDlpDownloader project. Adjust package versions to the target server release before building.
- `ffprobe` available on PATH (or configured path) for technical stream details. If unavailable, file listing and filename/hash analysis still work.
- The Jellyfin service account needs read access to configured scan directories.

## Configuration

The initial development snapshot exposes `ScanPaths`, `EnableSha256`, `UseFilenameMatching`, and `FfprobePath` in `PluginConfiguration`. A basic settings panel is included in the embedded dashboard. Configure absolute paths only; do not point at the whole host filesystem.

## Persistenz
Scan-Ergebnisse und die letzten 30 erfolgreichen Scan-Zusammenfassungen werden in `DuplicateFinder/state.json` unter Jellyfins Datenverzeichnis abgelegt. Beim Start werden die gespeicherten Gruppen wiederhergestellt. Die JSON-Datei enthält Metadaten und Pfade, keine Kopien der Mediendateien.

## API

- `GET /DuplicateFinder/Status`
- `GET /DuplicateFinder/Groups?q=term`
- `GET /DuplicateFinder/History`
- `POST /DuplicateFinder/Scan`

All endpoints require Jellyfin administrator elevation.

## Build

```bash
dotnet restore
dotnet build -c Release
```

No build was run in the authoring environment because the .NET SDK is not installed there.


### Erkennung (1.0.2.0)
Der Dateinamenvergleich unterstützt einen konfigurierbaren Ähnlichkeitsschwellwert (70–100 %). Serienepisoden werden anhand ihrer SxxExx- bzw. NxNN-Kennung getrennt gruppiert. Die Dateigröße wird optional als Hinweis ausgegeben; sie allein löst keine Duplikatmeldung aus.


### Jellyfin-Bibliothek scannen (1.0.3.0)
Über „Jellyfin-Bibliothek scannen“ fragt das Plugin die vom Server indexierten Filme und Episoden ab und leitet daraus lokale Scan-Verzeichnisse ab. Zusätzlich konfigurierte manuelle Scan-Pfade werden berücksichtigt. Der Dateisystemscan bleibt lesend; es werden keine Dateien verändert.


### Metadatengewichtete Erkennung (1.0.4.0)
Treffergruppen erhalten einen nachvollziehbaren Score. Die Bewertung gewichtet Titelähnlichkeit (70 %), Laufzeit (bis 20 %), Auflösung (5 %), Videocodec (3 %) und Anzahl der Audiospuren (2 %). Ein vorbereitetes Feld für externe IDs ist vorhanden; die automatische Übernahme von IMDb/TMDb/TVDb-IDs aus Jellyfin ist noch ein eigener Integrationsschritt. Der Score ist ein Prüfhinweis und keine Garantie, dass zwei unterschiedliche Schnittfassungen identisch sind.


### Jellyfin-Metadaten (1.0.6.0)
Beim Bibliotheksscan werden, soweit Jellyfin sie am Medieneintrag bereitstellt, Item-ID, Titel, Produktionsjahr, IMDb-/TMDb-/TVDb-Provider-IDs sowie Serienname, Staffel- und Episodennummer übernommen. Provider-IDs werden defensiv aus der `ProviderIds`-Property gelesen. Episoden werden bei ID-Treffern zusätzlich anhand Staffel/Episode getrennt. Die Metadaten werden nur für gefundene lokale Dateipfade zugeordnet.

Hinweis: Der Scanner durchsucht weiterhin die aus den Bibliothekseinträgen abgeleiteten Verzeichnisse. Eine vollständige Bibliotheks-Picker-Oberfläche und die Behandlung aller Jellyfin-Sonderfälle (z. B. Multipart-Medien, virtuelle Einträge und Remote-Medien) sind noch nicht enthalten.


### Dashboard-Ansichten (1.0.7.0)
Die Treffer lassen sich als Poster-Karten oder kompakte Liste darstellen. Für Jellyfin-Bibliothekseinträge wird das Primary-Bild über die Jellyfin-Web-API geladen und ein Link zum Medieneintrag angeboten. Bei manuellen Pfadscans ohne Jellyfin-Item-ID bleibt der Posterplatzhalter sichtbar.


## Version 1.0.8.0

Die Ergebnisansicht bietet Filter für Medientyp, Auflösung, Videocodec, Mindest-Trefferwert sowie minimale und maximale Dateigröße. Neben CSV steht ein Excel-kompatibler SpreadsheetML-2003-Bericht (`.xml`) zur Verfügung, der direkt mit Microsoft Excel geöffnet werden kann. Es handelt sich nicht um das neuere `.xlsx`-Format.


### SQLite-Speicherung (1.0.9.0)
Der Plugin-Zustand wird in `DuplicateFinder/duplicatefinder.sqlite3` gespeichert. Die Datenbank enthält derzeit eine transaktional aktualisierte Zustandszeile mit serialisierten Gruppen, letztem Scan und maximal 30 Historieneinträgen. Bereits vorhandene `state.json`-Daten werden beim ersten Start importiert und bleiben als Rückfallkopie erhalten. WAL und `synchronous=FULL` sind aktiviert. Jede Verbindung verwendet privaten Cache, `trusted_schema=OFF`, `secure_delete=ON` und ein festes Busy-Timeout. Die native SQLite-Laufzeit wird über `SQLitePCLRaw` 3.x und `SourceGear.sqlite3` eingebunden, damit keine veraltete native SQLite-Bibliothek aus dem bisherigen 2.1.x-Bundle geladen wird. Die Nutzlast ist noch nicht relational normalisiert; SQL-basierte Filter und inkrementelle Indizes sind spätere Schritte.


## Dashboard (1.1.0.0)
Die eingebettete Plugin-Seite ist in die Bereiche Übersicht, Duplikate, Scan-Verlauf und Einstellungen gegliedert. Die Übersicht zeigt aus den vorhandenen Duplikatgruppen abgeleitete Kennzahlen. Für Treffer gibt es eine Posteransicht und eine Tabellenansicht sowie Filter für Medientyp, Auflösung, Codec, Trefferwert und Dateigröße. Die vorhandenen Scan- und Export-Endpunkte werden weiterverwendet.
