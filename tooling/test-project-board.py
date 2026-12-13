"""Reject stale/tampered generated board inputs before invoking native tools."""
import argparse
import json
from pathlib import Path
from board_profiles import REPO, ProfileError, generate
from project_board import validated_directory


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    output = args.output.resolve()
    if output.is_relative_to(REPO):
        parser.error('Outputs must stay outside checkout')
    if output.exists() and any(output.iterdir()):
        parser.error('Use a new/empty output directory')
    output.mkdir(parents=True, exist_ok=True)
    directory = output / 'board'
    manifest = generate('olimex-rp2350-pico2-xl', directory)
    baseline = validated_directory(directory)
    assert baseline['chip'] == 'RP2350' and baseline['package'] == 'B'
    checks = ['valid Olimex RP2350B profile']

    def rejected(label):
        try:
            validated_directory(directory)
        except ProfileError as error:
            checks.append({'rejected': label, 'diagnostic': str(error)})
        else:
            raise AssertionError('Accepted ' + label)

    for name in manifest['files']:
        path = directory / name
        original = path.read_bytes()
        try:
            path.write_bytes(original + b'\n/* stale input */\n')
            rejected('modified ' + name)
        finally:
            path.write_bytes(original)

    path = directory / 'board.manifest.json'
    original = path.read_bytes()
    for label, change in [
        ('wrong board ID', lambda data: data.update(boardId='another-board')),
        ('stale generator', lambda data: data.update(generatorSha256='0' * 64)),
        ('stale chip data', lambda data: data.update(chipSha256='0' * 64)),
        ('wrong pin claims', lambda data: data.update(claims={})),
        ('unknown schema', lambda data: data.update(schemaVersion=2)),
        ('missing file hash', lambda data: data['files'].pop('board_config.c')),
        ('unlisted file hash', lambda data: data['files'].update({'Board.cs': '0' * 64})),
        ('wrong file hash', lambda data: data['files'].update({'board.cmake': '0' * 64})),
        ('conflicting embedded profile', lambda data: data['profile']['gpio'].update({'Collision': 25})),
    ]:
        data = json.loads(original)
        change(data)
        try:
            path.write_text(json.dumps(data), encoding='utf-8')
            rejected(label)
        finally:
            path.write_bytes(original)
    assert validated_directory(directory) == baseline
    report = {'result': 'pass', 'hardwareValidated': False, 'checks': checks}
    (output / 'report.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print('PASS generated board identity, content, file set and pin conflicts')


if __name__ == '__main__':
    main()
