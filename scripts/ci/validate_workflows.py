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
    release = load('windows-release.yml')
    expected_permissions = {'contents': 'read', 'actions': 'read'}
    assert ci['permissions'] == expected_permissions
    assert release['permissions'] == expected_permissions
    if 'WP81-2015' in yaml.dump(ci) or 'WP81-2015' in (CI / 'Package-Contract.ps1').read_text(encoding='utf-8'):
        fail('WP81 must use the organization-approved legacy runner label')
    if 'available_labels' not in ci['jobs']['runners']['steps'][0]['run']:
        fail('Missing explicit runner-label existence preflight')
    assert ci['jobs']['build']['strategy']['fail-fast'] == 'false'
    build_yaml = yaml.dump(ci['jobs']['build'])
    assert 'windows-2022' not in build_yaml and 'windows-latest' not in build_yaml
    assert 'self-hosted' in yaml.dump(ci['jobs']['prepare'])
    assert 'legacy' in yaml.dump(ci['jobs']['prepare']) and 'UWP-2017' in yaml.dump(ci['jobs']['prepare'])
    assert 'NuGet/setup-nuget@v2' in build_yaml
    for workflow in (ci, release):
        for job in workflow['jobs'].values():
            for step in job.get('steps', []):
                if str(step.get('uses', '')).startswith('actions/checkout@'):
                    if step.get('with', {}).get('submodules') != 'recursive':
                        fail('Every checkout must recursively initialize the pinned SDK submodule')
    assert 'actions/cache@v4' in build_yaml
    assert 'actions/upload-artifact@v4' in build_yaml
    assert 'always()' in yaml.dump(ci['jobs']['build']['steps'])
    assert 'secrets' not in ci.get('on', {}).get('workflow_call', {})

    matrix_step = ci['jobs']['prepare']['steps'][1]
    matrix_script = matrix_step['run']
    matrix_text = run_python(matrix_script, {'RUNTIME_FILTER': 'all'})
    matrix = json.loads(matrix_text.removeprefix('matrix='))['include']
    actual = {(row['target'], row['arch']) for row in matrix}
    expected = {(runtime, arch) for runtime in ('WP81', 'UWP') for arch in ('ARM', 'x86')}
    if actual != expected or len(matrix) != 4:
        fail(f'Expected four independent matrix entries, got {actual}')
    for row in matrix:
        required = 'legacy' if row['target'] == 'WP81' else 'UWP-2017'
        if json.loads(row['runner']) != ['self-hosted', 'Windows', required]:
            fail(f'Unexpected runner contract: {row}')
        if row['project'] != (
            'src/LumiaLightroom/LumiaLightroom.csproj' if row['target'] == 'WP81'
            else 'src/LumiaLightroom.Win10M/LumiaLightroom.Win10M.csproj'
        ):
            fail(f'Unexpected project mapping: {row}')
    for runtime in ('WP81', 'UWP'):
        filtered = json.loads(run_python(matrix_script, {'RUNTIME_FILTER': runtime}).removeprefix('matrix='))['include']
        if {(row['target'], row['arch']) for row in filtered} != {(runtime, 'ARM'), (runtime, 'x86')}:
            fail(f'Runtime filter failed for {runtime}')
    run_python(matrix_script, {'RUNTIME_FILTER': 'invalid'}, should_pass=False)

    release_step = release['jobs']['prepare']['steps'][0]
    release_script = release_step['run']
    for runtime, prefix, version in (('UWP', 'uwp-v', '0.3.18.3'), ('WP81', 'wp81-v', '0.3.18.7')):
        tag = prefix + version
        outputs = run_python(release_script, {
            'EVENT_NAME': 'push', 'RUNTIME_INPUT': '', 'TAG_INPUT': '',
            'GITHUB_REF_NAME': tag, 'GITHUB_REF': 'refs/tags/' + tag,
        })
        if outputs != f'runtime={runtime}\ntag={tag}\n':
            fail(f'Release tag parsing failed for {tag}: {outputs!r}')
    run_python(release_script, {
        'EVENT_NAME': 'workflow_dispatch', 'RUNTIME_INPUT': 'UWP', 'TAG_INPUT': 'uwp-v0.3.18.3',
        'GITHUB_REF': 'refs/heads/main',
    }, should_pass=False)
    run_python(release_script, {
        'EVENT_NAME': 'push', 'RUNTIME_INPUT': '', 'TAG_INPUT': '',
        'GITHUB_REF_NAME': 'v0.3.18.3', 'GITHUB_REF': 'refs/tags/v0.3.18.3',
    }, should_pass=False)

    sign = release['jobs']['sign']
    if sign['environment'] != 'release' or sign['permissions'] != {'contents': 'write'}:
        fail('Signing/publishing must be isolated in the protected release environment')
    preflight = release['jobs'].get('preflight', {})
    if preflight.get('environment') != 'release' or 'preflight' not in release['jobs']['build'].get('needs', []):
        fail('Release must validate signing secrets in the protected environment before building')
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
                     'versionValue -ge $requiredVersion', 'no implicit OS-framework allowlist'):
        if required not in contract_script:
            fail(f'Package dependency validation is missing {required}')
    if 'satisfiedDependencies = $satisfiedDependencies' not in (CI / 'Build-WindowsPackage.ps1').read_text(encoding='utf-8'):
        fail('verification.json does not record satisfied dependencies')

    for name in ('Assert-Runner.ps1', 'Package-Contract.ps1', 'Build-WindowsPackage.ps1',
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

    print('PASS: workflow contracts, four-entry matrix, runner selection, release tag parser, protected signing boundary.')
    print('NOT RUN: PowerShell parse, Windows restore/build, APPX checks, signing and device validation (Linux/offline environment).')
    return 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (AssertionError, KeyError, ValueError, json.JSONDecodeError) as error:
        print(f'FAIL: {error}', file=sys.stderr)
        sys.exit(1)
