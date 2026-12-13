'use strict';
const vscode=require('vscode');
const assert=require('assert');
const fs=require('fs');
async function until(predicate,label,timeout=45000) {
    const end=Date.now()+timeout;
    while(Date.now()<end){const value=predicate();if(value)return value;await new Promise(r=>setTimeout(r,20));}
    throw new Error('Timeout: '+label);
}
async function run() {
    const o=JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_USB_TEST_CONFIG,'utf8'));
    assert(o.usbPort && o.program && o.report);
    const messages=[];let session,terminated=false;
    const tracker=vscode.debug.registerDebugAdapterTrackerFactory('nilframework',{createDebugAdapterTracker(){return {onDidSendMessage(m){messages.push(m);}};}});
    const start=vscode.debug.onDidStartDebugSession(s=>{if(s.type==='nilframework')session=s;});
    const end=vscode.debug.onDidTerminateDebugSession(s=>{if(s.type==='nilframework')terminated=true;});
    const lines=fs.readFileSync(o.source,'utf8').split(/\r?\n/);
    const callLine=lines.findIndex(x=>x.includes('if(Add('))+1;
    const endLine=lines.findIndex(x=>x.includes('return checks;'))+1;
    const totalLine=lines.findIndex(x=>x.includes('return total;'))+1;
    const document=await vscode.workspace.openTextDocument(o.source);
    assert.strictEqual(document.languageId,'csharp');
    const editor=await vscode.window.showTextDocument(document);
    const bps=[];
    for(const n of [callLine,endLine]) {
        editor.selection=new vscode.Selection(n-1,0,n-1,0);
        await vscode.commands.executeCommand('editor.debug.action.toggleBreakpoint');
        const bp=vscode.debug.breakpoints.find(b=>b instanceof vscode.SourceBreakpoint && b.location.uri.toString()===document.uri.toString() && b.location.range.start.line===n-1);
        assert(bp,'Editor/F9 must create the C# source breakpoint');bps.push(bp);
    }
    const stops=()=>messages.filter(m=>m.event==='stopped');
    async function resume(command) {
        const count=stops().length;await session.customRequest(command,{threadId:1});
        await until(()=>stops().length>count,command+' stop');
        return (await session.customRequest('stackTrace',{threadId:1})).stackFrames;
    }
    async function locals(frame) {
        const scopes=(await session.customRequest('scopes',{frameId:frame.id})).scopes;
        return (await session.customRequest('variables',{variablesReference:scopes[0].variablesReference})).variables;
    }
    let summary={};
    try {
        const extension=vscode.extensions.getExtension('nilframework.nilframework-debug');assert(extension);await extension.activate();
        // Omit model so the configuration provider must select USB correctly.
        assert(await vscode.debug.startDebugging(undefined,{type:'nilframework',request:'launch',name:'NilFramework REAL USB',program:o.program,usbPort:o.usbPort,pythonPath:o.pythonPath,gdbPath:o.gdbPath,llvmBin:o.llvmBin,stopOnEntry:false,miLog:o.miLog,...(o.preLaunchTask?{preLaunchTask:o.preLaunchTask}:{})}));
        await until(()=>session,'session');await until(()=>stops().length,'C# breakpoint');
        let frames=(await session.customRequest('stackTrace',{threadId:1})).stackFrames;
        assert(frames[0].name.endsWith('.Main'));assert.strictEqual(frames[0].line,callLine);
        let vars=await locals(frames[0]);const numbers=vars.find(v=>v.name==='numbers');assert(numbers.variablesReference>0);
        const elements=(await session.customRequest('variables',{variablesReference:numbers.variablesReference})).variables;
        assert.deepStrictEqual(elements.map(v=>v.value),['7','5','12']);
        frames=await resume('stepIn');assert(frames[0].name.endsWith('.Add'));
        for(let i=0;i<4 && frames[0].line!==totalLine;i++)frames=await resume('next');
        assert.strictEqual(frames[0].line,totalLine);vars=await locals(frames[0]);
        assert.strictEqual(vars.find(v=>v.name==='left').value,'7');assert.strictEqual(vars.find(v=>v.name==='right').value,'5');assert.strictEqual(vars.find(v=>v.name==='total').value,'12');
        assert.strictEqual((await session.customRequest('evaluate',{frameId:frames[0].id,expression:'left + right'})).result,'12');
        frames=await resume('stepOut');assert(frames[0].name.endsWith('.Main'));
        frames=await resume('next');assert.strictEqual(frames[0].line,callLine+1);
        frames=await resume('continue');assert.strictEqual(frames[0].line,endLine);vars=await locals(frames[0]);
        const byName=Object.fromEntries(vars.map(v=>[v.name,v]));
        assert.strictEqual(byName.checks.value,'255');assert.strictEqual(byName.alias.value,'ref 9');assert.strictEqual(byName.voltage.value,'1.25');assert.strictEqual(byName.wide.value,'18446744073709551610');assert(byName.text.value.includes('NilFramework'));
        const point=(await session.customRequest('variables',{variablesReference:byName.point.variablesReference})).variables;
        assert.strictEqual(point.find(v=>v.name==='X').value,'7');assert.strictEqual(point.find(v=>v.name==='Y').value,'1234567890123');
        assert(byName.node.variablesReference>0);const node=(await session.customRequest('variables',{variablesReference:byName.node.variablesReference})).variables;
        assert.strictEqual(node.find(v=>v.name==='Value').value,'13');assert(node.find(v=>v.name==='Next').variablesReference>0);
        assert(byName.boxed.variablesReference>0);assert((await session.customRequest('variables',{variablesReference:byName.boxed.variablesReference})).variables.length);
        await assert.rejects(session.customRequest('readMemory',{memoryReference:'0x40000000',count:4}));
        await session.customRequest('setBreakpoints',{source:{path:o.source},breakpoints:[]});
        const count=stops().length;await session.customRequest('continue',{threadId:1});
        await until(()=>messages.some(m=>m.event==='output' && (m.body.output||'').includes('checks=255/255')),'RSP O console output');
        await session.customRequest('pause',{threadId:1});await until(()=>stops().length>count,'USB pause');
        summary={result:'pass',hardwareValidated:true,transport:'USB CDC, no SWD probe',vscodeVersion:vscode.version,extensionVersion:extension.packageJSON.version,usbPort:o.usbPort,preLaunchTask:o.preLaunchTask||null,callLine,endLine,checks:255,values:{left:7,right:5,total:12,numbers:[7,5,12],alias:9,pointX:7,pointY:'1234567890123',nodeValue:13,voltage:1.25,wide:'18446744073709551610',text:'NilFramework'},features:['target Flash matches ELF','C# source breakpoints','stepIn','next','stepOut','pause','locals/watch','arrays','strings','struct/byref','boxed struct','object/cycle','RSP O application console','MMIO read rejected']};
        await vscode.debug.stopDebugging(session);await until(()=>terminated,'disconnect');
        fs.writeFileSync(o.report,JSON.stringify(summary,null,2));
    } finally {
        if(session&&!terminated)await vscode.debug.stopDebugging(session);
        vscode.debug.removeBreakpoints(bps);start.dispose();end.dispose();tracker.dispose();
        fs.writeFileSync(o.transcript,JSON.stringify(messages,null,2));
    }
}
module.exports={run};
