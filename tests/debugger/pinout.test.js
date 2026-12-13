'use strict';
const assert=require('assert'),pinout=require('../../editors/vscode/pinout');
const report={result:'pass',hardwareAccessed:false,board:'NUCLEO <script>bad</script>',version:'1.1.0',revision:'default',boardRevision:'MB1367',orientation:'USB at top',profileSha256:'abc',sources:[{title:'ST <source>',url:'https://www.st.com/" onclick="bad'}],headers:[{id:'CN7',description:'Left',reverse:false,columns:2,pins:[{number:32,label:'PA4',signal:'PA4',logicalPins:[4],roles:['GPIO'],kind:'mcu',reserved:[],aliases:['A2 (CN8-3)'],notes:['<img src=x onerror=bad>']}]}]};
const html=pinout.html(report);assert(html.includes('CN7-32'));assert(html.includes('C# GPIO 4'));assert(html.includes('A2 (CN8-3)'));
assert(!html.includes('<script>bad'));assert(!html.includes('<img src=x'));assert(!html.includes('href="https://www.st.com/" onclick='));assert(html.includes("default-src 'none'"));assert(html.includes('data-search='));assert(html.includes('project lock was not changed'));
assert.throws(()=>pinout.html({...report,hardwareAccessed:true}));
let options,panel={webview:{}};const context={subscriptions:[]};pinout.show({ViewColumn:{Beside:2},window:{createWebviewPanel:(...args)=>{options=args;return panel;}}},context,report);assert.deepStrictEqual(options[3].localResourceRoots,[]);assert(context.subscriptions.includes(panel));
console.log('PASS pinout rendering, filtering contract, escaping, CSP and read-only panel');
