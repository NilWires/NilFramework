"""Exercise installed catalog fetching/restoration with real Git and no public server.

A process-local Git URL rewrite supplies a local fixture for the fetch phase.
The offline phase forbids HTTPS transport, so an accidental remote fetch fails.
No device discovery, firmware, host Git settings or existing directories change.
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sdk', required=True, type=Path)
    parser.add_argument('--dotnet', required=True)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    sdk, out = args.sdk.resolve(), args.output.resolve()
    repo = Path(__file__).resolve().parents[1]
    if out.exists() or out.is_relative_to(repo) or out.is_relative_to(sdk):
        parser.error('Use a new external output directory')
    out.mkdir(parents=True)
    env = {**os.environ, 'NILFRAMEWORK_ROOT': str(sdk),
           'NILFRAMEWORK_CACHE': str(out / 'cache'), 'GIT_TERMINAL_PROMPT': '0', 'GCM_INTERACTIVE': 'Never'}
    report = {'result': 'running', 'hardwareAccessed': False, 'checks': []}

    def run(command, name, environment=env, success=True):
        result = subprocess.run(list(map(str, command)), env=environment,
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=120)
        (out / (name + '.stdout')).write_bytes(result.stdout)
        (out / (name + '.stderr')).write_bytes(result.stderr)
        if (result.returncode == 0) != success:
            raise AssertionError(name + ': ' + result.stderr.decode(errors='replace')[-1600:])
        return result.stdout.decode('utf-8-sig').strip()

    device = [args.dotnet, sdk / 'tools/device-tool/nilframework-device.dll']
    try:
        fixture = out / 'remote'
        shutil.copytree(sdk / 'boards/registry', fixture / 'boards/registry')
        run(['git', 'init', fixture], 'git-init')
        run(['git', '-C', fixture, 'add', 'boards'], 'git-add')
        identity = ['-c', 'user.name=NilFramework acceptance', '-c', 'user.email=acceptance@example.invalid']
        run(['git', '-C', fixture, *identity, 'commit', '-m', 'Catalog A'], 'git-commit-a')
        commit = run(['git', '-C', fixture, 'rev-parse', 'HEAD'], 'git-head-a')
        (fixture / 'README.md').write_text('Catalog refresh fixture B\n', encoding='utf-8')
        run(['git', '-C', fixture, 'add', 'README.md'], 'git-add-b')
        run(['git', '-C', fixture, *identity, 'commit', '-m', 'Catalog B'], 'git-commit-b')
        head = run(['git', '-C', fixture, 'rev-parse', 'HEAD'], 'git-head-b')
        url = 'https://catalog.invalid/NilFramework.git'
        env.update(GIT_CONFIG_COUNT='1', GIT_CONFIG_KEY_0='url.' + fixture.as_uri() + '/.insteadOf', GIT_CONFIG_VALUE_0=url)
        fetch = ['registry-fetch', '--registry-url', url, '--registry-commit', commit]
        fetched = json.loads(run([*device, *fetch], 'fetch-a'))
        project = out / 'CatalogApp'
        run([*device, 'create', '--board', 'nucleo-g491re', '--name', 'CatalogApp', '--output', project,
             '--registry-url', url, '--registry-commit', commit], 'create')
        lock_file = project / 'nilframework.device.json'
        lock = lock_file.read_bytes()
        assert json.loads(lock)['registry']['commit'] == commit
        run([*device, 'registry-fetch', '--registry-url', url, '--registry-commit', head], 'refresh-b')
        assert lock_file.read_bytes() == lock
        report['checks'].append('real Git subtree fetch, project lock and refresh immutability')

        offline = {**env, 'GIT_CONFIG_KEY_0': 'protocol.https.allow', 'GIT_CONFIG_VALUE_0': 'never'}
        # A real Git fetch must fail under this environment; the SDK cache must succeed.
        run(['git', 'ls-remote', url, 'HEAD'], 'offline-guard', offline, success=False)
        run([*device, *fetch], 'offline-fetch', offline)
        # A second cache with registry data but no profile cache must restore from the pinned registry.
        restored = out / 'restored-cache'
        shutil.copytree(out / 'cache/registries', restored / 'registries')
        offline['NILFRAMEWORK_CACHE'] = str(restored)
        pinout = json.loads(run([*device, 'pinout', '--project', project], 'offline-restore', offline))
        assert pinout['board'] == 'nucleo-g491re' and lock_file.read_bytes() == lock
        report['checks'].append('offline cached fetch and missing profile restoration with HTTPS forbidden')
        # Corrupt only this test's cached file, then ensure the SDK refuses it.
        offline['NILFRAMEWORK_CACHE'] = str(out / 'cache')
        (Path(fetched['catalog']) / 'index.json').write_text('{}', encoding='utf-8')
        run([*device, *fetch], 'corrupt-cache', offline, success=False)
        assert 'Registry cache was modified' in (out / 'corrupt-cache.stderr').read_text(encoding='utf-8-sig')
        report['checks'].append('tampered registry cache rejected')
        report.update(result='pass', pinnedCommit=commit, availableCommit=head)
    except Exception as error:
        report.update(result='fail', error=str(error))
        raise
    finally:
        (out / 'report.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print('PASS real Git catalog fetch, immutable locks, offline restore and corruption refusal')


if __name__ == '__main__':
    main()
