'use strict';
// Exercise extension registration/configuration in Node; no VS Code/UI or ports.
const assert = require('assert');
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const {createRequire} = require('module');
const root = path.resolve(__dirname, '../..');
const manifest = JSON.parse(fs.readFileSync(path.join(root, 'editors/vscode/package.json'), 'utf8'));
assert.strictEqual(manifest.name, 'nilframework-debug');
assert.strictEqual(manifest.publisher, 'nilframework');
assert.strictEqual(manifest.contributes.debuggers[0].type, 'nilframework');
assert(manifest.contributes.breakpoints.some(x => x.language === 'csharp'));
assert(manifest.contributes.breakpoints.some(x => x.language === 'c'));
const registered = {};
const disposable = () => ({dispose() {}});
const vscode = {
    workspace: {isTrusted:false, workspaceFolders:[{uri:{fsPath:root}}], getConfiguration(name) { assert.strictEqual(name, 'nilframework'); return {get(key) { return {pythonPath: 'python', gdbPath: 'arm-none-eabi-gdb', llvmBin: '/tools/llvm', project:'tests/framework-assemblies/App/App.csproj'}[key]; }}; }},
    window: {showOpenDialog() { throw new Error('Unexpected UI request'); },showErrorMessage(message){registered.error=message;}},
    debug: {
        registerDebugConfigurationProvider(type, provider) { assert.strictEqual(type, 'nilframework'); registered.provider = provider; return disposable(); },
        registerDebugAdapterDescriptorFactory(type, factory) { assert.strictEqual(type, 'nilframework'); registered.factory = factory; return disposable(); }
    },
    commands: {registerCommand(name, callback) { assert(manifest.contributes.commands.some(c=>c.command===name)); registered[name] = callback; return disposable(); }},
    ProcessExecution:class {constructor(command,args,options){this.command=command;this.args=args;this.options=options;}},
    Task:class {constructor(definition,folder,name,source,execution){Object.assign(this,{definition,folder,name,source,execution});}},
    TaskGroup:{Build:'build'},tasks:{async executeTask(task){registered.task=task;}},
    DebugAdapterExecutable: class { constructor(command, args) { this.command = command; this.args = args; } }
};
const moduleStub = {exports: {}};
const extensionRequire=createRequire(path.join(root,'editors/vscode/extension.js'));
vm.runInNewContext(fs.readFileSync(path.join(root, 'editors/vscode/extension.js'), 'utf8'), {
    module: moduleStub, require(name) { return name === 'vscode' ? vscode : extensionRequire(name); },process
});
const context = {extensionPath: path.join(root, 'editors/vscode'), subscriptions: [], workspaceState:{async update(key,value){registered.saved={key,value};}}};
moduleStub.exports.activate(context);
(async () => {
    const config = await registered.provider.resolveDebugConfiguration(undefined, {program: '/model/test.elf'});
    assert.strictEqual(config.type, 'nilframework'); assert.strictEqual(config.model, true);
    assert.strictEqual(config.pythonPath, 'python');
    const executable = registered.factory.createDebugAdapterDescriptor({configuration: config});
    assert.strictEqual(executable.command, 'python');
    assert.strictEqual(executable.args[0], path.join(root, 'debugger/adapter.py'));
    assert(context.subscriptions.length >= manifest.contributes.commands.length+2);
    await registered['nilframework.buildProject']();
    assert(registered.error.includes('Trust'));assert.strictEqual(registered.task,undefined);
    vscode.workspace.isTrusted=true;await registered['nilframework.buildProject']();
    assert.strictEqual(registered.task.execution.command,'python');
    assert.strictEqual(registered.task.execution.args[0],path.join(root,'tooling/build-native-project.py'));
    assert.strictEqual(registered.task.execution.options.cwd,root);
    const deviceApi=extensionRequire('./devices');
    const originalDiscover=deviceApi.discover;
    let probes=0;
    const device={boardId:'nucleo-g491re',serial:'AABBCCDD',ports:['COM7'],profileMatch:'unknown'};
    vscode.window.showQuickPick=async items=>items[0];
    vscode.window.showInformationMessage=message=>{registered.info=message;};
    deviceApi.discover=async options=>{probes++;return {devices:[{...device,mcuVerification:options.verify?{status:'compatible',family:'STM32G491/G4A1',flashKiB:512}:{status:'not-checked'}}]};};
    vscode.workspace.isTrusted=false;await registered['nilframework.detectDevices']();assert.strictEqual(probes,0);
    vscode.workspace.isTrusted=true;await registered['nilframework.detectDevices']();assert.strictEqual(probes,2);assert.strictEqual(registered.saved.value.serial,'AABBCCDD');
    assert(registered.info.includes('512 KiB'));
    registered.saved=undefined;probes=0;
    deviceApi.discover=async()=>{probes++;return {devices:[{...device,profileMatch:'mismatch'}]};};
    await registered['nilframework.detectDevices']();assert.strictEqual(probes,1);assert.strictEqual(registered.saved,undefined);assert(registered.error.includes('differs'));
    deviceApi.discover=async options=>({devices:[{...device,mcuVerification:{status:options.verify?'chip-mismatch':'not-checked'}}]});
    await registered['nilframework.detectDevices']();assert.strictEqual(registered.saved,undefined);assert(registered.error.includes('chip-mismatch'));
    deviceApi.discover=originalDiscover;
    console.log('PASS NilFramework extension manifest, registrations, model configuration and adapter path (Node contract; no UI)');
})().catch(error => { console.error(error); process.exitCode = 1; });
