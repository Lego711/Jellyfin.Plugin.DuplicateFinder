(function () {
  'use strict';
  const root = document.getElementById('duplicate-finder');
  if (!root || !window.ApiClient) return;

  const api = (path, options = {}) => fetch(ApiClient.getUrl('DuplicateFinder/' + path), {
    ...options,
    headers: { ...ApiClient.getHeaders(), ...(options.headers || {}) }
  });
  const $ = id => root.querySelector('#' + id);
  const status = $('status');
  const groupsElement = $('groups');
  const historyElement = $('history');
  const search = $('search');
  let currentGroups = [];
  let currentView = 'cards';
  let scanRunning = false;
  const filterIds = ['filterKind', 'filterResolution', 'filterCodec', 'filterScore', 'filterMinSize', 'filterMaxSize'];

  const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
  }[c]));
  const size = bytes => {
    if (!bytes) return '0 B';
    const units = ['B', 'KB', 'MB', 'GB', 'TB'];
    let value = Number(bytes), index = 0;
    while (value >= 1024 && index < units.length - 1) { value /= 1024; index++; }
    return value.toFixed(index ? 2 : 0) + ' ' + units[index];
  };
  const date = value => value ? new Date(value).toLocaleString() : '–';

  function showTab(name) {
    root.querySelectorAll('[data-tab]').forEach(button => {
      button.setAttribute('aria-selected', String(button.dataset.tab === name));
    });
    root.querySelectorAll('[data-panel]').forEach(panel => {
      panel.hidden = panel.dataset.panel !== name;
    });
  }

  async function loadSettings() {
    const response = await api('Settings');
    if (!response.ok) throw new Error('Einstellungen konnten nicht geladen werden: ' + await response.text());
    const settings = await response.json();
    $('paths').value = (settings.scanPaths || []).join('\n');
    $('hash').checked = !!settings.enableSha256;
    $('filename').checked = !!settings.useFilenameMatching;
    $('sizehint').checked = settings.useFileSizeAsHint !== false;
    $('similarity').value = settings.minimumNameSimilarityPercent ?? 90;
    $('ffprobe').value = settings.ffprobePath || 'ffprobe';
    $('settingsStatus').textContent = 'Einstellungen geladen.';
  }

  function itemUrl(itemId) {
    if (!itemId) return '';
    return ApiClient.getUrl('web/index.html#!/details?id=' + encodeURIComponent(itemId));
  }
  function posterUrl(itemId) {
    if (!itemId || typeof ApiClient.getImageUrl !== 'function') return '';
    try { return ApiClient.getImageUrl(itemId, { type: 'Primary', maxWidth: 180, quality: 80 }); }
    catch (_) { return ''; }
  }

  function filteredGroups() {
    const value = id => $(id).value;
    const minBytes = Math.max(0, Number(value('filterMinSize')) || 0) * 1024 ** 3;
    const maxInput = value('filterMaxSize');
    const maxBytes = maxInput === '' ? Infinity : Math.max(0, Number(maxInput)) * 1024 ** 3;
    const kind = value('filterKind'), resolution = value('filterResolution'), codec = value('filterCodec');
    const minScore = Number(value('filterScore')) || 0;
    const term = String(search.value || '').trim().toLowerCase();

    return currentGroups.map(group => {
      const files = (group.files || []).filter(file => {
        const h = Number(file.height) || 0, c = String(file.videoCodec || '').toLowerCase();
        const mediaKind = String(file.mediaKind || '').toLowerCase();
        const isEpisode = mediaKind.includes('episode') || !!file.seriesName;
        const res = h >= 2000 ? 'uhd' : h >= 1000 ? 'fhd' : h >= 600 ? 'hd' : 'sd';
        const codecKind = c.includes('265') || c.includes('hevc') ? 'hevc' : c.includes('264') || c.includes('avc') ? 'h264' : c.includes('av1') ? 'av1' : 'other';
        const text = [file.fileName, file.fullPath, file.jellyfinName, file.seriesName].join(' ').toLowerCase();
        return (kind === 'all' || (kind === 'episode' ? isEpisode : !isEpisode)) &&
          (resolution === 'all' || resolution === res) &&
          (codec === 'all' || codec === codecKind) &&
          Number(file.sizeBytes || 0) >= minBytes && Number(file.sizeBytes || 0) <= maxBytes &&
          (!term || text.includes(term) || String(group.displayTitle || '').toLowerCase().includes(term));
      });
      return { ...group, files };
    }).filter(group => group.files.length >= 2 && Number(group.matchScorePercent || 0) >= minScore);
  }

  function renderFile(file) {
    const image = posterUrl(file.jellyfinItemId);
    const link = itemUrl(file.jellyfinItemId);
    return `<article class="df-file">
      <div class="df-poster">${image ? `<img src="${esc(image)}" alt="Poster" loading="lazy" onerror="this.remove()">` : 'Kein Poster'}</div>
      <div class="df-file-info">
        <strong>${esc(file.jellyfinName || file.fileName)}</strong>${file.productionYear ? ` (${esc(file.productionYear)})` : '' }
        <small>${esc(file.fileName)} · ${size(file.sizeBytes)}</small>
        <small>${esc(file.width || '–')} × ${esc(file.height || '–')} · ${esc(file.videoCodec || 'Codec unbekannt')} · ${file.audioTracks?.length || 0} Audiospuren · ${file.subtitleTracks?.length || 0} Untertitel</small>
        <small>${esc(file.fullPath)}</small>
        ${file.seriesName ? `<small>${esc(file.seriesName)} · Staffel ${esc(file.seasonNumber ?? '–')} · Episode ${esc(file.episodeNumber ?? '–')}</small>` : ''}
        ${file.audioTracks?.length ? `<small><b>Audio:</b> ${file.audioTracks.map(track => esc([track.language, track.codec, track.channelLayout || track.channels, track.title].filter(Boolean).join(' · '))).join(' | ')}</small>` : ''}
        ${link ? `<small><a href="${esc(link)}">In Jellyfin öffnen</a></small>` : ''}
      </div>
    </article>`;
  }

  function renderGroupCard(group) {
    return `<section class="df-group">
      <div class="df-group-head"><div><h3>${esc(group.displayTitle)}</h3><div class="df-muted">${esc(group.matchType)} · ${group.matchScorePercent ?? 0} % Trefferwert</div></div><span class="df-pill">${esc(group.confidence)}</span></div>
      <p class="df-muted">${esc(group.explanation)}</p>
      <div class="df-muted">${group.files.length} Dateien · ${size(group.files.reduce((sum, file) => sum + Number(file.sizeBytes || 0), 0))}</div>
      <div class="df-files">${group.files.map(renderFile).join('')}</div>
    </section>`;
  }

  function renderTable(visibleGroups) {
    const rows = visibleGroups.flatMap(group => group.files.map(file => `<tr>
      <td><strong>${esc(group.displayTitle)}</strong><div class="df-muted">${esc(group.matchType)}</div></td>
      <td>${group.matchScorePercent ?? 0} %</td><td>${esc(group.confidence)}</td>
      <td>${esc(file.fileName)}<div class="df-muted">${esc(file.fullPath)}</div></td>
      <td>${size(file.sizeBytes)}</td><td>${esc(file.width || '–')} × ${esc(file.height || '–')}</td>
      <td>${esc(file.videoCodec || '–')}</td>
      <td>${file.jellyfinItemId ? `<a href="${esc(itemUrl(file.jellyfinItemId))}">Öffnen</a>` : '–'}</td>
    </tr>`)).join('');
    return `<div class="df-table-wrap"><table><thead><tr><th>Titel / Erkennung</th><th>Score</th><th>Sicherheit</th><th>Datei / Pfad</th><th>Größe</th><th>Auflösung</th><th>Codec</th><th>Jellyfin</th></tr></thead><tbody>${rows}</tbody></table></div>`;
  }

  function renderGroups() {
    const visible = filteredGroups();
    $('resultCount').textContent = `${visible.length} Gruppen · ${visible.reduce((sum, group) => sum + group.files.length, 0)} Dateien`;
    $('viewCards').setAttribute('aria-pressed', String(currentView === 'cards'));
    $('viewTable').setAttribute('aria-pressed', String(currentView === 'table'));
    groupsElement.innerHTML = visible.length
      ? (currentView === 'cards' ? visible.map(renderGroupCard).join('') : renderTable(visible))
      : '<div class="df-empty">Keine Duplikatgruppen für diese Filter gefunden.</div>';
  }

  function renderOverview(groups) {
    const files = groups.reduce((sum, group) => sum + (group.files || []).length, 0);
    const extra = groups.reduce((sum, group) => sum + Math.max(0, (group.files || []).length - 1), 0);
    const bytes = groups.reduce((sum, group) => sum + (group.files || []).reduce((n, file) => n + Number(file.sizeBytes || 0), 0), 0);
    $('statGroups').textContent = groups.length.toLocaleString();
    $('statFiles').textContent = files.toLocaleString();
    $('statExtra').textContent = extra.toLocaleString();
    $('statBytes').textContent = size(bytes);
    $('overviewGroups').innerHTML = groups.length
      ? groups.slice(0, 3).map(renderGroupCard).join('')
      : '<div class="df-empty">Noch keine Duplikatgruppen vorhanden. Starte einen Scan, um deine Mediathek zu prüfen.</div>';
  }

  function renderHistory(items) {
    if (!Array.isArray(items) || !items.length) {
      historyElement.innerHTML = '<div class="df-empty">Noch keine Scan-Historie vorhanden.</div>';
      return;
    }
    historyElement.innerHTML = `<div class="df-table-wrap"><table><thead><tr><th>Abgeschlossen</th><th>Dateien</th><th>Gruppen</th><th>Status</th></tr></thead><tbody>${items.map(item =>
      `<tr><td>${esc(date(item.finishedUtc))}</td><td>${Number(item.filesScanned || 0).toLocaleString()}</td><td>${Number(item.groupsFound || 0).toLocaleString()}</td><td>${esc(item.status || '–')}</td></tr>`
    ).join('')}</tbody></table></div>`;
  }

  async function load() {
    const [statusResponse, groupsResponse, historyResponse] = await Promise.all([
      api('Status'), api('Groups?q=' + encodeURIComponent(search.value || '')), api('History')
    ]);
    if (!statusResponse.ok || !groupsResponse.ok || !historyResponse.ok) throw new Error('API nicht erreichbar. Bitte Administratorrechte und Plugin-Status prüfen.');
    const state = await statusResponse.json();
    currentGroups = await groupsResponse.json();
    const history = await historyResponse.json();
    const scan = state.lastScan;
    status.innerHTML = `<strong>Letzter Scan:</strong> ${esc(date(scan?.finishedUtc))} · <strong>Dateien:</strong> ${Number(scan?.filesScanned || 0).toLocaleString()} · <strong>Gruppen:</strong> ${Number(state.groups || 0).toLocaleString()} · <strong>Status:</strong> ${esc(scan?.status || 'Noch kein Scan')}`;
    renderOverview(currentGroups);
    renderHistory(history);
    renderGroups();
  }

  async function runScan(endpoint, button) {
    if (scanRunning) return;
    scanRunning = true;
    const buttons = [$('scan'), $('scanLibrary')];
    buttons.forEach(item => { item.disabled = true; });
    const oldText = button.textContent;
    button.textContent = 'Scan läuft …';
    status.textContent = 'Scan läuft. Die Dauer hängt von Größe und Anzahl der Mediendateien ab. Die Dateien werden nur gelesen.';
    try {
      const response = await api(endpoint, { method: 'POST' });
      if (!response.ok) throw new Error(await response.text());
      await load();
      status.textContent = 'Scan abgeschlossen. Ergebnisse wurden aktualisiert.';
    } catch (error) {
      status.textContent = error.message || 'Scan fehlgeschlagen.';
    } finally {
      buttons.forEach(item => { item.disabled = false; });
      button.textContent = oldText;
      scanRunning = false;
    }
  }

  async function download(endpoint, filename) {
    try {
      const response = await api(endpoint);
      if (!response.ok) throw new Error(await response.text());
      const blob = await response.blob();
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url; link.download = filename;
      document.body.appendChild(link); link.click(); link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (error) { status.textContent = error.message || 'Export fehlgeschlagen.'; }
  }

  root.querySelectorAll('[data-tab]').forEach(button => button.addEventListener('click', () => showTab(button.dataset.tab)));
  filterIds.forEach(id => $(id).addEventListener('input', renderGroups));
  $('clearFilters').addEventListener('click', () => {
    $('filterKind').value = 'all'; $('filterResolution').value = 'all'; $('filterCodec').value = 'all';
    $('filterScore').value = '0'; $('filterMinSize').value = '0'; $('filterMaxSize').value = '';
    search.value = ''; renderGroups();
  });
  $('viewCards').addEventListener('click', () => { currentView = 'cards'; renderGroups(); });
  $('viewTable').addEventListener('click', () => { currentView = 'table'; renderGroups(); });
  $('scan').addEventListener('click', event => runScan('Scan', event.currentTarget));
  $('scanLibrary').addEventListener('click', event => runScan('ScanLibrary', event.currentTarget));
  $('refresh').addEventListener('click', () => load().catch(error => { status.textContent = error.message; }));
  $('export').addEventListener('click', () => download('ExportCsv', 'jellyfin-duplicate-report.csv'));
  $('exportExcel').addEventListener('click', () => download('ExportExcel', 'jellyfin-duplicate-report.xml'));
  search.addEventListener('input', () => renderGroups());

  $('save').addEventListener('click', async () => {
    const body = {
      scanPaths: $('paths').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean),
      enableSha256: $('hash').checked,
      useFilenameMatching: $('filename').checked,
      useFileSizeAsHint: $('sizehint').checked,
      minimumNameSimilarityPercent: Math.max(70, Math.min(100, Number($('similarity').value) || 90)),
      ffprobePath: $('ffprobe').value
    };
    $('settingsStatus').textContent = 'Speichere Einstellungen …';
    try {
      const response = await api('Settings', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (!response.ok) throw new Error(await response.text());
      $('settingsStatus').textContent = 'Einstellungen gespeichert.';
    } catch (error) { $('settingsStatus').textContent = error.message || 'Speichern fehlgeschlagen.'; }
  });

  Promise.all([loadSettings(), load()]).catch(error => {
    status.textContent = error.message || 'Plugin-Daten konnten nicht geladen werden.';
    $('settingsStatus').textContent = error.message || 'Einstellungen konnten nicht geladen werden.';
  });
}());
