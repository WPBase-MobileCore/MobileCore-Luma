#!/usr/bin/env python3
"""Offline contract checks for Luma Windows CI; does not claim a Windows build ran."""
from __future__ import annotations

import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

import yaml

ROOT = Path(__file__).resolve().parents[2]
WORKFLOWS = ROOT / '.github' / 'workflows'
CI = ROOT / 'scripts' / 'ci'


def fail(message: str) -> None:
    raise AssertionError(message)


def load(name: str) -> dict:
    path = WORKFLOWS / name
    if not path.is_file():
        fail(f'Missing workflow: {path}')
    with path.open(encoding='utf-8') as handle:
        data = yaml.load(handle, Loader=yaml.BaseLoader)
    if not isinstance(data, dict):
        fail(f'Workflow is not a mapping: {path}')
    return data


def run_python(script: str, env: dict[str, str], should_pass: bool = True) -> str:
    with tempfile.TemporaryDirectory(prefix='luma-ci-contract-') as directory:
        output = Path(directory) / 'output'
        output.touch()
        process = subprocess.run(
            [sys.executable, '-c', script],
            cwd=ROOT,
            env={**os.environ, **env, 'GITHUB_OUTPUT': str(output)},
            text=True,
            capture_output=True,
        )
        if should_pass and process.returncode != 0:
            fail(f'Embedded workflow Python failed: {process.stderr}')
        if not should_pass and process.returncode == 0:
            fail('Invalid release input was unexpectedly accepted')
        return output.read_text(encoding='utf-8')


