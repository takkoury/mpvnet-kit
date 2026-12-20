"""Archive only an untouched, fully provisioned native portable installation.

The trusted inputs are the offline EXE, its independent build report and the
checkout's pinned attachment record. Never let a local receipt select ZIP files.
"""
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import tempfile
import zipfile

from dev_paths import is_link_or_reparse
from package_lib import _clean_root, _digest, _register_path, _relative, _safe_file
from portable_release import DESCRIPTOR, FFMPEG_BUILD, _check_new_path, _component_attachments, _stream_digest
from standard_package import FOOTER, MAGIC


ROOT = 'mpvnet-kit'
CONFIG = 'player/portable_config/'
IDENTITY = CONFIG + '.mpvnet-kit-install.json'
MAINTENANCE = 'mpvnet-kit.exe'
RECORD = '.mpvnet-kit/installation.json'
# Persisted component IDs from Installation.cs. The public portable ZIP
# includes only these four parts.
PART_BASE = 0
PART_FFMPEG = 1
PART_PYTHON = 2
PART_ONLINE = 3
OPTIONS = {
    'Ffmpeg': True, 'Python': True, 'Online': True,
    'Audio': False, 'Video': False, 'Playlists': False, 'Register': False,
    'Desktop': False, 'StartMenu': False, 'Bilibili': False, 'YouTube': False, 'Web': False,
}
GUIDE = """mpvnet-kit 便携版（Windows x64）

请把 mpvnet-kit 完整解压到专用、可写的空文件夹，便携版目录的完整路径不超过 112 个字符。
双击 mpvnet.exe 开始播放。如果环境变量 MPVNET_HOME 指向其他有效目录，播放器会优先读取那里的配置。

移动前请退出播放器和维护程序，连同 portable_config 和 .mpvnet-kit 一起移动整个文件夹。
更新时请运行新版完整安装包（EXE），点“便携安装…”，选择本文件夹。请勿覆盖解压新版 ZIP。

双击 mpvnet-kit.exe 管理组件、检查与修复或移除便携版。添加组件或补齐文件需要同版本的完整安装包。
默认未关联网页。需要时，在“管理组件”中勾选“从网页打开 mpv.net”，再按“网页播放指南”设置浏览器。
开启关联后如需移动，请在新位置重新关联。换电脑前，建议先在原电脑取消关联。

本说明和 upstream/sources/ 下的 FFmpeg 及其依赖源码随 ZIP 提供，移除便携版后仍会保留。
"""


