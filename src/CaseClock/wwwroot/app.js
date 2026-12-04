'use strict';

const state = { cases: [], filter: 'all', current: null, details: null, loadingFor: 0 };
const el = id => document.getElementById(id);
const labels = { all: 'All', open: 'Open', investigating: 'Investigating', waiting: 'Waiting', resolved: 'Resolved' };
const clockLabels = { running: 'Active', paused: 'Paused', stopped: 'Stopped', overdue: 'Overdue' };
const severityLabels = { high: 'High', normal: 'Normal', low: 'Low' };
const fmtDate = new Intl.DateTimeFormat('en', { month:'short', day:'numeric', hour:'numeric', minute:'2-digit', timeZone:'America/New_York', timeZoneName:'short' });
const esc = x => String(x ?? '').replace(/[&<>"']/g, char => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[char]));
const tag = (name, labelsByName) => {
    const label = labelsByName[name];
    return label ? `<span class="tag ${esc(name)}">${esc(label)}</span>` : '';
};
function duration(min) {
    const n = Math.floor(Math.abs(min) + 1e-6);
    if (!n && Math.abs(min) > 0) return '<1m';
    return (n >= 60 ? `${Math.floor(n/60)}h ` : '') + `${n%60}m`;
}
async function req(path, options) {
    const response = await fetch(path, { headers:{'Content-Type':'application/json'}, ...options });
    if (!response.ok) {
        let description;
        try { description = (await response.json()).detail; } catch { /* No structured error. */ }
        const err = new Error(description || `Request failed (${response.status}).`);
        err.status = response.status;
        throw err;
    }
    return response.json();
}
function announce(message, error = false) {
    el('notice').classList.toggle('error', error);
    el('notice').textContent = message;
}
function stats() {
    el('active').textContent = state.cases.filter(c => c.status !== 'resolved').length;
    el('paused').textContent = state.cases.filter(c => c.clockState === 'paused').length;
    el('breached').textContent = state.cases.filter(c => c.status !== 'resolved' && c.wasBreached).length;
    el('resolved').textContent = state.cases.filter(c => c.status === 'resolved').length;
}
function renderFilters() {
    el('filters').innerHTML = Object.entries(labels).map(([key,label]) => `<button type="button" data-filter="${key}" aria-pressed="${key===state.filter}">${label}</button>`).join('');
}
function renderRows() {
    const q = el('search').value.trim().toLowerCase();
    const matches = state.cases.filter(c => (state.filter === 'all' || c.status === state.filter) &&
        [c.reference,c.subject,c.queue].some(x=>x.toLowerCase().includes(q)));
    el('cases').innerHTML = matches.length ? matches.map(c => `<button type="button" class="case-row" data-case="${c.id}" aria-current="${c.id===state.current}">
        <span class="row-top"><span class="ref">${esc(c.reference)}</span>${tag(c.severity,severityLabels)}</span>
        <strong>${esc(c.subject)}</strong><span class="row-bottom"><span>${esc(c.queue)}</span>${tag(c.status,labels)}</span>
    </button>`).join('') : '<p class="empty">No cases match these filters.</p>';
    el('cases').setAttribute('aria-busy','false');
}
function renderDetails(c) {
    const consumed = Math.max(0, Math.min(100, 100*c.consumedMinutes/c.budgetMinutes));
    const remaining = c.remainingMinutes <= 0 ? (c.remainingMinutes < 0 ? `${duration(c.remainingMinutes)} overdue` : 'SLA limit reached') : `${duration(c.remainingMinutes)} left`;
    const descriptions = { running:'Counts only during business hours.', paused:'Time does not count while waiting.', stopped:'Resolved cases no longer accrue time.', overdue:'The assigned business-hours budget has been used.' };
    const options = c.next.map(n => `<option value="${esc(n)}">${esc(labels[n])}</option>`).join('');
    const timeline = c.history.slice().reverse().map(e=>{
        const timestamp = fmtDate.format(new Date(e.atUtc));
        const heading = e.from ? `${labels[e.from]} → ${labels[e.to]}` : 'Opened';
        return `<li><div class="event-heading"><b>${esc(heading)}</b><time datetime="${esc(e.atUtc)}">${esc(timestamp)}</time></div><p>${esc(e.note)}</p></li>`;
    }).join('');
    el('detail').innerHTML = `<div class="detail-header">
        <div><p class="eyebrow">${esc(c.reference)} / ${esc(c.queue.toUpperCase())}</p><h2 class="detail-title" id="case-heading" tabindex="-1">${esc(c.subject)}</h2></div>${tag(c.status,labels)}
        </div>
        <p class="detail-summary">${esc(c.summary)}</p>
        <div class="clock ${esc(c.clockState)}"><div class="clock-top"><span class="clock-title">SLA / BUSINESS TIME</span><span class="clock-chip">${esc(clockLabels[c.clockState])}</span></div>
        <b>${esc(remaining)}</b><p class="clock-info">${esc(duration(c.consumedMinutes))} used of ${esc(duration(c.budgetMinutes))} · ${esc(descriptions[c.clockState])}</p>
        <div class="clock-rail" aria-hidden="true"><span style="width:${Number.isFinite(consumed) ? consumed : 0}%"></span></div></div>
        <div class="workflow"><h3>Record next action</h3>${options ? `<form id="move" autocomplete="off">
        <div class="status-cell"><label for="next">Next status</label><select id="next" name="status">${options}</select></div>
        <div class="note-cell"><label for="audit">Audit note</label><input id="audit" maxlength="240" name="note" required placeholder="Explain the decision…"></div>
        <button class="action" type="submit">Save action</button></form>` : '<p>This case is closed. Its audit history remains available.</p>'}</div>
        <div class="history"><h3>Audit timeline <span class="ref">/ ${c.history.length} EVENTS</span></h3><ol class="timeline">${timeline}</ol></div>`;
    el('detail').setAttribute('aria-busy','false');
}
async function select(id, focus = false) {
    const token = ++state.loadingFor;
    state.current = id;
    state.details = null;
    el('detail').setAttribute('aria-busy','true');
    el('detail').innerHTML = '<p class="empty">Loading case details…</p>';
    document.querySelectorAll('button[data-case]').forEach(b=>b.setAttribute('aria-current',String(Number(b.dataset.case)===id)));
    try {
        const details = await req(`/api/cases/${id}`);
        if (token !== state.loadingFor) return;
        state.details = details;
        renderDetails(details);
        if (focus) el('case-heading').focus({preventScroll:innerWidth>730});
    } catch (error) {
        if (token !== state.loadingFor) return;
        el('detail').innerHTML = '<p class="empty">Could not load case details.</p>';
        el('detail').setAttribute('aria-busy','false');
        announce(error.message, true);
    }
}
async function load() {
    try {
        const payload = await req('/api/cases');
        state.cases = payload.cases;
        stats();
        renderRows();
        if (state.current === null && state.cases.length) await select(state.cases[0].id);
    } catch (error) {
        announce(error.message, true);
        el('cases').innerHTML = '<p class="empty">Could not load cases. Try refreshing.</p>';
        el('detail').innerHTML = '';
        el('cases').setAttribute('aria-busy','false');
        el('detail').setAttribute('aria-busy','false');
    }
}
el('search').addEventListener('input',renderRows);
el('filters').addEventListener('click',event=>{
    const button = event.target.closest('button[data-filter]');
    if (!button) return;
    state.filter = button.dataset.filter;
    document.querySelectorAll('[data-filter]').forEach(b=>b.setAttribute('aria-pressed',String(b===button)));
    renderRows();
});
el('cases').addEventListener('click',event=>{
    const button = event.target.closest('button[data-case]');
    if (button) { announce(''); void select(Number(button.dataset.case),innerWidth<=730); }
});
el('detail').addEventListener('submit', async event=>{
    if (event.target.id !== 'move' || !state.details) return;
    event.preventDefault();
    const button = event.target.querySelector('button');
    if (button.disabled) return;
    const current = state.details;
    const { status, note } = Object.fromEntries(new FormData(event.target));
    if (!String(note).trim()) { announce('Add an audit note before saving.',true); el('audit').focus(); return; }
    button.disabled = true;
    try {
        const updated = await req(`/api/cases/${current.id}/transitions`, {
            method:'POST',body:JSON.stringify({expectedVersion:current.version,status,note})
        });
        if (state.current === current.id) { state.details = updated; renderDetails(updated); el('case-heading').focus({preventScroll:true}); }
        await load();
        announce(`${updated.reference} updated to ${labels[updated.status]}. The action was added to the audit timeline.`);
    } catch(error) {
        if (error.status === 409) {
            await load();
            if (state.current === current.id) await select(current.id);
        }
        announce(error.message,true);
    } finally { button.disabled=false; }
});
renderFilters();
void load();