def main() -> int:
    ci = load('windows-ci.yml')
    wp81 = load('windows-wp81-ci.yml')
    package = load('windows-package.yml')
    release = load('windows-release.yml')
    expected_permissions = {'contents': 'read', 'actions': 'read'}
    assert package['permissions'] == expected_permissions
    assert release['permissions'] == expected_permissions
    all_ci_yaml = yaml.dump({'ci': ci, 'wp81': wp81, 'package': package})
    if 'available_labels' in all_ci_yaml or 'self-hosted' in all_ci_yaml:
        fail('CI must not query or require self-hosted runner labels')
    if ci['jobs']['uwp'].get('uses') != './.github/workflows/windows-package.yml' or ci['jobs']['uwp']['with']['runtime'] != 'UWP':
        fail('UWP CI must call the shared package builder independently')
    if wp81['jobs']['wp81'].get('uses') != './.github/workflows/windows-package.yml' or wp81['jobs']['wp81']['with']['runtime'] != 'WP81':
        fail('WP81 CI must call the shared package builder independently')
    assert package['jobs']['build']['strategy']['fail-fast'] == 'false'
    build_yaml = yaml.dump(package['jobs']['build'])
    assert 'runs-on: ${{ matrix.runner }}' in build_yaml
    assert 'NuGet/setup-nuget@v2' in build_yaml
    for workflow in (ci, wp81, package, release):
        for job in workflow['jobs'].values():
            for step in job.get('steps', []):
                if str(step.get('uses', '')).startswith('actions/checkout@'):
                    if step.get('with', {}).get('submodules') != 'recursive':
                        fail('Every checkout must recursively initialize the pinned SDK submodule')
    assert 'actions/cache@v4' in build_yaml
    assert 'actions/upload-artifact@v4' in build_yaml
    assert 'always()' in yaml.dump(package['jobs']['build']['steps'])
    assert 'secrets' not in package.get('on', {}).get('workflow_call', {})

    matrix_step = package['jobs']['prepare']['steps'][1]
    matrix_script = matrix_step['run']
    for runtime in ('WP81', 'UWP'):
        filtered = json.loads(run_python(matrix_script, {'RUNTIME_FILTER': runtime}).removeprefix('matrix='))['include']
        if {(row['target'], row['arch']) for row in filtered} != {(runtime, 'ARM'), (runtime, 'x86')} or len(filtered) != 2:
            fail(f'Runtime matrix failed for {runtime}')
        for row in filtered:
            if row['runner'] != 'windows-2022':
                fail(f'Unexpected runner contract: {row}')
            expected_project = ('src/LumiaLightroom/LumiaLightroom.csproj' if runtime == 'WP81'
                                else 'src/LumiaLightroom.Win10M/LumiaLightroom.Win10M.csproj')
            if row['project'] != expected_project:
                fail(f'Unexpected project mapping: {row}')
    run_python(matrix_script, {'RUNTIME_FILTER': 'invalid'}, should_pass=False)
    run_python(matrix_script, {'RUNTIME_FILTER': 'all'}, should_pass=False)

    release_step = release['jobs']['prepare']['steps'][0]
    release_script = release_step['run']
    for runtime, prefix, version in (('UWP', 'uwp-v', '0.3.18.4'), ('WP81', 'wp81-v', '0.3.18.7')):
        tag = prefix + version
        outputs = run_python(release_script, {
            'EVENT_NAME': 'push', 'RUNTIME_INPUT': '', 'TAG_INPUT': '',
            'GITHUB_REF_NAME': tag, 'GITHUB_REF': 'refs/tags/' + tag,
        })
        if outputs != f'runtime={runtime}\ntag={tag}\n':
            fail(f'Release tag parsing failed for {tag}: {outputs!r}')
    run_python(release_script, {
        'EVENT_NAME': 'workflow_dispatch', 'RUNTIME_INPUT': 'UWP', 'TAG_INPUT': 'uwp-v0.3.18.4',
        'GITHUB_REF': 'refs/heads/main',
    }, should_pass=False)
    run_python(release_script, {
        'EVENT_NAME': 'push', 'RUNTIME_INPUT': '', 'TAG_INPUT': '',
        'GITHUB_REF_NAME': 'v0.3.18.4', 'GITHUB_REF': 'refs/tags/v0.3.18.4',
    }, should_pass=False)

    sign = release['jobs']['sign']
    if sign['environment'] != 'release' or sign['permissions'] != {'contents': 'write'}:
        fail('Signing/publishing must be isolated in the protected release environment')
    preflight = release['jobs'].get('preflight', {})
    if preflight.get('environment') != 'release' or 'preflight' not in release['jobs']['build'].get('needs', []):
        fail('Release must validate signing secrets in the protected environment before building')
    if release['jobs']['build'].get('uses') != './.github/workflows/windows-package.yml':
        fail('Release must build through the shared unsigned package builder')
    release_yaml = yaml.dump(release)
    for required in ('UWP_PFX_BASE64', 'UWP_PFX_PASSWORD', 'environment: release', 'Require Store-provided signing secrets'):
        if required not in release_yaml:
            fail(f'Release workflow is missing {required}')
    publishing_script = (CI / 'Publish-Release.ps1').read_text(encoding='utf-8')
    if '--verify-tag' not in publishing_script:
        fail('Release publisher does not verify the tag')
    signing_script = (CI / 'Sign-ReleasePackages.ps1').read_text(encoding='utf-8')
    for required in ('SHA256SUMS.txt', 'release-report.json', 'Get-AuthenticodeSignature',
                     'verification.sourceCommit', 'NotBefore', 'NotAfter', '1.3.6.1.5.5.7.3.3',
                     'TimeStamperCertificate', '/tw', 'timestampSubject'):
        if required not in signing_script:
            fail(f'Signing script is missing {required}')
    contract_script = (CI / 'Package-Contract.ps1').read_text(encoding='utf-8')
    for required in ('PackageDependency', 'satisfiedDependencies', 'publisher -ieq $requiredPublisher',
                     'versionValue -ge $requiredVersion', 'platformFrameworkDependencies',
                     'Microsoft\\.(NET\\.Native\\.(Framework|Runtime)|VCLibs)\\.'):
        if required not in contract_script:
            fail(f'Package dependency validation is missing {required}')
    if 'satisfiedDependencies = $satisfiedDependencies' not in (CI / 'Build-WindowsPackage.ps1').read_text(encoding='utf-8'):
        fail('verification.json does not record satisfied dependencies')

    for name in ('Package-Contract.ps1', 'Build-WindowsPackage.ps1',
                 'Write-BuildReport.ps1', 'Sign-ReleasePackages.ps1', 'Publish-Release.ps1'):
        if not (CI / name).is_file():
            fail(f'Missing CI script: {name}')
    for path in [*WORKFLOWS.glob('*.yml'), *CI.glob('*.ps1')]:
        text = path.read_text(encoding='utf-8')
        if re.search(r'BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY', text):
            fail(f'Private key material found in {path}')
        if path.suffix == '.ps1':
            if text.count('{') != text.count('}'):
                fail(f'Unbalanced braces in {path}; run PowerShell parser validation on Windows')
            if text.count('(') != text.count(')'):
                fail(f'Unbalanced parentheses in {path}; run PowerShell parser validation on Windows')

    print('PASS: independent UWP/WP81 hosted workflows, two-entry matrices, release tag parser, protected signing boundary.')
    print('NOT RUN: PowerShell parse, Windows restore/build, APPX checks, signing and device validation (Linux/offline environment).')
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (AssertionError, KeyError, ValueError, json.JSONDecodeError) as error:
        print(f'FAIL: {error}', file=sys.stderr)
        sys.exit(1)