def _payload(installer, helper, report):
    if (installer.suffix.lower() != '.exe' or report['installer_backend'] != 'wpf'
            or report['dry_run'] is not False or not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', report['version'])):
        raise ValueError('supply a completed WPF installer build and its report')
    with installer.open('rb') as handle:
        if (_stream_digest(handle) != report['exe_sha256'] or handle.tell() != report['exe_bytes']
                or handle.tell() < FOOTER.size):
            raise ValueError('installer does not match the build report')
        handle.seek(-FOOTER.size, 2)
        magic, start, length = FOOTER.unpack(handle.read(FOOTER.size))
        if (magic != MAGIC or start != report['payload_offset'] or length != report['payload_bytes']
                or not 0 <= handle.tell() - FOOTER.size - start - length < 8):
            raise ValueError('invalid WPF installer footer')
        handle.seek(0)
        if (len(helper) != report['maintenance_bytes'] or _digest(helper) != report['maintenance_sha256']
                or helper not in handle.read(start)):
            raise ValueError('maintenance program does not match the installer')
        payload = handle.read(length)
        if _digest(payload) != report['payload_sha256']:
            raise ValueError('installer payload does not match the build report')
        return io.BytesIO(payload)


def _inventory(package, report, descriptor):
    """Derive logical names and digests from the verified EXE, as in Payload.cs."""
    manifest = package.read('manifest.json')
    if _digest(manifest) != report['manifest_sha256'] or package.read(DESCRIPTOR) != descriptor:
        raise ValueError('installer manifest or pinned component record differs')
    manifest = json.loads(manifest)
    if manifest['version'] != report['version'] or manifest['status'] != 'generated-distribution':
        raise ValueError('invalid installer manifest')
    release = json.loads(descriptor)
    components = release['components']
    assets = {}

    def add(name, digest, part=PART_BASE, archive=None):
        if name in assets or PurePosixPath(name).name.lower() == 'kitplayerlaunch.exe':
            raise ValueError('unexpected portable file: ' + name)
        assets[name] = dict(Name=name, Hash=digest, Part=part, Archive=archive)

    def attachment(item):
        data = package.read(item['path'])
        if _digest(data) != item['sha256']:
            raise ValueError('pinned attachment differs: ' + item['path'])
        return data

    def nested(item, folder, part):
        with zipfile.ZipFile(io.BytesIO(attachment(item))) as archive:
            for member in archive.infolist():
                if not member.is_dir():
                    with archive.open(member) as stream:
                        add(folder + member.filename, _stream_digest(stream), part, item['sha256'])

    folded = {}
    for item in manifest['files']:
        name = item['path']
        _register_path(name, folded)
        if name.startswith('config/') and not name.lower().endswith('.example'):
            add(CONFIG + name[len('config/'):], item['sha256'])
        elif name in ('LICENSE', 'LICENSES.md') or name.startswith('licenses/'):
            add(name, item['sha256'])

    nested(release['archive'], 'player/', PART_BASE)
    add(MAINTENANCE, report['maintenance_sha256'])
    add(CONFIG + 'kit-tools/ffmpeg/ffmpeg.exe', _digest(attachment(components['ffmpeg'])), PART_FFMPEG)
    nested(components['python'], CONFIG + 'kit-tools/python/', PART_PYTHON)
    add(CONFIG + 'yt-dlp.exe', _digest(attachment(release['resolver'])), PART_ONLINE)
    nested(components['deno'], CONFIG + 'kit-tools/deno/', PART_ONLINE)
    required = {'LICENSE', 'LICENSES.md', 'player/mpvnet.exe', 'player/libmpv-2.dll', CONFIG + 'mpv.conf',
                CONFIG + 'kit-tools/python/python.exe', CONFIG + 'kit-tools/deno/deno.exe'}
    if not required.issubset(assets):
        raise ValueError('incomplete portable payload')

    extras = {'使用说明.txt': GUIDE.replace('\n', '\r\n').encode('utf-8-sig')}
    for item in _component_attachments(release, {FFMPEG_BUILD: package.read(FFMPEG_BUILD)}):
        if item['path'].startswith('upstream/sources/'):
            extras[item['path']] = attachment(item)
    return assets, extras


def _folders(names):
    return {parent.as_posix() for name in names for parent in _relative(name).parents if parent.parts}


def _compact(value, *, sort=False):
    return json.dumps(value, separators=(',', ':'), ensure_ascii=False, sort_keys=sort).encode()


def _installed_files(portable, report, assets):
    """Compare both metadata files byte for byte, including all optional fields.

    The installer chooses the instance ID. The only other variable is whether
    the root itself was newly created. Neither value selects a file to read.
    """
    data = _safe_file(portable, RECORD).read_bytes()
    state = json.loads(json.loads(data)['Content'])
    instance = state['Instance']
    if not re.fullmatch(r'[a-f0-9]{32}', instance):
        raise ValueError('invalid portable instance')
    identity = _compact(dict(schema=1, owner='mpvnet-kit', kind='receipt', target='.',
                             packageVersion=report['version'], packageManifestSha256=report['manifest_sha256'],
                             portableInstance=instance))
    assets[IDENTITY] = dict(Name=IDENTITY, Hash=_digest(identity), Part=PART_BASE, Archive=None)
    folders = _folders(assets) - {'player'}
    folders.update((CONFIG + 'cache', CONFIG + 'watch_later'))
    if '' in state['Directories']:
        folders.add('')
    expected = dict(
        Format='mpvnet-kit/portable/2', Root='.', Instance=instance, Options=OPTIONS,
        Version=report['version'], MaintenanceVersion=report['version'],
        Payload=report['payload_sha256'], Size=report['payload_bytes'],
        KitPlayerHash=assets['player/mpvnet.exe']['Hash'], KitCoreHash=assets['player/libmpv-2.dll']['Hash'],
        ConfigPath=None, DesktopPath=None, StartPath=None, LinkBinding=None, WebBinding=None,
        HostHash=None, HostVersion=None, RegistryKeys=[], Previous=None, Originals=None,
        Directories=sorted(folders, key=str.upper), Files=[assets[k] for k in sorted(assets, key=str.upper)],
    )
    content = _compact(expected, sort=True)
    if data != _compact(dict(Sha256=_digest(content), Content=content.decode())):
        raise ValueError('expected an untouched native portable installation with ffmpeg,python,online')
    files = {name.removeprefix('player/'): item['Hash'] for name, item in assets.items()}
    files[RECORD] = _digest(data)
    if len({name.casefold() for name in files}) != len(assets) + 1:
        raise ValueError('portable path collision')
    return instance, files


def _check_tree(portable, files, extras):
    # The guide and corresponding sources are ZIP-only. Reserve their entire
    # top-level names, including file/directory and Windows case collisions.
    reserved = {name.split('/', 1)[0].casefold() for name in extras}
    if any(name.split('/', 1)[0].casefold() in reserved for name in files):
        raise ValueError('portable file conflicts with a ZIP-only entry')
    folders = _folders(files)
    for folder in sorted(folders | {''}):
        for entry in (portable / folder).iterdir():
            name = entry.relative_to(portable).as_posix()
            if (is_link_or_reparse(entry) or not (name in folders and entry.is_dir()
                                                  or name in files and entry.is_file())):
                raise ValueError('unexpected entry in portable directory: ' + name)


def _write_archive(output, contents):
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='mpvnet-zip-', dir=output.parent) as staging:
        temporary = Path(staging) / 'archive.tmp'
        with temporary.open('x+b') as handle:
            with zipfile.ZipFile(handle, 'w') as archive:
                for name in sorted(contents):
                    entry = zipfile.ZipInfo(ROOT + '/' + name)
                    entry.create_system = 0
                    entry.external_attr = 0x20  # DOS archive flag, ordinary file
                    archive.writestr(entry, contents[name], compress_type=zipfile.ZIP_DEFLATED)
            handle.seek(0)
            details = dict(zip_sha256=_stream_digest(handle), zip_bytes=handle.tell())
        # Only expose a closed archive. POSIX rename can overwrite a competing
        # output, so create an exclusive name on the same volume instead.
        if os.name == 'nt':
            temporary.rename(output)
        else:
            os.link(temporary, output)
    return details


