'use strict';
// Hardware opt-in: the runner supplies one explicit serial/image/task configuration.
const vscode = require('vscode');
const assert = require('assert');
const fs = require('fs');

async function run() {
    const config = JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_VSCODE_UPLOAD_CONFIG, 'utf8'));
    assert(config.serial && config.uf2 && config.command && Array.isArray(config.args));
    const task = new vscode.Task({type:'process'}, vscode.TaskScope.Workspace,
        'NilFramework: Upload RP2350 USB', 'NilFramework', new vscode.ProcessExecution(config.command, config.args));
    let execution;
    const ended = new Promise((resolve, reject) => {
        const timer = setTimeout(() => { subscription.dispose(); reject(new Error('Upload task timed out')); }, 90000);
        const subscription = vscode.tasks.onDidEndTaskProcess(event => {
            if(event.execution !== execution) return;
            clearTimeout(timer); subscription.dispose(); resolve(event.exitCode);
        });
    });
    execution = await vscode.tasks.executeTask(task);
    const exitCode = await ended;
    assert.strictEqual(exitCode, 0, 'Explicit USB upload task failed');
    fs.writeFileSync(config.report, JSON.stringify({result:'pass', vscodeVersion:vscode.version,
        scope:'VS Code process task -> explicit picotool USB upload; no SWD debugging claim',
        serial:config.serial, uf2:config.uf2, taskExitCode:exitCode}, null, 2));
}
module.exports = {run};
