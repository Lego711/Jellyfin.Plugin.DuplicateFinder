# Technical specification – Jellyfin Duplicate Finder

## Product goals
Read-only duplicate analysis for movies, TV series and individual episodes. The product groups alternate encodes of the same title while separately identifying byte-identical copies. It must never offer delete, move, rename or write-back operations.

## Detection tiers
1. Exact file: SHA-256 match. Optional, off by default. This proves byte identity.
2. Same media identity: Jellyfin external provider IDs (IMDb/TMDb/TVDb) plus media kind. For episodes, series identity + season + episode number. Multiple encodes remain separate files in one group.
3. Filename candidate: normalized title/year and parsed SxxEyy or NxM tokens. Similarity-only matches are review candidates, never silently promoted to certain.
4. Technical evidence: runtime, size, resolution, codecs, bitrates and stream layouts support confidence and display; they must not independently prove same-title identity.

## Scan scope
Movies and episodes only; ignore trailers, extras, samples and non-video files by default. Scan selected Jellyfin libraries, respecting accessible paths and avoiding symlink loops. Provide cancellation, progress, per-file error handling and incremental rescans based on path, size and last-write timestamp.

## Media details
Path, filename, byte size, container, runtime, video codec, dimensions, FPS, bitrate, pixel format, bit depth, color transfer/HDR indicators, audio track language/codec/channels/layout/bitrate/title, subtitle language/codec/title/external-vs-embedded, Jellyfin item ID and provider IDs.

## Persistence
SQLite database owned by the plugin. Tables: ScanRuns, MediaFiles, MediaStreams, DuplicateGroups, DuplicateGroupMembers, ManualMatchOverrides. Persist hashes only when enabled. Do not persist credentials or external service tokens.

## API and UI
Admin-only endpoints for scan start/cancel/progress, dashboard stats, group list/detail, filters, scan history, settings and exports. Dashboard includes poster cards, detailed comparison table, expandable file rows, search, filters, confidence explanations, storage totals, CSV and XLSX export.

## Performance
Bounded concurrency; no full-file hash unless enabled; stream hashes asynchronously with cancellation. Cache probe results keyed by path + length + last-write time. Never load whole media files into memory.

## Security and safety
Require administrator authorization. Canonicalize configured roots; reject paths outside configured roots. Open files read-only with sharing that does not block playback. No filesystem mutation APIs in scanner services. Exports contain paths and should be admin-only.

## Milestones
M1 scanning + filename/hash matching + basic dashboard (current development snapshot, partial).
M2 Jellyfin library integration + provider IDs + episode identity + poster retrieval.
M3 persistent SQLite, progress/cancel, incremental scans and history.
M4 polished UI, filters, CSV/XLSX, settings and scheduled scans.
M5 tests, compatibility verification, release metadata and store artwork.