def build_portable_zip(source, portable, installer, build_report, output, *, apply=False):
    source, portable = _clean_root(source), _clean_root(portable)
    installer, build_report, output = map(_clean_root, (installer, build_report, output))
    _check_new_path(output, source)
    _relative(output.name)
    if output.suffix.lower() != '.zip' or portable in output.parents:
        raise ValueError('choose a new .zip outside the portable directory')
    if source in portable.parents or source == portable or (portable / '.git').exists():
        raise ValueError('use a fresh portable directory outside the checkout')

    report = json.loads(build_report.read_bytes())
    mapping = json.loads(_safe_file(source, 'dev-tools/package-map.json').read_bytes())
    if report['version'] != mapping['portable']['version']:
        raise ValueError('installer version differs from the portable package map')
    helper = _safe_file(portable, MAINTENANCE).read_bytes()
    with zipfile.ZipFile(_payload(installer, helper, report)) as package:
        assets, extras = _inventory(package, report, _safe_file(source, DESCRIPTOR).read_bytes())
    instance, files = _installed_files(portable, report, assets)
    _check_tree(portable, files, extras)
    contents = dict(extras)
    for name, digest in files.items():
        data = _safe_file(portable, name).read_bytes()
        if _digest(data) != digest:
            raise ValueError('portable file does not match the installer: ' + name)
        if apply:
            contents[name] = data

    result = {key: report[key] for key in ('version', 'exe_sha256', 'manifest_sha256', 'payload_sha256',
                                           'maintenance_sha256')}
    result.update(root=ROOT, instance=instance, file_count=len(files) + len(extras),
                  dry_run=not apply, output=str(output))
    if apply:
        result.update(_write_archive(output, contents))
    return result
