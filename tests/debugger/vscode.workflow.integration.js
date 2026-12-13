'use strict';
// Physical test of the editor commands on one connected board: Load Project, then Debug Project
// up to a C# breakpoint. Runs inside the real VS Code Extension Host; see tooling/test-vscode-workflow.py.
const vscode=require('vscode');
const assert=require('assert');
const fs=require('fs');
const path=require('path');
async function until(predicate,label,timeout=60000) {
    const end=Date.now()+timeout;
    while(Date.now()<end){const value=await predicate();if(value)return value;await new Promise(r=>setTimeout(r,100));}
    throw new Error('Timeout: '+label);
}
async function run() {
    const o=JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_WORKFLOW_TEST_CONFIG,'utf8'));
    const messages=[];let session,terminated=false;const summary={result:'fail',hardwareValidated:false};
    const tracker=vscode.debug.registerDebugAdapterTrackerFactory('nilframework',{createDebugAdapterTracker(){return {onDidSendMessage(m){messages.push(m);}};}});
    const start=vscode.debug.onDidStartDebugSession(s=>{if(s.type==='nilframework')session=s;});
    const end=vscode.debug.onDidTerminateDebugSession(s=>{if(s.type==='nilframework')terminated=true;});
    try {
        const extension=vscode.extensions.getExtension('nilframework.nilframework-debug');assert(extension);const api=await extension.activate();
        summary.extension=extension.packageJSON.version;
        const failure=()=>api&&api.workflow&&api.workflow.lastError&&api.workflow.lastError();
        const receipt=()=>{
            const found=[];
            const walk=folder=>{for(const entry of fs.readdirSync(folder,{withFileTypes:true})){const full=path.join(folder,entry.name);if(entry.isDirectory())walk(full);else if(entry.name==='last-device-operation.json')found.push(full);}};
            if(fs.existsSync(o.outputDirectory))walk(o.outputDirectory);
            return found.map(file=>({file,time:fs.statSync(file).mtimeMs,data:JSON.parse(fs.readFileSync(file,'utf8'))})).sort((a,b)=>b.time-a.time)[0];
        };
        await vscode.commands.executeCommand('nilframework.selectDevice',o.device);

        // Load: build, then the device tool writes the image and leaves its receipt beside the build report.
        const before=Date.now();
        await vscode.commands.executeCommand('nilframework.loadProject');
        const loaded=receipt();
        assert(loaded&&loaded.time>=before-1000,'Load Project left no receipt: '+(failure()||'no error reported'));
        assert.strictEqual(loaded.data.result,'pass');assert.strictEqual(loaded.data.action,'flash');assert.strictEqual(loaded.data.flashed,true);
        summary.load={receipt:loaded.file,writeReadbackVerified:loaded.data.writeReadbackVerified,runningBuildVerified:loaded.data.runningBuildVerified,device:loaded.data.device&&loaded.data.device.id};

        // Debug: a breakpoint in the project's own C# source must be reached.
        const lines=fs.readFileSync(o.source,'utf8').split(/\r?\n/);const line=lines.findIndex(x=>x.includes(o.breakpointText))+1;assert(line>0,'breakpoint text not found');
        vscode.debug.addBreakpoints([new vscode.SourceBreakpoint(new vscode.Location(vscode.Uri.file(o.source),new vscode.Position(line-1,0)))]);
        await vscode.commands.executeCommand('nilframework.debugProject');
        if(!session)summary.serverText=api&&api.workflow&&api.workflow.serverText&&api.workflow.serverText();
        assert(session,'Debug Project started no session: '+(failure()||'no error reported'));
        const stops=()=>messages.filter(m=>m.event==='stopped').length;
        await until(()=>stops(),'first stop',90000);
        // The thread that stopped: 1 on bare-metal targets, an RTOS task number on ESP32.
        const thread=async()=>{const last=messages.filter(m=>m.event==='stopped').at(-1);const known=(await session.customRequest('threads')).threads.map(t=>t.id);const stopped=last.body&&last.body.threadId;return known.includes(stopped)?stopped:known[0];};
        let frames=(await session.customRequest('stackTrace',{threadId:await thread()})).stackFrames;
        summary.firstStop={frame:frames[0].name,line:frames[0].line};
        // A session may stop at the entry of Main first; the breakpoint is the next stop.
        if(frames[0].line!==line){
            const count=stops();await session.customRequest('continue',{threadId:await thread()});
            await until(()=>stops()>count,'C# breakpoint',90000);
            frames=(await session.customRequest('stackTrace',{threadId:await thread()})).stackFrames;
        }
        assert.strictEqual(frames[0].line,line);assert(frames[0].source&&path.basename(frames[0].source.path)===path.basename(o.source));
        const scopes=(await session.customRequest('scopes',{frameId:frames[0].id})).scopes;
        const variables=(await session.customRequest('variables',{variablesReference:scopes[0].variablesReference})).variables;
        summary.debug={frame:frames[0].name,line,locals:variables.map(v=>v.name)};
        summary.debug.values={};summary.debug.fields={};
        for(const [name,value] of Object.entries(o.expectedLocals||{})){
            const local=variables.find(v=>v.name===name);assert(local,'Missing local '+name);
            assert.strictEqual(local.value,value);summary.debug.values[name]=local.value;
        }
        for(const [name,value] of Object.entries(o.expectedFields||{})){
            const [owner,field]=name.split('.'),local=variables.find(v=>v.name===owner);
            assert(local&&local.variablesReference,'Managed local is not expandable: '+owner);
            const fields=(await session.customRequest('variables',{variablesReference:local.variablesReference})).variables;
            const found=fields.find(v=>v.name===field);assert(found,'Missing field '+name);
            assert.strictEqual(found.value,value);summary.debug.fields[name]=found.value;
        }
        summary.debug.steps=[];
        for(let index=0;index<(o.sourceSteps||0);index++){
            const previous=frames[0],count=stops();
            await session.customRequest('next',{threadId:await thread()});
            await until(()=>stops()>count,'C# step over',90000);
            frames=(await session.customRequest('stackTrace',{threadId:await thread()})).stackFrames;
            const current=frames[0];
            assert(current&&current.source&&current.source.path.endsWith('.cs'),'Step did not stop in C# source');
            assert(current.line>0);
            assert(current.line!==previous.line||current.name!==previous.name||current.source.path!==previous.source.path,'Step did not change source location');
            summary.debug.steps.push({frame:current.name,line:current.line});
        }
        await vscode.debug.stopDebugging(session);await until(()=>terminated,'session end');
        summary.result='pass';summary.hardwareValidated=true;
    } catch(error) {
        summary.error=String(error&&error.stack||error);
    } finally {
        tracker.dispose();start.dispose();end.dispose();
        fs.writeFileSync(o.report,JSON.stringify(summary,null,2)+'\n');
    }
    if(summary.result!=='pass')throw new Error(summary.error);
}
module.exports={run};
