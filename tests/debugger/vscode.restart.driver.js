'use strict';
// Normal startup extension, deliberately not --extensionTestsPath: VS Code
// uses real persistent storage here. Only CPU models and a local Git fixture.
const vscode=require('vscode'),assert=require('assert'),fs=require('fs'),path=require('path');
exports.activate=async()=>{
    const o=JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_RESTART_CONFIG,'utf8'));
    const report={result:'fail',phase:o.phase,hardwareAccessed:false,normalEditorStorage:true};
    try{
        const ext=vscode.extensions.getExtension('nilframework.nilframework-debug');assert(ext);
        const api=await ext.activate(),settings=vscode.workspace.getConfiguration('nilframework');
        if(o.phase===1){
            await settings.update('catalogUrl',o.url,vscode.ConfigurationTarget.Global);
            const refreshed=await vscode.commands.executeCommand('nilframework.updateCatalog');
            assert.deepStrictEqual(refreshed,{updated:1,cached:0});
        }else{
            assert.strictEqual(settings.get('catalogUrl'),o.url,'Normal restart lost user setting');
            const cached=await vscode.commands.executeCommand('nilframework.updateCatalog');
            assert.deepStrictEqual(cached,{updated:0,cached:1},api.workflow.lastError());
        }
        await settings.update('buildTarget','model',vscode.ConfigurationTarget.Workspace);
        await settings.update('buildConfiguration',o.phase===1?'Debug':'Release',vscode.ConfigurationTarget.Workspace);
        await vscode.commands.executeCommand('nilframework.buildProject');
        const config=o.phase===1?'Debug':'Release';
        const built=JSON.parse(fs.readFileSync(path.join(o.output,config,'model','device-build.json'),'utf8'));
        assert.strictEqual(built.result,'pass');assert(built.model);assert(!built.flashed);
        await vscode.commands.executeCommand('nilframework.showPinout');
        report.result='pass';report.extension=ext.packageJSON.version;report.configuration=config;
    }catch(error){report.error=String(error.stack||error);}
    finally{
        fs.writeFileSync(o.report,JSON.stringify(report,null,2));
        await vscode.commands.executeCommand('workbench.action.quit');
    }
};
