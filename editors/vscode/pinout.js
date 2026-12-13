'use strict';
const crypto=require('crypto');
const escape=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
function html(report){
    if(report.result!=='pass'||report.hardwareAccessed!==false||!Array.isArray(report.headers))throw new Error('Invalid read-only pinout report.');
    const nonce=crypto.randomBytes(18).toString('base64');
    const cell=(h,p)=>`<td class="${p.reserved.length?'reserved':p.kind}"><strong>${escape(h.id)}-${p.number} · ${escape(p.label)}</strong><br>${escape(p.signal)}${p.logicalPins.length?' · C# GPIO '+escape(p.logicalPins.join(' / ')):''}<br><span>${escape(p.roles.join(', ')||'No route selected in this build profile')}</span>${p.aliases?.length?'<br>'+escape(p.aliases.join(', ')):''}${p.notes.length?'<br><small>'+escape(p.notes.join(' '))+'</small>':''}</td>`;
    const versionNote=report.mapProfileVersion&&report.mapProfileVersion!==report.version?`<p>Connector metadata: profile ${escape(report.mapProfileVersion)} with identical hardware routes. The build remains pinned to ${escape(report.version)}.</p>`:'';
    const tables=report.headers.map(h=>{
        let pins=[...h.pins];if(h.reverse)pins.reverse();let rows='';
        for(let i=0;i<pins.length;i+=h.columns){const group=pins.slice(i,i+h.columns);rows+=`<tr data-search="${escape(h.id+' '+JSON.stringify(group).toLowerCase())}">${group.map(p=>cell(h,p)).join('')}</tr>`;}
        return `<section><h2>${escape(h.id)} — ${escape(h.description)}</h2><table>${rows}</table></section>`;
    }).join('');
    return `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'nonce-${nonce}'; script-src 'nonce-${nonce}';"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Board pinout</title><style nonce="${nonce}">body{font-family:var(--vscode-font-family);padding:16px;color:var(--vscode-foreground);background:var(--vscode-editor-background)}input{width:95%;padding:8px;color:var(--vscode-input-foreground);background:var(--vscode-input-background);border:1px solid var(--vscode-input-border)}table{width:100%;border-collapse:collapse;table-layout:fixed}td{padding:10px;border:1px solid var(--vscode-panel-border);vertical-align:top;overflow-wrap:anywhere}.reserved{border-left:4px solid var(--vscode-editorWarning-foreground)}.ground{border-left:4px solid var(--vscode-charts-green)}.power{border-left:4px solid var(--vscode-charts-red)}small,span{opacity:.85}section{margin-bottom:24px}code{overflow-wrap:anywhere}</style></head><body><h1>${escape(report.board)} pinout</h1><p>Profile ${escape(report.version)} / ${escape(report.revision)} · ${escape(report.boardRevision)}</p><p>${escape(report.orientation)}</p><p>Configured build routes are shown, not every possible alternate function. Slash-separated signals require solder-bridge verification. Reserved pins are highlighted. No device was accessed and the project lock was not changed.</p><input id="filter" aria-label="Filter contacts" placeholder="Find PA4, CN7, A2, GND, SPI…"><p>Profile identity: <code>${escape(report.profileSha256)}</code></p>${versionNote}${tables}<p>Sources: ${report.sources.map(s=>`<a href="${escape(s.url)}">${escape(s.title)}</a>`).join(', ')}</p><script nonce="${nonce}">document.getElementById('filter').addEventListener('input',function(){const q=this.value.trim().toLowerCase();for(const row of document.querySelectorAll('tr[data-search]'))row.hidden=!row.dataset.search.toLowerCase().includes(q);});</script></body></html>`;
}
function show(vscode,context,report){
    const panel=vscode.window.createWebviewPanel('nilframework.pinout',report.board+' pinout',vscode.ViewColumn?.Beside||2,{enableScripts:true,localResourceRoots:[]});
    panel.webview.html=html(report);context.subscriptions.push(panel);return panel;
}
module.exports={html,show};
