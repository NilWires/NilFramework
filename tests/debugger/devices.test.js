'use strict';
const assert = require('assert');
const devices = require('../../editors/vscode/devices');
(async () => {
    const calls=[];
    const probe={transport:'stlink-swd',serial:'AABBCCDD',mcuVerification:{status:'chip-mismatch'}};
    const command=async args=>{calls.push(args);return {format:1,devices:[probe,{transport:'serial',serial:'AABBCCDD'},{transport:'uf2',serial:'X'}]};};
    // Listing is passive and shows probes only.
    let report=await devices.discover({project:'D:/App'},command);
    assert.deepStrictEqual(calls.pop(),['detect','--project','D:/App']);assert.deepStrictEqual(report.devices,[probe]);
    await devices.discover({},command);assert.deepStrictEqual(calls.pop(),['detect']);
    // Verification names one probe, and its result is passed on whatever it says.
    report=await devices.discover({project:'D:/App',verify:true,serial:'AABBCCDD'},command);
    assert.deepStrictEqual(calls.pop(),['detect','--project','D:/App','--serial','AABBCCDD','--connection','stlink-swd','--verify']);
    assert.strictEqual(report.devices[0].mcuVerification.status,'chip-mismatch');
    await assert.rejects(()=>devices.discover({project:'D:/App',verify:true},command),/Select a device/);
    await assert.rejects(()=>devices.discover({verify:true,serial:'AABBCCDD'},command),/Open a NilFramework device project/);
    assert.strictEqual(calls.length,0,'Nothing is asked when the request is refused');
    await assert.rejects(()=>devices.discover({},async()=>{throw new Error('timeout');}),/timeout/);
    assert.throws(()=>devices.decode({format:2,devices:[]}),/Unsupported/);
    console.log('PASS probe listing and chip check through the device tool: arguments, refusals, failure propagation and response validation');
})().catch(e=>{console.error(e);process.exitCode=1;});
