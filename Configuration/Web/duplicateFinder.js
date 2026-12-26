(function () {
  'use strict';
  const root = document.getElementById('duplicate-finder');
  if (!root || !window.ApiClient) return;
  const api = (path, options = {}) => fetch(ApiClient.getUrl('DuplicateFinder/' + path), {
    ...options,
    headers: { ...ApiClient.getHeaders(), ...(options.headers || {}) }
  });
  const status = root.querySelector('#status');
  const groups = root.querySelector('#groups');
  const history = root.querySelector('#history');
  const search = root.querySelector('#search');
  let currentGroups = [];
  let currentView = 'cards';
  const filterIds = ['filterKind', 'filterResolution', 'filterCodec', 'filterScore', 'filterMinSize', 'filterMaxSize'];
  const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
  }[c]));
  const size = bytes => {
    if (!bytes) return '0 B';
    const units = ['B', 'KB', 'MB', 'GB', 'TB'];
    let value = bytes, index = 0;
    while (value >= 1024 && index < units.length - 1) { value /= 1024; index++; }
    return value.toFixed(index ? 2 : 0) + ' ' + units[index];
  };

  async function loadSettings() {
    const response = await api('Settings');
    if (!response.ok) throw new Error('Einstellungen konnten nicht geladen werden.');
    const settings = await response.json();
    root.querySelector('#paths').value = (settings.scanPaths || []).join('\n');
    root.querySelector('#hash').checked = !!settings.enableSha256;
    root.querySelector('#filename').checked = !!settings.useFilenameMatching;
    root.querySelector('#sizehint').checked = settings.useFileSizeAsHint !== false;
    root.querySelector('#similarity').value = settings.minimumNameSimilarityPercent ?? 90;
    root.querySelector('#ffprobe').value = settings.ffprobePath || 'ffprobe';
  }

  async function load() {
    const [statusResponse, groupsResponse, historyResponse] = await Promise.all([
      api('Status'), api('Groups?q=' + encodeURIComponent(search.value)), api('History')
    ]);
    if (!statusResponse.ok || !groupsResponse.ok || !historyResponse.ok) throw new Error('API nicht erreichbar.');
    const state = await statusResponse.json();
    const data = await groupsResponse.json();
    const historyData = await historyResponse.json();
    const scan = state.lastScan;
    status.innerHTML = `<b>Letzter Scan:</b> ${scan?.finishedUtc ? esc(new Date(scan.finishedUtc).toLocaleString()) : 'Noch keiner'}
      · <b>Dateien:</b> ${scan?.filesScanned ?? 0} · <b>Duplikatgruppen:</b> ${state.groups ?? 0}
      ${scan?.status ? ' · <b>Status:</b> ' + esc(scan.status) : ''}`;
    history.innerHTML = historyData.length ? `<ol style="margin:8px 0;padding-left:22px">${historyData.map(item => `<li style="margin:6px 0">${esc(new Date(item.finishedUtc).toLocaleString())} · ${esc(item.filesScanned)} Dateien · ${esc(item.groupsFound)} Gruppen · ${esc(item.status)}</li>`).join('')}</ol>` : 'Noch keine erfolgreichen Scans gespeichert.';
    currentGroups = data;
    renderGroups();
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
  function renderFile(file) {
    const image = posterUrl(file.jellyfinItemId);
    const link = itemUrl(file.jellyfinItemId);
    const visual = currentView === 'cards';
    return `<article style="display:${visual ? 'flex' : 'block'};gap:12px;align-items:flex-start;border-top:1px solid rgba(127,127,127,.25);padding:12px 0;min-width:0">
      ${visual ? `<div style="width:104px;min-width:104px;aspect-ratio:2/3;background:rgba(127,127,127,.15);border-radius:6px;overflow:hidden;display:flex;align-items:center;justify-content:center">${image ? `<img src="${esc(image)}" alt="Poster" loading="lazy" style="width:100%;height:100%;object-fit:cover" onerror="this.style.display='none'">` : '<span style="font-size:12px;opacity:.7">Kein Poster</span>'}</div>` : ''}
      <div style="min-width:0;flex:1">
        <b>${esc(file.jellyfinName || file.fileName)}</b>${file.productionYear ? ` (${esc(file.productionYear)})` : ''}<br>
        <small>${esc(file.fileName)} · ${size(file.sizeBytes)} · ${esc(file.width || '–')} × ${esc(file.height || '–')} · ${esc(file.videoCodec || 'Codec unbekannt')} · ${file.audioTracks?.length || 0} Audiospuren · ${file.subtitleTracks?.length || 0} Untertitel</small><br>
        <small style="overflow-wrap:anywhere">${esc(file.fullPath)}</small>
        ${file.seriesName ? `<div><small>${esc(file.seriesName)} · Staffel ${esc(file.seasonNumber ?? '–')} · Episode ${esc(file.episodeNumber ?? '–')}</small></div>` : ''}
        ${file.audioTracks?.length ? `<div style="margin-top:5px"><small><b>Audio:</b> ${file.audioTracks.map(track => esc([track.language, track.codec, track.channelLayout || track.channels, track.title].filter(Boolean).join(' · '))).join(' | ')}</small></div>` : ''}
        ${link ? `<div style="margin-top:6px"><a href="${esc(link)}" target="_blank" rel="noopener">In Jellyfin öffnen</a></div>` : ''}
      </div>
    </article>`;
  }
  function filteredGroups() {
    const value = id => root.querySelector('#' + id).value;
    const minBytes = Math.max(0, Number(value('filterMinSize')) || 0) * 1024 ** 3;
    const maxInput = value('filterMaxSize');
    const maxBytes = maxInput === '' ? Infinity : Math.max(0, Number(maxInput)) * 1024 ** 3;
    const kind = value('filterKind'), resolution = value('filterResolution'), codec = value('filterCodec');
    const minScore = Number(value('filterScore')) || 0;
    return currentGroups.map(group => ({ ...group, files: group.files.filter(file => {
      const h = Number(file.height) || 0, c = String(file.videoCodec || '').toLowerCase();
      const mediaKind = String(file.mediaKind || '').toLowerCase();
      const isEpisode = mediaKind.includes('episode') || !!file.seriesName;
      const res = h >= 2000 ? 'uhd' : h >= 1000 ? 'fhd' : h >= 600 ? 'hd' : 'sd';
      const codecKind = c.includes('265') || c.includes('hevc') ? 'hevc' : c.includes('264') || c.includes('avc') ? 'h264' : c.includes('av1') ? 'av1' : 'other';
      return (kind === 'all' || (kind === 'episode' ? isEpisode : !isEpisode)) &&
        (resolution === 'all' || resolution === res) && (codec === 'all' || codec === codecKind) &&
        Number(file.sizeBytes || 0) >= minBytes && Number(file.sizeBytes || 0) <= maxBytes;
    }) })).filter(group => group.files.length >= 2 && Number(group.matchScorePercent || 0) >= minScore);
  }
  function renderGroups() {
    const visibleGroups = filteredGroups();
    groups.dataset.view = currentView;
    groups.style.gridTemplateColumns = currentView === 'cards' ? 'repeat(auto-fill,minmax(340px,1fr))' : '1fr';
    groups.innerHTML = visibleGroups.map(group => `
      <section class="card" style="padding:16px;border-radius:10px;background:var(--theme-card-bg,rgba(127,127,127,.12));min-width:0">
        <div style="display:flex;justify-content:space-between;gap:8px;align-items:start">
          <h3 style="margin:0 0 8px">${esc(group.displayTitle)}</h3><span>${esc(group.confidence)}</span>
        </div>
        <small>${esc(group.matchType)} · ${group.matchScorePercent ?? 0}% Trefferwert · ${group.files.length} Dateien · ${size(group.totalSizeBytes)}</small>
        <p>${esc(group.explanation)}</p>
        ${group.files.map(renderFile).join('')}
      </section>`).join('') || '<p>Keine Duplikatgruppen gefunden.</p>';
    if (!visibleGroups.length) groups.innerHTML = '<p>Keine Duplikatgruppen für diese Filter gefunden.</p>';
    root.querySelector('#viewCards').setAttribute('aria-pressed', String(currentView === 'cards'));
    root.querySelector('#viewTable').setAttribute('aria-pressed', String(currentView === 'table'));
  }

  async function runScan(endpoint, button) {
    status.textContent = 'Scan läuft. Je nach Bibliotheksgröße kann dies einige Zeit dauern …';
    button.disabled = true;
    try {
      const response = await api(endpoint, { method: 'POST' });
      if (!response.ok) throw new Error(await response.text());
      await load();
    } catch (error) { status.textContent = error.message || 'Scan fehlgeschlagen.'; }
    finally { button.disabled = false; }
  }
  filterIds.forEach(id => root.querySelector('#' + id).addEventListener('input', renderGroups));
  root.querySelector('#clearFilters').addEventListener('click', () => {
    root.querySelector('#filterKind').value = 'all'; root.querySelector('#filterResolution').value = 'all';
    root.querySelector('#filterCodec').value = 'all'; root.querySelector('#filterScore').value = '0';
    root.querySelector('#filterMinSize').value = '0'; root.querySelector('#filterMaxSize').value = ''; renderGroups();
  });
  root.querySelector('#viewCards').addEventListener('click', () => { currentView = 'cards'; renderGroups(); });
  root.querySelector('#viewTable').addEventListener('click', () => { currentView = 'table'; renderGroups(); });
  root.querySelector('#scan').addEventListener('click', event => runScan('Scan', event.currentTarget));
  root.querySelector('#scanLibrary').addEventListener('click', event => runScan('ScanLibrary', event.currentTarget));
  root.querySelector('#refresh').addEventListener('click', () => load().catch(error => status.textContent = error.message));
  root.querySelector('#export').addEventListener('click', async () => {
    try {
      const response = await api('ExportCsv');
      if (!response.ok) throw new Error(await response.text());
      const blob = await response.blob();
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a'); link.href = url; link.download = 'jellyfin-duplicate-report.csv';
      document.body.appendChild(link); link.click(); link.remove(); URL.revokeObjectURL(url);
    } catch (error) { status.textContent = error.message || 'Export fehlgeschlagen.'; }
  });
  root.querySelector('#exportExcel').addEventListener('click', async () => {
    try {
      const response = await api('ExportExcel');
      if (!response.ok) throw new Error(await response.text());
      const blob = await response.blob(); const url = URL.createObjectURL(blob);
      const link = document.createElement('a'); link.href = url; link.download = 'jellyfin-duplicate-report.xml';
      document.body.appendChild(link); link.click(); link.remove(); URL.revokeObjectURL(url);
    } catch (error) { status.textContent = error.message || 'Excel-Export fehlgeschlagen.'; }
  });
  let searchTimer;
  search.addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(() => load().catch(() => {}), 250); });
  root.querySelector('#save').addEventListener('click', async () => {
    const body = {
      scanPaths: root.querySelector('#paths').value.split(/\r?\n/).map(x => x.trim()).filter(Boolean),
      enableSha256: root.querySelector('#hash').checked,
      useFilenameMatching: root.querySelector('#filename').checked,
      useFileSizeAsHint: root.querySelector('#sizehint').checked,
      minimumNameSimilarityPercent: Math.max(70, Math.min(100, Number(root.querySelector('#similarity').value) || 90)),
      ffprobePath: root.querySelector('#ffprobe').value
    };
    try {
      const response = await api('Settings', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (!response.ok) throw new Error(await response.text());
      status.textContent = 'Einstellungen gespeichert.';
    } catch (error) { status.textContent = error.message || 'Speichern fehlgeschlagen.'; }
  });
  Promise.all([loadSettings(), load()]).catch(error => status.textContent = error.message);
}());
