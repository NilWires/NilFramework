'use strict';
// ST-LINK probes and the read-only chip check, from the device tool.
// `command(args)` runs one device-tool command and returns its JSON result.
async function discover(options, command) {
    const base = ['detect', ...(options.project ? ['--project', options.project] : [])];
    if (!options.verify) return decode(await command(base));
    if (!options.serial) throw new Error('Select a device before verifying its MCU.');
    // The chip is compared with the board of a project; without one there is nothing to compare with.
    if (!options.project) throw new Error('Open a NilFramework device project before verifying a device.');
    return decode(await command([...base, '--serial', options.serial, '--connection', 'stlink-swd', '--verify']));
}
function decode(report) {
    if (!report || report.format !== 1 || !Array.isArray(report.devices)) throw new Error('Unsupported device discovery response.');
    return {...report, devices: report.devices.filter(device => device.transport === 'stlink-swd')};
}
module.exports = {discover, decode};
