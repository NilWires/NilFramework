'use strict';
const vscode = require('vscode');
const fs = require('fs');
const path = require('path');
const os = require('os');
const project = require('./project');
const devices = require('./devices');
const workflow = require('./workflow');

function activate(context) {
    const defaults = () => vscode.workspace.getConfiguration('nilframework');
    const workbench = workflow.activate(context, vscode, defaults);
    const pickElf = async () => {
        const files = await vscode.window.showOpenDialog({canSelectMany:false, filters:{'ELF firmware':['elf']}, openLabel:'Debug model'});
        return files && files[0].fsPath;
    };
    context.subscriptions.push(vscode.debug.registerDebugConfigurationProvider('nilframework', {
        async resolveDebugConfiguration(folder, config) {
            config.type = 'nilframework'; config.request = config.request || 'launch';
            config.name = config.name || 'NilFramework: model';
            if (config.buildReport && !config.program) {
                try {
                    const reportPath = config.buildReport.replace('${workspaceFolder}', folder ? folder.uri.fsPath : '');
                    const artifact = project.fromBuildReport(path.resolve(reportPath));
                    if (!artifact.model && !config.target && !config.usbPort) throw new Error('A firmware build needs a configured GDB target or USB debug agent; use a model-arm report for model debugging.');
                    config.program = artifact.program; config.debugMap = config.debugMap || artifact.debugMap;
                    if (config.model === undefined) config.model = artifact.model;
                } catch (error) { vscode.window.showErrorMessage(error.message); return undefined; }
            }
            if (config.model === undefined) config.model = !config.target && !config.usbPort;
            if (!config.program) config.program = await pickElf();
            if (!config.program) return undefined;
            for (const key of ['pythonPath','gdbPath','llvmBin']) config[key] = config[key] || defaults().get(key);
            return config;
        }
    }));
    context.subscriptions.push(vscode.debug.registerDebugAdapterDescriptorFactory('nilframework', {
        createDebugAdapterDescriptor(session) {
            const bundled = path.join(context.extensionPath, 'adapter', 'adapter.py');
            const adapter = fs.existsSync(bundled) ? bundled : path.resolve(context.extensionPath, '../../debugger/adapter.py');
            return new vscode.DebugAdapterExecutable(session.configuration.pythonPath || defaults().get('pythonPath'), [adapter]);
        }
    }));
    context.subscriptions.push(vscode.commands.registerCommand('nilframework.debugModel', async () => {
        const program = await pickElf();
        if (program) await vscode.debug.startDebugging(undefined, {type:'nilframework', request:'launch', name:'NilFramework: model', model:true, program});
    }));
    context.subscriptions.push(vscode.commands.registerCommand('nilframework.detectDevices', async () => {
        if (!vscode.workspace.isTrusted) { vscode.window.showErrorMessage('Trust the workspace before detecting devices.'); return; }
        const options = {project:workbench.projectFolder()};
        try {
            const report = await devices.discover(options, workbench.command);
            if (!report.devices.length) { vscode.window.showInformationMessage('No supported ST-LINK devices found.'); return; }
            const items = report.devices.map(device => ({label:device.boardId || 'ST-LINK: unknown board', description:device.serial + (device.ports.length ? ' · '+device.ports.join(', ') : ''), detail:device.profileMatch === 'mismatch' ? 'Board differs from the configured profile' : 'Board label only; MCU compatibility has not been checked', device}));
            const choice = await vscode.window.showQuickPick(items, {placeHolder:'Select a connected device to verify; firmware will not be changed'});
            if (!choice) return;
            const selected = choice.device;
            if (selected.profileMatch === 'mismatch') throw new Error('Connected board differs from nilframework.board. No target probe was started.');
            const checked = await devices.discover({...options, verify:true, serial:selected.serial}, workbench.command);
            const device = checked.devices[0];
            if (!device || device.serial !== selected.serial || device.boardId !== selected.boardId) throw new Error('Device identity changed during verification; detect it again.');
            const state = device.mcuVerification;
            if (state.status !== 'compatible') throw new Error('MCU verification: '+state.status+(state.reason ? '\n'+state.reason : '')+'. Build profile was not changed.');
            await context.workspaceState.update('nilframework.selectedDevice', device);
            vscode.window.showInformationMessage(device.boardId+' · '+state.family+' · '+state.flashKiB+' KiB Flash · ST-LINK '+device.serial+'. MCU is compatible; exact part/package and board wiring are not verified.');
        } catch (error) { vscode.window.showErrorMessage(error.message); }
    }));
    context.subscriptions.push(vscode.commands.registerCommand('nilframework.buildProject', async () => {
        if (!vscode.workspace.isTrusted) { vscode.window.showErrorMessage('Trust the workspace before building a project.'); return; }
        try {
            if (workbench.hasProject()) { await workbench.build(); return; }
        } catch(error) { vscode.window.showErrorMessage(error.stderr||error.message); return; }
        const folder = vscode.workspace.workspaceFolders && vscode.workspace.workspaceFolders[0];
        if (!folder) { vscode.window.showErrorMessage('Open a project folder first.'); return; }
        const settings = defaults();
        let filename = settings.get('project');
        if (!filename) {
            const active = vscode.window.activeTextEditor;
            if (active && active.document.uri.fsPath.endsWith('.csproj')) filename = active.document.uri.fsPath;
            else {
                const files = await vscode.workspace.findFiles('**/*.csproj', '**/{bin,obj}/**');
                const choice = files.length === 1 ? files[0] : await vscode.window.showQuickPick(files.map(uri => ({label: vscode.workspace.asRelativePath(uri), uri})), {placeHolder:'Choose a NilFramework project'});
                if (!choice) return; filename = choice.uri ? choice.uri.fsPath : choice.fsPath;
            }
        }
        const configuration = settings.get('buildConfiguration') || 'Debug';
        const requested = settings.get('buildTarget');
        const target = requested && !['auto','model'].includes(requested) ? requested : 'model-arm';
        const selected = path.resolve(folder.uri.fsPath, filename);
        const output = settings.get('outputDirectory') || path.join(process.env.LOCALAPPDATA || os.tmpdir(), 'NilFramework', 'builds', path.basename(selected, '.csproj'), configuration, target);
        try {
            const args = project.buildArguments({sdkRoot: settings.get('sdkRoot') || path.resolve(context.extensionPath, '../..'), project:selected, output, configuration, target, board:settings.get('board'), llvmBin:settings.get('llvmBin'), dotnetPath:settings.get('dotnetPath')});
            const execution = new vscode.ProcessExecution(settings.get('pythonPath') || 'python', args, {cwd:folder.uri.fsPath});
            const task = new vscode.Task({type:'nilframework', project:selected}, folder, 'Build project', 'NilFramework', execution);
            task.group = vscode.TaskGroup.Build; await vscode.tasks.executeTask(task);
        } catch (error) { vscode.window.showErrorMessage(error.message); }
    }));
    // For tests that drive the commands: the commands report failures in the UI only.
    return {workflow: workbench};
}
function deactivate() {}
module.exports = {activate,deactivate};
