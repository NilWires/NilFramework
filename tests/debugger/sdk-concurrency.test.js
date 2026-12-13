'use strict';
const assert=require('assert'),fs=require('fs'),path=require('path'),os=require('os'),crypto=require('crypto');
const child=require('child_process'),originalExec=child.execFile;
const root=path.join(process.env.RUNNER_TEMP||os.tmpdir(),'nil-sdk-concurrency',crypto.randomBytes(8).toString('hex'));
const extension=path.join(root,'extension'),cache=path.join(root,'cache');
fs.mkdirSync(path.join(extension,'sdk'),{recursive:true});
const manifest=Buffer.from('{"format":1,"files":{}}');
fs.writeFileSync(path.join(extension,'sdk','sdk-manifest.json'),manifest);
const destination=path.join(cache,'sdk',crypto.createHash('sha256').update(manifest).digest('hex').slice(0,20));
let installs=0,failNext=false;
child.execFile=(file,args,options,callback)=>{
    assert(args[0].endsWith('install-sdk.py'));
    installs++;
    setTimeout(()=>{
        if(failNext){failNext=false;callback(new Error('SDK setup failure fixture'));return;}
        fs.mkdirSync(path.join(destination,'tools','device-tool'),{recursive:true});
        fs.writeFileSync(path.join(destination,'sdk-manifest.json'),manifest);
        fs.writeFileSync(path.join(destination,'tools','device-tool','nilframework-device.dll'),'fixture');
        callback(null,{stdout:destination,stderr:''});
    },30);
};
const processes=require('../../editors/vscode/process'),originalRun=processes.run;
processes.run=async()=>({stdout:'{"result":"pass","devices":[],"profiles":[]}'});
const previous=process.env.NILFRAMEWORK_CACHE;process.env.NILFRAMEWORK_CACHE=cache;
const subscriptions=[];
const vscode={workspace:{isTrusted:true,workspaceFolders:[]},commands:{registerCommand(){return {dispose(){}};}},window:{showErrorMessage(){}},debug:{}};
const context={extensionPath:extension,subscriptions,workspaceState:{get(){},update(){}},globalState:{get(){},update(){}}};
const api=require('../../editors/vscode/workflow').activate(context,vscode,()=>({get(){}}));
(async()=>{
    try{
        // Activation starts discovery while commands arrive before SDK setup finishes.
        await Promise.all([api.command(['profiles']),api.command(['profiles'])]);
        assert.strictEqual(installs,1,'Discovery and foreground commands must share one SDK installation');
        await api.command(['profiles']);assert.strictEqual(installs,1,'The ready SDK must be reused');
        failNext=true;
        const retryApi=require('../../editors/vscode/workflow').activate(context,vscode,()=>({get(){}}));
        const refused=await Promise.allSettled([retryApi.command(['profiles']),retryApi.command(['profiles'])]);
        assert(refused.every(result=>result.status==='rejected'));
        assert.strictEqual(installs,2,'A failed shared setup is attempted once');
        await retryApi.command(['profiles']);assert.strictEqual(installs,3,'A later command can retry');
        console.log('PASS concurrent SDK setup, ready reuse and retry after a shared failure');
    }finally{
        for(const subscription of subscriptions)subscription.dispose();
        child.execFile=originalExec;processes.run=originalRun;
        if(previous===undefined)delete process.env.NILFRAMEWORK_CACHE;else process.env.NILFRAMEWORK_CACHE=previous;
    }
})().catch(error=>{console.error(error);process.exitCode=1;});
