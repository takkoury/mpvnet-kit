"""Build an offline candidate using a pinned, unmodified mpv.net portable ZIP."""
import hashlib
import io
import json
from pathlib import Path
import re
import subprocess
import tempfile
import zipfile

from managed_build import source_digest, source_snapshot
from package_lib import (
    _clean_root, _safe_file, manifest_bytes, read_source_contents, release_blockers, write_package_zip,
)


DEFAULT_BACKEND = 'wpf'
DESCRIPTOR = 'tools/portable-release.json'
INNO_SCRIPT = 'src/inno-installer/setup.iss'
INNO_SOURCES = (INNO_SCRIPT, 'src/inno-installer/bridge.iss', 'src/inno-installer/wizard.iss')
INNO_LANGUAGE = 'src/inno-installer/languages/ChineseSimplified.isl'
INNO_LOCK = 'dev-tools/inno-toolchain.json'
FFMPEG_BUILD = 'licenses/optional-tools/build-ffmpeg.sh'
WEB_PLAYER = 'tools/KitWebPlayer.exe'
PLAYER_LAUNCHER = 'tools/KitPlayerLaunch.exe'


def _inno_inputs(source, iscc):
    sources = source_snapshot(source, INNO_SOURCES, 'Inno Setup script')
    lock_bytes = _safe_file(source, INNO_LOCK).read_bytes()
    lock = json.loads(lock_bytes)
    if lock['schema'] != 1 or not re.fullmatch(r'[0-9]+(?:\.[0-9]+){2}', lock['version']):
        raise ValueError('invalid Inno Setup toolchain record')
    language = _safe_file(source, INNO_LANGUAGE).read_bytes()
    if hashlib.sha256(language).hexdigest() != lock['language']['sha256']:
        raise ValueError('Inno Setup Chinese language SHA256 mismatch')

    inputs = {Path(name).name: data for name, data in sources.items()}
    inputs['ChineseSimplified.isl'] = language
    if iscc is not None:
        iscc = _clean_root(iscc)
        if iscc.name.casefold() != 'iscc.exe' or source in iscc.parents:
            raise ValueError('--iscc must name the pinned ISCC.exe outside the source checkout')
        if 'ISCC.exe' not in lock['files']:
            raise ValueError('Inno Setup toolchain record must include ISCC.exe')
        for name, digest in lock['files'].items():
            pinned = _safe_file(iscc.parent, name)
            if not pinned.is_file():
                raise ValueError('Inno Setup toolchain file missing: ' + name)
            data = pinned.read_bytes()
            if hashlib.sha256(data).hexdigest() != digest:
                raise ValueError('Inno Setup toolchain SHA256 mismatch: ' + name)
            inputs['inno/' + name] = data
    return inputs, {
        'installer_backend': 'inno-setup',
        'installer_source_sha256': source_digest(sources),
        'inno_version': lock['version'],
        'inno_toolchain_sha256': hashlib.sha256(lock_bytes).hexdigest(),
    }


def _write_tree(root, contents):
    root.mkdir(parents=True)
    for name, data in contents.items():
        path = _safe_file(root, name)
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open('xb') as handle:
            handle.write(data)


