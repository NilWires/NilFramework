'use strict';
const fs=require('fs'),path=require('path'),os=require('os'),crypto=require('crypto');
const {spawn,execFile}=require('child_process');
const {promisify}=require('util');
const exec=promisify(execFile);
const processes=require('./process');
const pinout=require('./pinout');
function activate(context,vscode,defaults){
    const output=vscode.window.createOutputChannel?vscode.window.createOutputChannel('NilFramework'):null;
    const append=s=>{if(output)output.appendLine(s);};
    let rows=[],busy=false,polling=false,selected=null,logProcess=null,server=null,debugToken=null,sdkMemo=null,sdkPreparing=null,deviceToolMemo=null,lastError=null,serverText='',cancellation=null,preparedTools=null;
    const changed=vscode.EventEmitter?new vscode.EventEmitter():{event:()=>({dispose(){}}),fire(){},dispose(){}};
    const status=vscode.window.createStatusBarItem?vscode.window.createStatusBarItem():null;
    const provider={onDidChangeTreeData:changed.event,getChildren:()=>rows.map(device=>({device})),getTreeItem:item=>({label:item.device.boardId||item.device.transport,description:(selected&&item.device.id===selected.id?'Selected · ':'')+item.device.serial,tooltip:(item.device.ports||[]).join(', '),contextValue:'nilframework.device',command:{command:'nilframework.selectDevice',title:'Select device',arguments:[item.device]}})};
    if(vscode.window.registerTreeDataProvider)context.subscriptions.push(vscode.window.registerTreeDataProvider('nilframework.devices',provider));
    if(status){status.command='nilframework.selectDevice';status.text='NilFramework';status.show();context.subscriptions.push(status);}
    if(output)context.subscriptions.push(output);context.subscriptions.push(changed);
    function trusted(){if(!vscode.workspace.isTrusted)throw new Error('Trust the workspace before running NilFramework tools.');}
    function folder(){
        const folders=vscode.workspace.workspaceFolders||[];
        if(!folders.length)throw new Error('Open a project folder first.');
        const configured=defaults().get('project');
        if(configured){
            const file=path.resolve(folders[0].uri.fsPath,configured);
            const directory=path.dirname(file);
            if(fs.existsSync(path.join(directory,'nilframework.project.json'))){
                const descriptor=JSON.parse(fs.readFileSync(path.join(directory,'nilframework.project.json'),'utf8'));
                if(path.basename(file)!==descriptor.project)throw new Error('The selected C# project differs from the device project descriptor.');
                return directory;
            }
        }
        const projects=folders.filter(f=>fs.existsSync(path.join(f.uri.fsPath,'nilframework.project.json')));
        // A configured plain C# project is a model build. It must never be replaced by a
        // device project found elsewhere in the workspace: that one may target another board.
        if(configured&&projects.length)throw new Error('The configured nilframework.project has no device project descriptor next to it: '+configured);
        if(projects.length>1)throw new Error('Select a NilFramework project in workspace settings.');
        return (projects[0]||folders[0]).uri.fsPath;
    }
    function hasProject(){if(!vscode.workspace.workspaceFolders?.length)return false;return fs.existsSync(path.join(folder(),'nilframework.project.json'));}
    // The device list must stay usable while the project setting is wrong; build and load still report the error.
    function projectOrNone(){try{return hasProject();}catch(_){return false;}}
    const python=()=>{
        const configured=defaults().get('pythonPath');if(configured&&configured!=='python')return configured;
        try{const saved=JSON.parse(fs.readFileSync(path.join(cache(),'tools.json'),'utf8'));if(saved.python&&fs.existsSync(saved.python))return saved.python;}catch(_){}
        return configured||'python';
    };
    const cache=()=>process.env.NILFRAMEWORK_CACHE||path.join(process.env.LOCALAPPDATA||os.tmpdir(),'NilFramework');
    async function sdk(){
        const configured=defaults().get('sdkRoot');if(configured){if(!fs.existsSync(path.join(configured,'tooling/toolchain-lock.json')))throw new Error('The configured folder is not a NilFramework SDK.');return configured;}
        if(sdkMemo)return sdkMemo;
        if(sdkPreparing)return sdkPreparing;
        // Activation discovery and a foreground command may both need the SDK.
        // Share the in-flight install/verification, and allow retry after failure.
        sdkPreparing=prepareSdk();
        try{return await sdkPreparing;}finally{sdkPreparing=null;}
    }
    async function prepareSdk(){
        const development=path.resolve(context.extensionPath,'../..');if(fs.existsSync(path.join(development,'tooling/toolchain-lock.json'))){sdkMemo=development;return development;}
        const bundled=path.join(context.extensionPath,'sdk');const manifest=path.join(bundled,'sdk-manifest.json');
        if(!fs.existsSync(manifest))throw new Error('Install the full NilFramework VSIX or configure nilframework.sdkRoot.');
        const key=crypto.createHash('sha256').update(fs.readFileSync(manifest)).digest('hex');const destination=path.join(cache(),'sdk',key.slice(0,20));
        const installer=path.join(bundled,'tooling/install-sdk.py');
        await exec(python(),[installer,fs.existsSync(path.join(destination,'sdk-manifest.json'))?'verify':'install','--source',fs.existsSync(path.join(destination,'sdk-manifest.json'))?destination:bundled,...(fs.existsSync(path.join(destination,'sdk-manifest.json'))?[]:['--destination',destination])],{windowsHide:true,timeout:60000,maxBuffer:1024*1024});
        sdkMemo=destination;return destination;
    }
    const dotnet=()=>{
        const configured=defaults().get('dotnetPath');if(configured&&configured!=='dotnet')return configured;
        try{const saved=JSON.parse(fs.readFileSync(path.join(cache(),'tools.json'),'utf8'));if(saved.dotnet&&fs.existsSync(saved.dotnet))return saved.dotnet;}catch(_){}
        return 'dotnet';
    };
    // Every command runs in the C# device tool. The build backends it starts are still Python programs.
    async function deviceTool(root){
        const packaged=path.join(root,'tools/device-tool/nilframework-device.dll');if(fs.existsSync(packaged))return packaged;
        if(deviceToolMemo&&deviceToolMemo.root===root)return deviceToolMemo.file;
        // A development checkout carries the sources only. Publish them once per source state, outside the checkout:
        // files written into it would change the SDK identity and make every build stale.
        const source=path.join(root,'tooling/NilFramework.Device');
        if(!fs.existsSync(path.join(source,'NilFramework.Device.csproj')))throw new Error('The SDK has no device tool; update NilFramework SDK.');
        const digest=crypto.createHash('sha256');
        for(const name of fs.readdirSync(source).filter(x=>/\.(cs|csproj|json)$/.test(x)).sort()){digest.update(name);digest.update(fs.readFileSync(path.join(source,name)));}
        const destination=path.join(cache(),'device-tool',digest.digest('hex').slice(0,20));const file=path.join(destination,'nilframework-device.dll');
        if(!fs.existsSync(file)){
            append('Preparing the NilFramework device tool');
            await processes.run(dotnet(),['publish',source,'-c','Release','--nologo','-p:UseAppHost=false','--artifacts-path',destination+'-build','-o',destination],{timeout:600000});
        }
        deviceToolMemo={root,file};return file;
    }
    async function command(args,options={}){
        trusted();const root=await sdk();
        const tools={};for(const [setting,key] of [['dotnetPath','dotnet'],['llvmBin','llvm-bin'],['openocdPath','openocd'],['gdbPath','gdb']]){const v=defaults().get(setting);if(v&&v!=='dotnet'&&v!=='arm-none-eabi-gdb')tools[key]=v;}
        if(preparedTools)Object.assign(tools,preparedTools);
        tools.python=python(); // The build backends are Python programs.
        const config=path.join(cache(),'extension-tools.json');fs.mkdirSync(path.dirname(config),{recursive:true});fs.writeFileSync(config,JSON.stringify(tools));
        const argv=[await deviceTool(root),...args,'--tools',config];append('NilFramework '+args[0]);
        try {
            const result=await processes.run(dotnet(),argv,{env:{...process.env,NILFRAMEWORK_ROOT:root},cancellation:args[0]==='detect'?null:cancellation,timeout:options.timeout||600000,onCancelled:reason=>{
                const outputIndex=args.indexOf('--output');const reportIndex=args.indexOf('--report');
                if(args[0]==='build'&&outputIndex>=0){fs.mkdirSync(args[outputIndex+1],{recursive:true});fs.writeFileSync(path.join(args[outputIndex+1],'device-build.json'),JSON.stringify({result:reason==='timeout'?'fail':'cancelled'}));}
                if(reportIndex>=0)fs.writeFileSync(path.join(path.dirname(args[reportIndex+1]),'last-device-operation.json'),JSON.stringify({result:reason==='timeout'?'fail':'cancelled',flashed:false}));
            }});
            return JSON.parse(result.stdout.replace(/^\uFEFF/,''));
        } catch(error) {
            if(error.code===2&&error.stdout&&args[0]==='doctor')return JSON.parse(error.stdout);
            // The tools are a .NET program; without .NET nothing can start, Prepare Tools included.
            if(error.code==='ENOENT')throw new Error('NilFramework needs the .NET 10 SDK to run its tools, and "'+dotnet()+'" was not found. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and restart VS Code, or set nilframework.dotnetPath.');
            let message=error.message;try{message=JSON.parse(error.stderr).message||message;}catch(_){}
            throw new Error(message);
        }
    }
    async function refresh(){
        if(polling||!vscode.workspace.isTrusted)return;polling=true;
        try{
            const result=await command(['detect',...(projectOrNone()?['--project',folder()]:[])],{timeout:60000});rows=result.devices;
            const eligible=rows.filter(x=>x.match!=='mismatch');const automatic=eligible.filter(x=>x.transport!=='serial');const remembered=context.workspaceState.get?context.workspaceState.get('nilframework.deviceId'):null;
            const wanted=selected&&selected.id||remembered;
            selected=wanted?eligible.find(x=>x.id===wanted)||null:(automatic.length===1&&!automatic[0].requiresExplicitSelection?automatic[0]:null);
            if(selected)await context.workspaceState.update('nilframework.deviceId',selected.id);
            if(status)status.text=selected?'NilFramework: '+(selected.boardId||selected.transport)+' · connected':eligible.length?'NilFramework: select device':'NilFramework: no device';
            changed.fire();
        }catch(error){if(status)status.text='NilFramework: device discovery unavailable';append(error.message);}
        finally{polling=false;}
    }
    async function selectDevice(device){
        if(!device){await refresh();const eligible=rows.filter(x=>x.match!=='mismatch');const item=await vscode.window.showQuickPick(eligible.map(d=>({label:d.boardId||d.transport,description:d.serial+' · '+(d.ports||[]).join(', '),device:d})),{placeHolder:'Select the device for this project'});device=item&&item.device;}
        if(device&&device.match!=='mismatch'){selected=device;await context.workspaceState.update('nilframework.deviceId',device.id);changed.fire();}return selected;
    }
    async function target(){await refresh();if(!selected)await selectDevice();if(!selected)throw new Error('No device selected.');return selected;}
    function reportPath(model=false,configuration=null){return path.join(defaults().get('outputDirectory')||path.join(cache(),'projects',crypto.createHash('sha256').update(folder()).digest('hex').slice(0,16)),configuration||defaults().get('buildConfiguration')||'Debug',model?'model':'firmware','device-build.json');}
    async function prepareTools(model=false){const result=await command(['prepare-tools',...(hasProject()?['--project',folder()]:[]),...(model?['--model']:[])],{timeout:3600000});if(result.doctor)preparedTools=result.doctor.tools;if(result.result!=='pass')throw new Error('Some tools are not ready. Run Check Tools for details.');return result;}
    async function build(model=false,configuration=null){if(!hasProject())throw new Error('Create or open a NilFramework device project first.');await prepareTools(model);configuration=configuration||defaults().get('buildConfiguration')||'Debug';const report=reportPath(model,configuration);await command(['build','--project',folder(),'--output',path.dirname(report),'--configuration',configuration,...(model?['--model']:[])]);append('Build succeeded.');return report;}
    function stopLogs(){if(logProcess){logProcess.kill();logProcess=null;}}
    function stopServer(){if(server){server.kill();server=null;}debugToken=null;}
    async function load(){
        if(server)throw new Error('Stop the current debug session before loading another image.');
        const report=await build();const device=await target();stopLogs();const loaded=await command(['flash','--report',report,'--serial',device.serial,'--connection',device.transport,'--execute']);append(loaded.writeReadbackVerified===true?'Firmware loaded and verified.':loaded.writeReadbackVerified===false&&['uf2','usb-agent'].includes(device.transport)?'Firmware copied to the UF2 volume; the image was not read back.':'Firmware load completed; no readback verification was reported.');return report;
    }
    async function debug(){
        const report=await build(false,'Debug');let device=await target();stopLogs();stopServer();
        const loaded=await command(['flash','--report',report,'--serial',device.serial,'--connection',device.transport,'--execute']);
        if(loaded.afterTransport){
            const deadline=Date.now()+20000;let found=false;
            while(Date.now()<deadline){await refresh();const next=rows.find(d=>d.serial===device.serial&&d.transport===loaded.afterTransport);if(next){device=next;selected=next;found=true;break;}await new Promise(r=>setTimeout(r,500));}
            if(!found)throw new Error('The device did not reappear after loading. Reconnect it and retry.');
        }
        const plan=await command(['debug-plan','--report',report,'--serial',device.serial,'--connection',device.transport,'--execute']);
        if(plan.commands.length){
            const argv=plan.commands[0];const number=plan.debugConfiguration.target.split(':').pop();
            // A board that was just loaded through its own USB port (ESP32) is still coming back on the bus;
            // a server started in that moment finds no device and exits. Give it a few tries.
            for(let attempt=1;;attempt++){
                server=spawn(argv[0],argv.slice(1),{windowsHide:true});const child=server;
                try{
                    await new Promise((resolve,reject)=>{
                        let text='';const timer=setTimeout(()=>reject(new Error('Debugger server did not become ready; see NilFramework output.')),15000);
                        const onData=data=>{text+=data.toString();serverText=(serverText+data.toString()).slice(-6000);append(data.toString().trim());if(/Examination failed|not examined/i.test(text)){clearTimeout(timer);const error=new Error('Debugger server could not examine the chip.');error.serverExited=true;reject(error);}else if(new RegExp('(?:port|port:)\\s*'+number+'\\b','i').test(text)){clearTimeout(timer);resolve();}};
                        child.stdout.on('data',onData);child.stderr.on('data',onData);child.once('error',e=>{clearTimeout(timer);reject(e);});child.once('exit',()=>{clearTimeout(timer);const error=new Error('Debugger server exited before connection.');error.serverExited=true;reject(error);});
                    });
                    break;
                }catch(error){
                    stopServer();
                    if(!error.serverExited||attempt===4)throw error;
                    append('Debugger server exited; trying again ('+attempt+')');await new Promise(r=>setTimeout(r,1500));
                }
            }
        }
        debugToken=crypto.randomBytes(12).toString('hex');const config={...plan.debugConfiguration,pythonPath:python(),__nilframeworkDeviceSession:debugToken};
        const launched=await vscode.debug.startDebugging(vscode.workspace.workspaceFolders[0],config);if(!launched){stopServer();throw new Error('VS Code did not start the debug session.');}
    }
    async function logs(){
        const report=reportPath();const device=await target();const plan=await command(['logs','--report',report,'--serial',device.serial,'--connection',device.transport]);stopLogs();
        const argv=plan.command;logProcess=spawn(argv[0],argv.slice(1),{windowsHide:true});
        if(output)output.show(true);logProcess.stdout.on('data',x=>output&&output.append(x.toString()));logProcess.stderr.on('data',x=>append(x.toString()));logProcess.on('error',e=>append(e.message));
    }
    async function createProject(){
        let catalogs=context.globalState&&context.globalState.get('nilframework.catalogs')||[];
        if(!catalogs.length&&defaults().get('catalogUrl')){try{await updateCatalog();catalogs=context.globalState.get('nilframework.catalogs')||[];}catch(error){append('Using bundled board profiles: '+error.message);}}
        const result=await command(['profiles']);let profiles=result.profiles.map(p=>({profile:p,catalog:null}));
        for(const catalog of catalogs){try{const list=await command(['profiles','--catalog',catalog.catalog]);profiles.push(...list.profiles.map(profile=>({profile,catalog})));}catch(error){append('Cached registry unavailable: '+error.message);}}
        const unique=new Map();
        for(const item of profiles){
            const key=item.profile.id+':'+item.profile.revision,previous=unique.get(key);
            const version=item.profile.version.split('.').map(Number),old=previous&&previous.profile.version.split('.').map(Number);
            const difference=old&&version.map((value,index)=>value-old[index]).find(value=>value!==0);
            // Prefer a verified catalog over the bundled snapshot at the same version,
            // so the new project's lock retains the catalog commit and URL.
            if(!previous||difference>0||(difference===undefined&&item.catalog&&!previous.catalog))unique.set(key,item);
        }
        const pick=await vscode.window.showQuickPick([...unique.values()].map(item=>({label:item.profile.id,description:item.profile.chip+' · '+item.profile.version+' · '+item.profile.revision,...item})),{placeHolder:'Choose a board or product profile'});if(!pick)return;const catalog=pick.catalog;
        const name=await vscode.window.showInputBox({prompt:'Project name',value:'DeviceApp',validateInput:value=>/^[A-Za-z_][A-Za-z0-9_]*$/.test(value)?undefined:'Use letters, digits and underscores.'});if(!name)return;
        const directories=await vscode.window.showOpenDialog({canSelectFolders:true,canSelectFiles:false,canSelectMany:false,openLabel:'Create project here'});if(!directories||!directories[0])return;
        const destination=path.join(directories[0].fsPath,name);const commandArgs=['create','--board',pick.profile.id,'--version',pick.profile.version,'--revision',pick.profile.revision,'--name',name,'--output',destination];
        if(catalog)commandArgs.push('--registry-url',catalog.registry.url,'--registry-commit',catalog.registry.commit);
        await command(commandArgs);await vscode.commands.executeCommand('vscode.openFolder',vscode.Uri.file(destination),false);
    }
    async function updateCatalog(){
        const urls=[defaults().get('catalogUrl'),...(defaults().get('catalogs')||[]).map(x=>x.url)].filter(Boolean);if(!urls.length)throw new Error('Set a public or private HTTPS Git registry in NilFramework catalog settings.');
        const saved=context.globalState.get('nilframework.catalogs')||[];const results=[];let updated=0,cached=0;
        for(const url of [...new Set(urls)]){
            try{
                if(!/^https:\/\/[A-Za-z0-9.-]+\/[A-Za-z0-9_./-]+$/.test(url))throw new Error('Use an HTTPS registry URL without embedded credentials.');
                const reference=await exec('git',['ls-remote',url,'HEAD'],{windowsHide:true,timeout:60000,env:{...process.env,GIT_TERMINAL_PROMPT:'0',GCM_INTERACTIVE:'Never'}});const commit=reference.stdout.trim().split(/\s+/)[0];
                if(!/^[0-9a-f]{40}$/.test(commit))throw new Error('Registry HEAD was not found.');
                results.push(await command(['registry-fetch','--registry-url',url,'--registry-commit',commit]));updated++;
            }catch(error){append(error.message);const previous=saved.find(x=>x.registry.url===url);if(previous){results.push(previous);cached++;}else if(urls.length===1)throw error;}
        }
        if(!results.length)throw new Error('No board catalogs are available. Check the registry URLs and Git access.');
        await context.globalState.update('nilframework.catalogs',results);
        vscode.window.showInformationMessage(updated?'Board catalogs updated. Existing project locks were not changed.':'Using cached board catalogs; remote update unavailable. Existing project locks were not changed.');
        return {updated,cached};
    }
    async function checkTools(){const result=await command(['doctor',...(hasProject()?['--project',folder()]:[])]);append(JSON.stringify(result,null,2));if(output)output.show(true);}
    async function showPinout(){
        const args=['pinout'];
        if(hasProject())args.push('--project',folder());
        else {
            let board=selected?.boardId||defaults().get('board');
            if(!board){const list=await command(['profiles']);const choice=await vscode.window.showQuickPick(list.profiles.map(p=>({label:p.id,description:p.version,profile:p})),{placeHolder:'Choose a board pinout; no device will be accessed'});if(!choice)return;board=choice.profile.id;args.push('--version',choice.profile.version,'--revision',choice.profile.revision);}
            args.push('--board',board);
        }
        const report=await command(args);return pinout.show(vscode,context,report);
    }
    const actions={'nilframework.showPinout':showPinout,'nilframework.createProject':createProject,'nilframework.refreshDevices':refresh,'nilframework.selectDevice':selectDevice,'nilframework.loadProject':load,'nilframework.debugProject':debug,'nilframework.showDeviceLogs':logs,'nilframework.checkTools':checkTools,'nilframework.prepareTools':prepareTools,'nilframework.updateCatalog':updateCatalog};
    async function guarded(action,...args){
        if(busy)throw new Error('A NilFramework operation is already running.');trusted();busy=true;
        try{
            if(vscode.window.withProgress)return await vscode.window.withProgress({location:vscode.ProgressLocation.Notification,title:'NilFramework',cancellable:true},async(_,token)=>{cancellation=token;return await action(...args);});
            return await action(...args);
        }finally{busy=false;cancellation=null;}
    }
    for(const [name,action] of Object.entries(actions))context.subscriptions.push(vscode.commands.registerCommand(name,async(...args)=>{try{return await guarded(action,...args);}catch(error){lastError=error.stderr||error.message;append(lastError);vscode.window.showErrorMessage(lastError);}}));
    if(vscode.debug.onDidTerminateDebugSession)context.subscriptions.push(vscode.debug.onDidTerminateDebugSession(session=>{if(session.configuration.__nilframeworkDeviceSession===debugToken)stopServer();}));
    const timer=setInterval(()=>{if(!busy&&vscode.workspace.isTrusted)void refresh();},10000);if(timer.unref)timer.unref();
    context.subscriptions.push({dispose(){clearInterval(timer);stopLogs();stopServer();}});
    if(vscode.workspace.isTrusted)void refresh();
    return {lastError:()=>lastError,serverText:()=>serverText,command,projectFolder:()=>projectOrNone()?folder():null,hasProject,build:()=>guarded(()=>{const target=defaults().get('buildTarget')||'auto';if(!['auto','model','model-arm','rp2350'].includes(target))throw new Error('Device projects support auto or model targets; model-host is available for legacy SDK projects only.');return build(target==='model'||target==='model-arm');}),refresh,provider};
}
module.exports={activate};
