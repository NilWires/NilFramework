'use strict';
// Run in a real Extension Host against an installed VSIX and a Git fixture.
// The runner disconnects the VM network before the offline phase.
const vscode=require('vscode'),assert=require('assert'),fs=require('fs'),path=require('path');
exports.run=async()=>{
    const o=JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_CATALOG_TEST_CONFIG,'utf8'));
    const report={result:'fail',phase:o.phase,hardwareAccessed:false};
    try{
        const ext=vscode.extensions.getExtension('nilframework.nilframework-debug');assert(ext);
        const api=await ext.activate(),settings=vscode.workspace.getConfiguration('nilframework');
        const project=path.join(o.root,'CatalogApp'),lock=path.join(project,'nilframework.device.json');
        await settings.update('buildTarget','model',vscode.ConfigurationTarget.Workspace);
        await settings.update('outputDirectory',path.join(o.root,'editor-'+o.phase),vscode.ConfigurationTarget.Workspace);
        if(o.phase==='online'){
            await settings.update('catalogUrl',o.url,vscode.ConfigurationTarget.Workspace);
            const refreshed=await vscode.commands.executeCommand('nilframework.updateCatalog');
            assert(refreshed,api.workflow.lastError()||'Update Catalog returned no result');
            assert.strictEqual(refreshed.updated,1);
            assert(!api.workflow.lastError(),api.workflow.lastError());
            await api.workflow.command(['create','--board','nucleo-g491re','--name','CatalogApp','--output',project,'--registry-url',o.url,'--registry-commit',o.commit]);
            const pinned=JSON.parse(fs.readFileSync(lock,'utf8'));
            assert.strictEqual(pinned.registry.commit,o.commit);
            assert.strictEqual(pinned.registry.url,o.url);
            const source=path.join(project,'Program.cs');
            fs.writeFileSync(source,fs.readFileSync(source,'utf8').replace('return cell.Value;','return Pins.PA9 == 9 && Pins.PA10 == 10 ? cell.Value : -1;'));
            // Refresh HEAD after creating the locked project; it must remain on A.
            const before=fs.readFileSync(lock);
            await vscode.commands.executeCommand('nilframework.updateCatalog');
            assert(before.equals(fs.readFileSync(lock)),'Catalog refresh changed the project lock');
            assert.strictEqual(JSON.parse(fs.readFileSync(lock)).registry.commit,o.commit);
            report.lockCommit=o.commit;report.availableCommit=o.head;
        }else{
            // VS Code uses in-memory storage under --extensionTestsPath. Re-seed
            // only its UI memento via the real cached Git fixture before removing
            // the rewrite. The VM network is already disconnected by the runner.
            if(o.seedTestStorage){
                const seeded=await vscode.commands.executeCommand('nilframework.updateCatalog');
                assert(seeded,api.workflow.lastError());
                report.testHostStorageSeeded=true;
            }
            // No URL rewriting: any accidental Git/network access must fail.
            delete process.env.GIT_CONFIG_COUNT;
            delete process.env.GIT_CONFIG_KEY_0;
            delete process.env.GIT_CONFIG_VALUE_0;
            const fallback=await vscode.commands.executeCommand('nilframework.updateCatalog');
            assert(fallback,api.workflow.lastError()||'Offline catalog refresh returned no result');
            assert.deepStrictEqual(fallback,{updated:0,cached:1});
            await api.workflow.command(['registry-fetch','--registry-url',o.url,'--registry-commit',o.commit]);
            await api.workflow.command(['create','--board','nucleo-g491re','--name','CachedApp','--output',path.join(o.root,'CachedApp'),'--registry-url',o.url,'--registry-commit',o.commit]);
            report.cachedRegistryRestored=true;
        }
        await settings.update('project','../CatalogApp/CatalogApp.csproj',vscode.ConfigurationTarget.Workspace);
        const before=fs.readFileSync(lock);
        for(const configuration of ['Debug','Release']){
            await settings.update('buildConfiguration',configuration,vscode.ConfigurationTarget.Workspace);
            await vscode.commands.executeCommand('nilframework.buildProject');
            const file=path.join(o.root,'editor-'+o.phase,configuration,'model','device-build.json');
            assert(fs.existsSync(file),'Build Project produced no report: '+api.workflow.lastError());
            const build=JSON.parse(fs.readFileSync(file,'utf8'));
            assert.strictEqual(build.result,'pass');assert.strictEqual(build.model,true);assert(!build.flashed);
            assert.strictEqual(build.profileLock.registry.commit,o.commit);
        }
        assert(before.equals(fs.readFileSync(lock)),'Build changed the project lock');
        await vscode.commands.executeCommand('nilframework.showPinout');
        report.result='pass';report.vscode=vscode.version;report.extension=ext.packageJSON.version;
        report.checks=['Update Catalog and immutable project lock','Build Project Debug/Release models','Pins.PA9/PA10 and GC','Show Board Pinout'];
    }catch(error){report.error=String(error.stack||error);throw error;}finally{
        fs.writeFileSync(path.join(o.root,'catalog-'+o.phase+'-result.json'),JSON.stringify(report,null,2));
    }
};