def _compile_installer(staging, inputs, version, contents, output_name, *, backend):
    payload = staging / 'payload.zip'
    with payload.open('x+b') as handle:
        write_package_zip(handle, contents)
        handle.seek(0)
        payload_hash = _stream_digest(handle)
    if backend == 'wpf':
        from standard_package import compile_installer
        exe, details = compile_installer(staging, inputs, version, contents, payload, payload_hash)
        with exe.open('rb') as handle:
            details['exe_sha256'] = _stream_digest(handle)
        return exe, details

    compile_dir = staging / 'compile'
    _write_tree(compile_dir, inputs)
    package = staging / 'package'
    _write_tree(package, contents)
    output_dir = staging / 'exe'
    output_dir.mkdir()
    definitions = {
        'PackageDir': package,
        'KitVersion': version,
        'OutputName': output_name,
        'OutputDirectory': output_dir,
        'ChineseLanguageFile': compile_dir / 'ChineseSimplified.isl',
        'PayloadFile': payload,
        'PayloadSha256': payload_hash,
    }
    compiler = compile_dir / 'inno/ISCC.exe'
    args = [str(compiler), str(compile_dir / 'setup.iss')]
    args.extend(f'/D{name}={value}' for name, value in definitions.items())
    result = subprocess.run(args, cwd=compile_dir, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, text=True, errors='replace')
    if result.returncode:
        raise ValueError('Inno Setup compilation failed:\n' + result.stdout.rstrip())
    exe = output_dir / (output_name + '.exe')
    if not exe.is_file():
        raise ValueError('Inno Setup did not create the requested installer')
    with exe.open('rb') as handle:
        if handle.read(2) != b'MZ':
            raise ValueError('Inno Setup did not create a Windows executable')
        handle.seek(0)
        exe_hash = _stream_digest(handle)
    return exe, {'payload_sha256': payload_hash, 'exe_sha256': exe_hash}


def _stream_digest(handle):
    digest = hashlib.sha256()
    for data in iter(lambda: handle.read(1024 * 1024), b''):
        digest.update(data)
    return digest.hexdigest()


def _verify_upstream(description, data):
    version = description['version']
    if (description['schema'] != 1 or description['architecture'] != 'x64'
            or not isinstance(version, str) or not re.fullmatch(r'[0-9]+(?:\.[0-9]+){3}', version)):
        raise ValueError('invalid portable release schema, version or architecture')
    name = 'mpv.net-v' + version + '-portable-x64.zip'
    archive = description['archive']
    source = 'https://github.com/mpvnet-player/mpv.net/releases/download/v' + version + '/' + name
    if archive['path'] != 'upstream/' + name or archive['source'] != source:
        raise ValueError('portable release must name the matching official x64 attachment')
    if hashlib.sha256(data).hexdigest() != archive['sha256']:
        raise ValueError('upstream archive SHA256 mismatch: ' + name)
    runtime = description['runtime']
    with zipfile.ZipFile(io.BytesIO(data)) as upstream:
        for role, filename in (('executable', 'mpvnet.exe'), ('core', 'libmpv-2.dll')):
            if runtime[role] != filename:
                raise ValueError('invalid portable runtime entry: ' + role)
            with upstream.open(filename) as handle:
                if _stream_digest(handle) != runtime[role + 'Sha256']:
                    raise ValueError('upstream runtime SHA256 mismatch: ' + filename)
    return {'path': archive['path'], 'sha256': archive['sha256'], 'component': 'upstream', 'origin': source}


def _component_attachments(description, contents):
    components = description['components']
    if set(components) != {'ffmpeg', 'python', 'deno', 'handler'}:
        raise ValueError('portable release requires FFmpeg, Python, Deno and URL Scheme Handler')

    python = components['python']['version']
    deno = components['deno']['version']
    handler = components['handler']['version']
    for version in (python, deno, handler):
        if not re.fullmatch(r'[0-9]+(?:\.[0-9]+){2}', version):
            raise ValueError('invalid optional component version')
    python_file = f'python-{python}-embed-amd64.zip'
    deno_file = 'deno-x86_64-pc-windows-msvc.zip'
    handler_file = 'url-scheme-handler.exe'
    expected = {
        'ffmpeg': ('ffmpeg.exe', FFMPEG_BUILD),
        'python': (python_file, f'https://www.python.org/ftp/python/{python}/{python_file}'),
        'deno': (deno_file, f'https://github.com/denoland/deno/releases/download/v{deno}/{deno_file}'),
        'handler': (handler_file,
                    f'https://github.com/LuckyPuppy514/url-scheme-handler/releases/download/v{handler}/{handler_file}'),
    }
    for name, (filename, origin) in expected.items():
        item = components[name]
        if item['path'] != 'upstream/' + filename or item['source'] != origin:
            raise ValueError('invalid offline attachment descriptor: ' + name)
        yield item

    ffmpeg = components['ffmpeg']
    if hashlib.sha256(contents[FFMPEG_BUILD]).hexdigest() != ffmpeg['buildScriptSha256']:
        raise ValueError('FFmpeg build script does not match the pinned binary')
    source_names = set()
    for item in description['ffmpegSources']:
        match = re.fullmatch(r'upstream/sources/([a-zA-Z0-9_.-]+\.tar\.(?:gz|xz))', item['path'])
        if not match or not item['source'].startswith('https://') or match[1].casefold() in source_names:
            raise ValueError('invalid FFmpeg corresponding source entry')
        source_names.add(match[1].casefold())
        yield item
    if len(source_names) != 5:
        raise ValueError('FFmpeg corresponding sources are incomplete')


