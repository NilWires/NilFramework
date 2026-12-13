"""Upload an explicit RP2350 ARM Secure UF2, with full backup and readback verification.

Invoked explicitly by the user or a VS Code process task; never chooses a device.
The current board profile is restricted to 2 MiB external flash.
"""
import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import struct
import subprocess


def validate_uf2(data):
    if not data or len(data) % 512:
        raise ValueError('Invalid UF2 length')
    count = len(data) // 512
    for n in range(count):
        block = data[n*512:(n+1)*512]
        m0, m1, flags, address, size, index, total, family = struct.unpack_from('<8I', block)
        if (m0, m1, struct.unpack_from('<I', block, 508)[0]) != (0x0a324655, 0x9e5d5157, 0x0ab16f30):
            raise ValueError('Invalid UF2 block magic')
        if flags != 0x2000 or family != 0xe48bff59:
            raise ValueError('Expected RP2350 ARM Secure UF2')
        if size != 256 or index != n or total != count or address != 0x10000000+n*256 or address+size > 0x10200000:
            raise ValueError('UF2 layout exceeds the supported 2 MiB board profile')


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ('picotool', 'uf2', 'output', 'backup-directory'):
        p.add_argument('--'+name, type=Path, required=True)
    p.add_argument('--serial', required=True, help='Exact 16-digit board serial; never auto-selected')
    a = p.parse_args()
    if not re.fullmatch(r'[0-9A-Fa-f]{16}', a.serial):
        p.error('Expected exact 16-digit board serial')
    image = a.uf2.resolve()
    data = image.read_bytes()
    validate_uf2(data)  # All image validation precedes any device operation.
    if not a.picotool.is_file():
        p.error('picotool executable does not exist')
    repo = Path(__file__).resolve().parents[1]
    directories = [a.output.resolve(), a.backup_directory.resolve()]
    if any(d.is_relative_to(repo) for d in directories):
        p.error('Evidence and backups must be outside the checkout')
    stamp = datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
    out, backup_dir = [d/stamp for d in directories]
    out.mkdir(parents=True)
    backup_dir.mkdir(parents=True)
    staged = out/'firmware.uf2'
    staged.write_bytes(data)  # A concurrent rebuild cannot change the selected image.

    def run(name, *args):
        r = subprocess.run([str(a.picotool), *map(str, args), '--ser', a.serial],
                           capture_output=True, text=True, timeout=60)
        (out/name).write_text(r.stdout+r.stderr, encoding='utf-8')
        if r.returncode:
            raise RuntimeError('picotool failed; see '+str(out/name))
        return r.stdout

    info = run('device-before.txt', 'info', '-a', '-F')
    if a.serial.lower() not in info.lower() or 'RP2350' not in info or 'QFN80' not in info or '2048K' not in info:
        raise RuntimeError('Device does not match the RP2350B / 2 MiB profile; nothing flashed')
    backup = backup_dir/'previous-full-flash.bin'
    run('backup-read-verify.txt', 'save', '-a', '-v', backup)
    if backup.stat().st_size != 2097152:
        raise RuntimeError('Full backup size does not match 2 MiB; nothing flashed')
    run('flash-write-verify.txt', 'load', '-v', staged)
    run('device-after.txt', 'info', '-a')
    report = {'completedUtc': datetime.now(timezone.utc).isoformat(), 'serial': a.serial,
              'uf2': str(image), 'stagedUf2': str(staged), 'uf2Sha256': hashlib.sha256(data).hexdigest(),
              'writeReadbackVerified': True, 'backup': {'path': str(backup), 'bytes': backup.stat().st_size,
              'sha256': hashlib.sha256(backup.read_bytes()).hexdigest(), 'readbackVerified': True}}
    (out/'flash-action.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf-8')
    run('reboot.txt', 'reboot', '-a')
    print('UPLOAD PASS: backup + flash readback verified; '+str(out/'flash-action.json'), flush=True)


if __name__ == '__main__':
    main()
