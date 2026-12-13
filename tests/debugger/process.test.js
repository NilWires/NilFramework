'use strict';
const assert=require('assert'),fs=require('fs'),path=require('path'),os=require('os'),crypto=require('crypto');
const {run}=require('../../editors/vscode/process');
const root=path.join(process.env.RUNNER_TEMP||os.tmpdir(),'nilframework-process-tests',crypto.randomBytes(8).toString('hex'));fs.mkdirSync(root,{recursive:true});
(async()=>{
    const output=path.join(root,'late-success.txt');let callback,reason;
    const token={isCancellationRequested:false,onCancellationRequested(f){callback=f;return{dispose(){}};}};
    const work=run(process.execPath,['-e',"setTimeout(()=>require('fs').writeFileSync(process.argv[1],'late success'),1200);setInterval(()=>{},1000)",output],{cancellation:token,onCancelled:r=>{reason=r;}});
    setTimeout(()=>{token.isCancellationRequested=true;callback();},100);
    await assert.rejects(()=>work,/cancelled/);assert.strictEqual(reason,'cancelled');
    await new Promise(r=>setTimeout(r,1300));assert(!fs.existsSync(output),'Cancelled child wrote a stale PASS');
    await assert.rejects(()=>run(process.execPath,['-e','setInterval(()=>{},1000)'],{timeout:100,onCancelled:r=>{reason=r;}}),/timed out/);assert.strictEqual(reason,'timeout');
    const recovered=await run(process.execPath,['-e','console.log(42)']);assert.strictEqual(recovered.stdout.trim(),'42');
    if(process.platform==='win32'){
        const {spawn}=require('child_process');const sibling=spawn(process.execPath,['-e','setInterval(()=>{},1000)'],{windowsHide:true,stdio:'ignore'});
        const marker=path.join(root,'owned-tree.json');let cancel;
        const treeToken={isCancellationRequested:false,onCancellationRequested(f){cancel=f;return{dispose(){}};}};
        try{
            const tree=run(process.execPath,['-e',"const child=require('child_process').spawn(process.execPath,['-e','setInterval(()=>{},1000)'],{windowsHide:true,stdio:'ignore'});require('fs').writeFileSync(process.argv[1],JSON.stringify([process.pid,child.pid]));setInterval(()=>{},1000)",marker],{cancellation:treeToken,timeout:10000});
            const deadline=Date.now()+5000;while(!fs.existsSync(marker)&&Date.now()<deadline)await new Promise(r=>setTimeout(r,20));
            assert(fs.existsSync(marker),'Owned process tree did not start');const ids=JSON.parse(fs.readFileSync(marker));cancel();await assert.rejects(()=>tree,/cancelled/);
            for(const id of ids)assert.throws(()=>process.kill(id,0),'Owned child survived cancellation');
            assert.doesNotThrow(()=>process.kill(sibling.pid,0),'Unrelated process was stopped');
        }finally{sibling.kill();}
    }
    console.log('PASS owned process-tree cancellation, timeout, no late success and retry');
})().catch(e=>{console.error(e);process.exitCode=1;});