def _read_attachment(source, spec, path):
    if source in path.parents or not path.is_file():
        raise ValueError('supply the pinned offline attachment outside the source checkout: ' + path.name)
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != spec['sha256']:
        raise ValueError('offline attachment SHA256 mismatch: ' + path.name)
    return data, {'path': spec['path'], 'sha256': spec['sha256'], 'component': 'upstream', 'origin': spec['source']}


def _check_new_path(path, source):
    if path == source or source in path.parents or path in source.parents:
        raise ValueError('build outputs must be outside the source checkout: ' + str(path))
    if path.exists():
        raise ValueError('build output already exists; preserve and choose a new path: ' + str(path))
    for parent in path.parents:
        if parent.exists() and not parent.is_dir():
            raise ValueError('build output parent must be a directory: ' + str(parent))


def build_portable_release(source, upstream, destination, output, *, resolver=None, component_dir=None,
                           iscc=None, backend=DEFAULT_BACKEND, apply=False):
    """Build a single Windows installer or an unpackaged ZIP for internal trials."""
    source, upstream = _clean_root(source), _clean_root(upstream)
    destination, output = _clean_root(destination), _clean_root(output)
    sidecar = _clean_root(Path(str(output) + '.sha256'))
    if source in upstream.parents or not upstream.is_file():
        raise ValueError('upstream ZIP must be a regular file outside the source checkout')
    executable = output.suffix.lower() == '.exe'
    if backend not in ('inno', 'wpf'):
        raise ValueError('unknown installer backend')
    if not executable and output.suffix.lower() != '.zip':
        raise ValueError('output must end in .exe (installer) or .zip (fixture)')
    for path in (destination, output, sidecar):
        _check_new_path(path, source)
    for path in (output, sidecar):
        if destination == path or destination in path.parents or path in destination.parents:
            raise ValueError('package directory and ZIP outputs must be separate')

    mapping = json.loads(_safe_file(source, 'dev-tools/package-map.json').read_text(encoding='utf-8'))
    portable = mapping['portable']
    version, contents, entries = read_source_contents(source, {
        'schema': mapping['schema'],
        'version': portable['version'],
        'files': mapping['files'] + portable['files'],
    })
    if 'Install.cmd' not in contents or DESCRIPTOR not in contents:
        raise ValueError('portable package requires Install.cmd and ' + DESCRIPTOR)
    if any(name.split('/', 1)[0].casefold() == 'upstream' for name in contents):
        raise ValueError('the upstream directory is reserved for pinned release attachments')
    installer_inputs, installer_details = {}, {}
    if executable:
        if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version) or any(int(p) > 65534 for p in version.split('.')):
            raise ValueError('the installer needs a three-part numeric Windows file version')
        if backend == 'wpf':
            if iscc is not None:
                raise ValueError('--iscc requires --backend inno for the legacy installer')
            from standard_package import installer_inputs as wpf_inputs
            installer_inputs, installer_details = wpf_inputs(source)
        else:
            installer_inputs, installer_details = _inno_inputs(source, iscc)
            if apply and iscc is None:
                raise ValueError('building an EXE requires --iscc with the pinned ISCC.exe')
    upstream_data = upstream.read_bytes()
    description = json.loads(contents[DESCRIPTOR])
    if executable and backend == 'wpf' and 'components' not in description:
        raise ValueError('the WPF installer requires all pinned offline components')
    entry = _verify_upstream(description, upstream_data)
    spec = description['resolver']
    official_url = f"https://github.com/yt-dlp/yt-dlp/releases/download/{spec['version']}/yt-dlp.exe"
    if (not re.fullmatch(r'[0-9]{4}\.[0-9]{2}\.[0-9]{2}(?:\.[0-9]+)?', spec['version'])
            or spec['path'] != 'upstream/yt-dlp.exe' or spec['source'] != official_url):
        raise ValueError('invalid yt-dlp release descriptor')
    resolver = _clean_root(resolver if resolver is not None else upstream.with_name('yt-dlp.exe'))
    if source in resolver.parents or not resolver.is_file():
        raise ValueError('supply the official yt-dlp.exe beside the upstream ZIP or with --yt-dlp')
    resolver_data = resolver.read_bytes()
    if hashlib.sha256(resolver_data).hexdigest() != spec['sha256']:
        raise ValueError('yt-dlp SHA256 mismatch')
    entries.append({'path': spec['path'], 'sha256': spec['sha256'], 'component': 'upstream', 'origin': official_url})
    contents[spec['path']] = resolver_data
    entries.append(entry)
    contents[entry['path']] = upstream_data
    if 'components' in description:
        import player_launch_build
        import web_player_build
        player_hash = description['runtime']['executableSha256']
        web_player_build.verify(source, contents[WEB_PLAYER], player_hash)
        player_launch_build.verify(source, contents[PLAYER_LAUNCHER], player_hash)
        input_dir = _clean_root(component_dir if component_dir is not None else upstream.parent)
        for item in _component_attachments(description, contents):
            attachment = _safe_file(input_dir, item['path'].rsplit('/', 1)[-1])
            data, attachment_entry = _read_attachment(source, item, attachment)
            entries.append(attachment_entry)
            contents[item['path']] = data
        # The Handler needs this DLL even when the user skips Python.
        components = description['components']
        with zipfile.ZipFile(io.BytesIO(contents[components['python']['path']])) as archive:
            runtime = archive.read('vcruntime140.dll')
        if hashlib.sha256(runtime).hexdigest() != components['handler']['runtimeSha256']:
            raise ValueError('URL Scheme Handler runtime SHA256 mismatch')
    contents['manifest.json'] = manifest = manifest_bytes(version, entries)
    blockers = release_blockers(contents, entries)
    if blockers:
        raise ValueError('portable release blocked: ' + '; '.join(blockers))
    report = {
        'version': version, 'file_count': len(contents),
        'manifest_sha256': hashlib.sha256(manifest).hexdigest(),
        'upstream_sha256': entry['sha256'], 'destination': str(destination), 'output': str(output),
        'dry_run': not apply,
        **installer_details,
    }
    if not apply:
        return report

    output.parent.mkdir(parents=True, exist_ok=True)
    if executable:
        # Materialize the checked payload in an isolated directory. A compiler failure
        # leaves the requested package tree, EXE and checksum absent.
        with tempfile.TemporaryDirectory(prefix='mpvnet-compile-', dir=output.parent) as work:
            exe, details = _compile_installer(Path(work), installer_inputs, version, contents, output.stem,
                                              backend=backend)
            _write_tree(destination, contents)
            # The same parent volume supports exclusive publication using Windows rename.
            exe.rename(output)
        report.update(details)
        checksum = report['exe_sha256']
    else:
        _write_tree(destination, contents)
        with output.open('x+b') as handle:
            write_package_zip(handle, contents)
            handle.seek(0)
            checksum = report['zip_sha256'] = _stream_digest(handle)
    with sidecar.open('x', encoding='utf-8', newline='\n') as handle:
        handle.write(checksum + '  ' + output.name + '\n')
    return report
