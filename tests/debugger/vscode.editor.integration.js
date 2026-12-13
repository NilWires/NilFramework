'use strict';
const vscode=require('vscode');
const assert=require('assert');
const fs=require('fs');
async function run() {
    const o=JSON.parse(fs.readFileSync(process.env.NILFRAMEWORK_VSCODE_TEST_CONFIG,'utf8'));
    assert.strictEqual(vscode.workspace.getConfiguration('debug').get('allowBreakpointsEverywhere'),false);
    const document=await vscode.workspace.openTextDocument(o.source);
    assert.strictEqual(document.languageId,'csharp');
    const editor=await vscode.window.showTextDocument(document);
    editor.selection=new vscode.Selection(6,0,6,0);
    try {
        await vscode.commands.executeCommand('editor.debug.action.toggleBreakpoint');
        const bp=vscode.debug.breakpoints.find(b=>b instanceof vscode.SourceBreakpoint && b.location.uri.toString()===document.uri.toString() && b.location.range.start.line===6);
        assert(bp,'F9/editor toggle did not create a C# breakpoint without another C# debugger');
        await vscode.commands.executeCommand('editor.debug.action.toggleBreakpoint');
        assert(!vscode.debug.breakpoints.some(b=>b.id===bp.id),'F9/editor toggle did not remove the breakpoint');
        fs.writeFileSync(o.report,JSON.stringify({result:'pass',vscodeVersion:vscode.version,hardwareValidated:false,checks:['built-in C# language','allowBreakpointsEverywhere=false','editor F9 command creates breakpoint','editor F9 command removes breakpoint','no external C# debugger required']},null,2));
    } finally {
        vscode.debug.removeBreakpoints(vscode.debug.breakpoints.filter(b=>b instanceof vscode.SourceBreakpoint && b.location.uri.toString()===document.uri.toString()));
    }
}
module.exports={run};
