'use strict';
const {execFile}=require('child_process');
async function run(command,args,options={}){
    const token=options.cancellation;
    if(token&&token.isCancellationRequested)throw new Error('Operation cancelled.');
    let child,reason=null,cancellationTask=null,timer;
    const work=new Promise((resolve,reject)=>{
        child=execFile(command,args,{windowsHide:true,maxBuffer:options.maxBuffer||4*1024*1024,...(options.env?{env:options.env}:{})},(error,stdout,stderr)=>{
            if(error){error.stdout=stdout;error.stderr=stderr;reject(error);}else resolve({stdout,stderr});
        });
    });
    function abort(why){
        if(reason)return;reason=why;
        cancellationTask=new Promise(resolve=>{
            if(child.exitCode!==null){resolve();return;}
            if(process.platform==='win32')execFile('taskkill.exe',['/PID',String(child.pid),'/T','/F'],{windowsHide:true},()=>resolve());
            else{child.kill('SIGTERM');resolve();}
        });
    }
    const subscription=token&&token.onCancellationRequested(()=>abort('cancelled'));
    timer=setTimeout(()=>abort('timeout'),options.timeout||600000);
    try{
        const result=await work;
        if(reason)throw new Error(reason);
        return result;
    }
    catch(error){
        if(reason){if(cancellationTask)await cancellationTask;if(options.onCancelled)await options.onCancelled(reason);throw new Error(reason==='timeout'?'Operation timed out.':'Operation cancelled.');}
        throw error;
    }finally{clearTimeout(timer);if(subscription)subscription.dispose();}
}
module.exports={run};
