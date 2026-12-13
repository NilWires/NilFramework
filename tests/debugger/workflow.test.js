'use strict';
const assert=require('assert'),fs=require('fs'),path=require('path'),os=require('os'),crypto=require('crypto');
const childProcess=require('child_process'),originalExecFile=childProcess.execFile;
let registryUnavailable=false,registryUrl;
childProcess.execFile=(file,args,options,callback)=>{
    if(file==='git'&&args[0]==='ls-remote'){
        queueMicrotask(()=>registryUnavailable?callback(new Error('Offline fixture')):callback(null,{stdout:'a'.repeat(40)+'\tHEAD\n',stderr:''}));
        return;
    }
    return originalExecFile(file,args,options,callback);
};
const workflow=require('../../editors/vscode/workflow'),processes=require('../../editors/vscode/process');
const root=path.join(process.env.RUNNER_TEMP||os.tmpdir(),'nilframework-ui-contract',crypto.randomBytes(8).toString('hex'));fs.mkdirSync(root,{recursive:true});fs.writeFileSync(path.join(root,'nilframework.project.json'),'{"project":"App.csproj"}');
const oldCache=process.env.LOCALAPPDATA;process.env.LOCALAPPDATA=root;
const commands={},trace=[],state=new Map();let pickCount=0,failBuild=false,detected=true,terminate,debugConfig,buildTarget,configuredProject;
const device={id:'stlink-swd:AABBCCDD',serial:'AABBCCDD',transport:'stlink-swd',boardId:'nucleo-g491re',ports:['COM7'],match:'candidate'};
let detectedDevice=device;
const originalRun=processes.run;
processes.run=async(exe,args)=>{
    const action=args[1];trace.push({action,args});
    if(action==='build'&&failBuild)throw {code:1,stderr:JSON.stringify({message:'Build failed for test'})};
    let result={result:'pass'};
    if(action==='registry-fetch')result={catalog:path.join(root,'catalog'),registry:{url:registryUrl,commit:'a'.repeat(40)}};
    if(action==='detect')result.devices=detected?[].concat(detectedDevice):[];
    if(action==='profiles')result.profiles=['1.0.0','1.1.0','1.0.0'].map(version=>({id:'nucleo-g491re',chip:'G491RE',version,revision:'default'}));
    if(action==='pinout')result={result:'pass',hardwareAccessed:false,board:'nucleo-g491re',version:'1.1.0',revision:'default',boardRevision:'MB1367',profileSha256:'abc',orientation:'USB at top',sources:[],headers:[]};
    if(action==='debug-plan')result={result:'pass',commands:[[process.execPath,'-e','console.log("Listening on port 12345 for gdb connections");setInterval(()=>{},1000)']],debugConfiguration:{type:'nilframework',target:'127.0.0.1:12345',program:'model-contract.elf'}};
    return {stdout:JSON.stringify(result)};
};
const disposables=[];const vscode={
    workspace:{isTrusted:false,workspaceFolders:[{uri:{fsPath:root}}]},Uri:{file:p=>({fsPath:p})},
    window:{showErrorMessage:m=>{state.set('error',m);},showInformationMessage(message){state.set('information',message);},async showQuickPick(items){pickCount++;state.set('lastPicks',items);return items[0];},async showInputBox(){return 'NewApp';},async showOpenDialog(){return [{fsPath:root}];}},
    commands:{registerCommand(name,fn){commands[name]=fn;return{dispose(){}};},async executeCommand(...a){state.set('executed',a);}},
    debug:{async startDebugging(_,config){debugConfig=config;return true;},onDidTerminateDebugSession(fn){terminate=fn;return{dispose(){}};}}
};
vscode.window.createWebviewPanel=()=>({webview:{set html(value){state.set('pinoutHtml',value);}},dispose(){}});
const context={extensionPath:path.resolve(__dirname,'../../editors/vscode'),subscriptions:disposables,workspaceState:{get:k=>state.get(k),async update(k,v){state.set(k,v);}},globalState:{get:k=>state.get('global:'+k),async update(k,v){state.set('global:'+k,v);}}};
const service=workflow.activate(context,vscode,()=>({get:key=>key==='pythonPath'?process.execPath:key==='buildTarget'?buildTarget:key==='project'?configuredProject:key==='catalogUrl'?registryUrl:undefined}));
(async()=>{
    try{
        await commands['nilframework.loadProject']();assert.strictEqual(trace.length,0);assert(state.get('error').includes('Trust'));
        vscode.workspace.isTrusted=true;await commands['nilframework.loadProject']();assert.strictEqual(pickCount,0,'One matching device should not prompt');assert(trace.some(x=>x.action==='flash'&&x.args.includes('--execute')));assert.strictEqual(state.get('nilframework.deviceId'),device.id);
        const beforePinout=trace.length;await commands['nilframework.showPinout']();assert.deepStrictEqual(trace.slice(beforePinout).map(x=>x.action),['pinout']);assert(trace.at(-1).args.includes('--project'));assert(state.get('pinoutHtml').includes('nucleo-g491re pinout'));
        failBuild=true;const writes=trace.filter(x=>x.action==='flash').length;await commands['nilframework.loadProject']();assert.strictEqual(trace.filter(x=>x.action==='flash').length,writes);assert(state.get('error').includes('Build failed'));
        failBuild=false;await commands['nilframework.debugProject']();assert(debugConfig.__nilframeworkDeviceSession);assert.strictEqual(debugConfig.pythonPath,process.execPath);
        terminate({configuration:{__nilframeworkDeviceSession:'other-session'}});await commands['nilframework.loadProject']();assert(state.get('error').includes('Stop the current'));
        terminate({configuration:debugConfig});await commands['nilframework.loadProject']();
        buildTarget='model';await service.build();assert(trace.filter(x=>x.action==='build').at(-1).args.includes('--model'));
        buildTarget='model-host';const builds=trace.filter(x=>x.action==='build').length;await assert.rejects(service.build(),/model-host/);assert.strictEqual(trace.filter(x=>x.action==='build').length,builds);buildTarget=undefined;
        const nested=path.join(root,'samples','UartLoopback');fs.mkdirSync(nested,{recursive:true});fs.writeFileSync(path.join(nested,'nilframework.project.json'),'{"project":"UartLoopback.csproj"}');
        configuredProject='samples/UartLoopback/UartLoopback.csproj';await service.build();
        const selectedBuild=trace.filter(x=>x.action==='build').at(-1).args;assert.strictEqual(selectedBuild[selectedBuild.indexOf('--project')+1],nested,'Build must use the configured nested device project');
        configuredProject='samples/UartLoopback/Other.csproj';await assert.rejects(service.build(),/differs from/);
        // A configured project without a descriptor is an error, never a silent switch to the workspace root project.
        configuredProject='tests/debugger/Missing.csproj';await assert.rejects(service.build(),/no device project descriptor/);await service.refresh();configuredProject=undefined;
        await commands['nilframework.createProject']();assert.strictEqual(state.get('lastPicks').length,1);assert.strictEqual(state.get('lastPicks')[0].profile.version,'1.1.0');assert.strictEqual(state.get('executed')[0],'vscode.openFolder');assert(state.get('executed')[1].fsPath.endsWith('NewApp'));
        // An explicitly refreshed registry must remain the source of the lock even
        // when its latest profile version equals the SDK's bundled snapshot.
        state.set('global:nilframework.catalogs',[{catalog:path.join(root,'catalog'),registry:{url:'https://example.org/NilFramework.git',commit:'a'.repeat(40)}}]);
        await commands['nilframework.createProject']();
        const catalogCreate=trace.filter(x=>x.action==='create').at(-1).args;
        assert(catalogCreate.includes('--registry-url'),'Equal-version catalog selection lost its Git lock');
        assert(catalogCreate.includes('a'.repeat(40)));
        registryUrl='https://example.org/NilFramework.git';
        assert.deepStrictEqual(await commands['nilframework.updateCatalog'](),{updated:1,cached:0});
        assert(state.get('information').startsWith('Board catalogs updated.'));
        registryUnavailable=true;
        assert.deepStrictEqual(await commands['nilframework.updateCatalog'](),{updated:0,cached:1});
        assert(state.get('information').startsWith('Using cached board catalogs; remote update unavailable.'));
        assert.strictEqual(state.get('global:nilframework.catalogs')[0].registry.commit,'a'.repeat(40));
        registryUnavailable=false;registryUrl=undefined;
        detected=false;await service.refresh();assert.strictEqual(service.provider.getChildren().length,0);detected=true;await service.refresh();assert.strictEqual(service.provider.getChildren().length,1);
        const remembered=state.get('nilframework.deviceId');
        detectedDevice={...device,id:'stlink-swd:DIFFERENT',serial:'DIFFERENT'};
        await service.refresh();assert.strictEqual(state.get('nilframework.deviceId'),remembered,'A missing selected device must never be replaced automatically');
        // A probe's own serial port is a second way to reach the same board; it must not make the choice ambiguous.
        const serialRow={...device,id:'serial:AABBCCDD',transport:'serial',boardId:null,requiresExplicitSelection:true};
        state.delete('nilframework.deviceId');detectedDevice=[device,serialRow];await service.refresh();assert.strictEqual(state.get('nilframework.deviceId'),device.id);
        state.delete('nilframework.deviceId');detectedDevice=[{...device,id:'stlink-swd:DIFFERENT',serial:'DIFFERENT'}];await service.refresh();
        state.delete('nilframework.deviceId');detectedDevice=[serialRow];await service.refresh();assert.strictEqual(state.get('nilframework.deviceId'),undefined,'A serial port is never selected before the user picks it');
        // Every command runs in the C# device tool.
        for(const action of ['detect','flash','debug-plan','profiles','pinout','create','build','prepare-tools'])assert(trace.some(x=>x.action===action)&&trace.filter(x=>x.action===action).every(x=>/nilframework-device\.dll$/.test(x.args[0])),action+' must run in the device tool');
        assert(!trace.some(x=>/device\.py$/.test(x.args[0])),'No command may run in the Python workflow');
        console.log('PASS project wizard, sole-device auto-selection, failed-build load refusal, debugger lifecycle and reconnect (VS Code API model; no UI/hardware)');
    }finally{for(const d of disposables)d.dispose();processes.run=originalRun;childProcess.execFile=originalExecFile;if(oldCache===undefined)delete process.env.LOCALAPPDATA;else process.env.LOCALAPPDATA=oldCache;}
})().catch(e=>{console.error(e);process.exitCode=1;});
