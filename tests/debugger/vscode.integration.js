'use strict';
const vscode = require('vscode');
const assert = require('assert');
const fs = require('fs');
const path = require('path');

async function until(predicate, description, timeout=30000) {
    const deadline = Date.now()+timeout;
    while (Date.now()<deadline) { const value=predicate(); if(value) return value; await new Promise(r=>setTimeout(r,20)); }
    throw new Error('Timed out: '+description);
}
async function run() {
    const options=JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_VSCODE_TEST_CONFIG,'utf8'));
    const messages=[];
    const tracker=vscode.debug.registerDebugAdapterTrackerFactory('nilframework', {createDebugAdapterTracker(){return {onDidSendMessage(message){messages.push(message);}};}});
    let session; let terminated=false;
    const start=vscode.debug.onDidStartDebugSession(value=>{if(value.type==='nilframework') session=value;});
    const end=vscode.debug.onDidTerminateDebugSession(value=>{if(value.type==='nilframework') terminated=true;});
    const source=vscode.Uri.file(options.source);
    const bp=new vscode.SourceBreakpoint(new vscode.Location(source,new vscode.Position(6,0)));
    vscode.debug.addBreakpoints([bp]);
    try {
        const extension=vscode.extensions.getExtension('nilframework.nilframework-debug'); assert(extension,'Packaged/development extension registered'); await extension.activate();
        assert(await vscode.debug.startDebugging(undefined,{type:'nilframework',request:'launch',name:'NilFramework integration model',program:options.program,debugMap:options.debugMap,pythonPath:options.pythonPath,gdbPath:options.gdbPath,llvmBin:options.llvmBin,model:true,stopOnEntry:false,miLog:options.miLog}));
        await until(()=>session,'session started');
        await until(()=>messages.find(x=>x.event==='stopped' && x.body.reason==='breakpoint'),'C# source breakpoint');
        const stack=await session.customRequest('stackTrace',{threadId:1}); assert(stack.stackFrames[0].name.includes('Entry')); assert.strictEqual(stack.stackFrames[0].line,7);
        const scopes=await session.customRequest('scopes',{frameId:stack.stackFrames[0].id});
        const vars=await session.customRequest('variables',{variablesReference:scopes.scopes[0].variablesReference});
        assert.strictEqual(vars.variables.find(x=>x.name==='sum').value,'12');
        const before=messages.filter(x=>x.event==='stopped').length;
        await session.customRequest('stepIn',{threadId:1});
        await until(()=>messages.filter(x=>x.event==='stopped').length>before,'step in');
        const frames=await session.customRequest('stackTrace',{threadId:1}); assert(frames.stackFrames[0].name.includes('Twice'));
        await vscode.debug.stopDebugging(session); await until(()=>terminated,'session terminated');
        vscode.debug.removeBreakpoints([bp]); messages.length=0; session=undefined; terminated=false;
        const lines=fs.readFileSync(options.managedSource,'utf8').split(/\r?\n/);
        const managedBp=new vscode.SourceBreakpoint(new vscode.Location(vscode.Uri.file(options.managedSource),new vscode.Position(lines.findIndex(x=>x.includes('BREAK_MANAGED')),0)));
        vscode.debug.addBreakpoints([managedBp]);
        const managed={type:'nilframework',request:'launch',name:'NilFramework managed views',pythonPath:options.pythonPath,gdbPath:options.gdbPath,llvmBin:options.llvmBin,model:true,entry:'debug_start',modelArguments:[],stopOnEntry:false};
        try {
            assert(await vscode.debug.startDebugging(undefined,{...managed,program:options.managedProgram}));
            await until(()=>session,'managed session'); await until(()=>messages.find(x=>x.event==='stopped' && x.body.reason==='breakpoint'),'managed breakpoint');
            const stack=await session.customRequest('stackTrace',{threadId:1});
            const scopes=await session.customRequest('scopes',{frameId:stack.stackFrames[0].id}); assert(scopes.scopes.some(x=>x.name.includes('Statics')));
            const rows=await session.customRequest('variables',{variablesReference:scopes.scopes[0].variablesReference});
            assert.strictEqual(rows.variables.find(x=>x.name==='alias').value,'ref 15');
            assert(rows.variables.find(x=>x.name==='boxedWide').variablesReference>0);
            await vscode.debug.stopDebugging(session); await until(()=>terminated,'managed terminated');
        } finally { vscode.debug.removeBreakpoints([managedBp]); }
        messages.length=0; session=undefined; terminated=false;
        assert(await vscode.debug.startDebugging(undefined,{...managed,program:options.exceptionProgram,stopOnEntry:true,name:'NilFramework exceptions'}));
        await until(()=>session,'exception session'); await until(()=>messages.find(x=>x.event==='stopped' && x.body.reason==='entry'),'entry stop');
        await session.customRequest('setExceptionBreakpoints',{filters:['all','uncaught']}); await session.customRequest('continue',{threadId:1});
        await until(()=>messages.find(x=>x.event==='stopped' && x.body.reason==='exception'),'exception stop');
        const info=await session.customRequest('exceptionInfo',{threadId:1}); assert.strictEqual(info.exceptionId,'System.InvalidOperationException');
        await vscode.debug.stopDebugging(session); await until(()=>terminated,'exception session terminated');
        fs.writeFileSync(options.report,JSON.stringify({result:'pass',vscodeVersion:vscode.version,extensionId:extension.id,hardwareValidated:false,checks:['extension activation','configuration provider','adapter executable factory','real GDB/RSP model','source breakpoint','managed method names','locals','step in','disconnect','statics scope','byref and boxing views','first-chance exception and exceptionInfo']},null,2));
    } finally {
        if(session && !terminated) await vscode.debug.stopDebugging(session);
        vscode.debug.removeBreakpoints([bp]); start.dispose(); end.dispose(); tracker.dispose();
        fs.writeFileSync(options.transcript,JSON.stringify(messages,null,2));
    }
}
module.exports={run};
