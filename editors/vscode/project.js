'use strict';
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

function buildArguments(options) {
    const tool = path.join(options.sdkRoot, 'tooling', 'build-native-project.py');
    if (!fs.existsSync(tool)) throw new Error('Set nilframework.sdkRoot to the installed NilFramework SDK directory.');
    if (!fs.existsSync(options.project) || path.extname(options.project).toLowerCase() !== '.csproj') throw new Error('Select a C# project file.');
    if (!['Debug', 'Release'].includes(options.configuration)) throw new Error('Unsupported build configuration.');
    if (!['model-arm', 'model-host', 'rp2350'].includes(options.target)) throw new Error('Unsupported project SDK target.');
    const args = [tool, '--project', options.project, '--output', options.output, '--configuration', options.configuration, '--target', options.target];
    for (const [key, option] of [['board', '--board'], ['llvmBin', '--llvm-bin'], ['dotnetPath', '--dotnet']]) if (options[key]) args.push(option, options[key]);
    return args;
}
function fromBuildReport(filename) {
    const report = JSON.parse(fs.readFileSync(filename, 'utf8'));
    if (report.result !== 'pass' || !['model-arm', 'rp2350'].includes(report.target)) throw new Error('Debugging requires a successful ARM model or RP2350 build report.');
    if (typeof report.artifact !== 'string' || !/^[0-9a-f]{64}$/i.test(report.artifactSha256 || '')) throw new Error('Build report has no verified artifact identity.');
    const program = path.resolve(path.dirname(filename), report.artifact);
    const bytes = fs.readFileSync(program);
    if (path.extname(program).toLowerCase() !== '.elf' || !bytes.subarray(0,4).equals(Buffer.from([0x7f,0x45,0x4c,0x46])) || crypto.createHash('sha256').update(bytes).digest('hex') !== report.artifactSha256.toLowerCase()) throw new Error('ELF does not match the build report; rebuild before debugging.');
    const mapping = program.slice(0, -4) + '.nilframework.json';
    return {program, debugMap: fs.existsSync(mapping) ? mapping : undefined, model: report.target === 'model-arm'};
}
module.exports = {buildArguments, fromBuildReport};
