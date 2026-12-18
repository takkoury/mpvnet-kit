"""Build the WPF frontend and its stand-alone maintenance copy entirely offline."""

import hashlib
import io
import json
import shutil
import struct
import zipfile

import managed_build


ROOT = 'src/installer'
MANIFEST = ROOT + '/app.manifest'
ICON = ROOT + '/Setup.ico'
FRAMEWORK = 'v4.7.2'
METADATA = 'MpvNetKit.Setup.SourceSha256'
REFERENCES = (
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Data.dll',
    'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll',
    'System.Runtime.Serialization.dll', 'System.Xaml.dll', 'WindowsBase.dll', 'PresentationCore.dll',
    'PresentationFramework.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll', 'Microsoft.CSharp.dll',
    'System.Security.dll',
)

# At the end of the unsigned image, aligned to 8 bytes for later Authenticode signing.
# Only the ZIP is cached. See src/installer/Package/PackageBundle.cs for the reader.
MAGIC = b'MPKZIP01'
FOOTER = struct.Struct('<8sQQ')


# Only these files can become executable code in the distribution. In particular,
# scratch tools, test adapters and old prototypes must not be compiled by discovery.
PROGRAM_FILES = tuple(sorted((MANIFEST, ICON) + tuple(ROOT + '/' + name for name in (
    'Contracts.cs', 'Program.cs',
    'Core/Addon.cs', 'Core/FileStep.cs', 'Core/Installation.cs', 'Core/InstallStore.cs',
    'Core/Operation.cs', 'Core/Originals.cs', 'Core/Payload.cs', 'Core/Portable.cs',
    'Core/RegistryPlan.cs', 'Core/SetupEngine.cs', 'Core/Stage.cs', 'Core/Storage.cs',
    'Core/Transaction.cs', 'Core/Unattended.cs', 'Core/LegacyInstallation.cs',
    'Core/UndoUpdate.cs', 'Core/WebAssociation.cs',
    'Package/PackageBundle.cs', 'Package/PackageExtraction.cs',
    'Shell/CurrentUser.cs', 'Shell/ExitCleanup.cs', 'Shell/Retire.ps1',
    'Shell/ShellLinkWriter.cs', 'Shell/WindowsShell.cs',
    'UI/Installation.cs', 'UI/Maintenance.cs', 'UI/Management.cs', 'UI/Picker.cs',
    'UI/SetupTheme.cs', 'UI/SetupWindow.cs', 'UI/Views.cs', 'UI/WindowLayout.cs',
))))


def installer_inputs(source):
    inputs = managed_build.source_snapshot(source, PROGRAM_FILES, 'WPF installer')
    return inputs, {
        'installer_backend': 'wpf',
        'installer_source_sha256': managed_build.source_digest(inputs),
        'installer_sources': list(inputs),
    }


def _sizes(contents, release):
    """Logical installed bytes. Exclude transient workspace, metadata and filesystem overhead."""
    def unpack(item):
        with zipfile.ZipFile(io.BytesIO(contents[item['path']])) as archive:
            return {entry.filename: entry.file_size for entry in archive.infolist() if not entry.is_dir()}

    tools = release['components']
    python = unpack(tools['python'])
    base = sum(len(data) for name, data in contents.items()
               if name in ('LICENSE', 'LICENSES.md')
               or name.startswith('licenses/') or (name.startswith('config/') and not name.lower().endswith('.example')))
    return {
        'BaseBytes': base + sum(unpack(release['archive']).values()),
        'AddonBytes': base,
        'FfmpegBytes': len(contents[tools['ffmpeg']['path']]),
        'PythonBytes': sum(python.values()),
        'OnlineBytes': len(contents[release['resolver']['path']]) + sum(unpack(tools['deno']).values()),
        'WebBytes': len(contents[tools['handler']['path']]) + python['vcruntime140.dll']
                    + len(contents['tools/KitWebPlayer.exe'])
                    + sum(len(contents.get('config/browser/' + file, b''))
                          for file in ('guide.html', 'external-player.user.js')),
    }


def _identity(version, contents, payload_bytes, payload_hash, maintenance_hash):
    release = json.loads(contents['tools/portable-release.json'])
    fields = {
        'Version': version,
        'PlayerVersion': release['version'],
        'PlayerHash': release['runtime']['executableSha256'],
        'CoreHash': release['runtime']['coreSha256'],
        'LauncherHash': hashlib.sha256(contents['tools/KitPlayerLaunch.exe']).hexdigest(),
        'ManifestHash': hashlib.sha256(contents['manifest.json']).hexdigest(),
        'PayloadHash': payload_hash,
        'MaintenanceHash': maintenance_hash,
    }
    constants = ''.join(f'    internal const string {key} = {json.dumps(value)};\n'
                        for key, value in fields.items())
    constants += ''.join(f'    internal const long {key} = {value}L;\n'
                         for key, value in _sizes(contents, release).items())
    return (
        'using System.Reflection;\n'
        '[assembly: AssemblyTitle("mpvnet-kit 安装与维护")]\n'
        '[assembly: AssemblyProduct("mpvnet-kit")]\n'
        f'[assembly: AssemblyVersion("{version}.0")]\n'
        f'[assembly: AssemblyFileVersion("{version}.0")]\n'
        f'[assembly: AssemblyInformationalVersion("{version}")]\n'
        'namespace MpvNetKit.Setup {\ninternal static class PackageIdentity {\n'
        + constants + f'    internal const long PayloadBytes = {payload_bytes}L;\n'
        '}\n}\n'
    ).encode('utf-8')


def compile_installer(staging, inputs, version, contents, payload, payload_hash):
    dotnet, compiler, sdk = managed_build.compiler()
    refs = managed_build.reference_snapshot(FRAMEWORK, REFERENCES)
    digest = managed_build.source_digest(inputs)
    size = payload.stat().st_size

    def build(leaf, helper=None):
        folder = staging / leaf
        sources = dict(inputs)
        resources = ((ROOT + '/Shell/Retire.ps1', 'MpvNetKit.Retire'),)
        if helper is not None:
            sources['maintenance.exe'] = helper
            resources += (('maintenance.exe', 'MpvNetKit.Maintenance'),)
        helper_hash = hashlib.sha256(helper).hexdigest() if helper is not None else ''
        sources['PackageIdentity.cs'] = _identity(version, contents, size, payload_hash, helper_hash)
        try:
            data = managed_build.compile_assembly(
                folder, dotnet, compiler, sources, refs, digest, assembly=leaf + '.exe',
                framework_version=FRAMEWORK, metadata_key=METADATA, label='mpvnet-kit installer',
                manifest=MANIFEST, win32icon=ICON, platform='x64', resources=resources,
            )
        except ValueError:
            log = folder / 'build.log'
            if log.is_file():
                raise ValueError('WPF installer compilation failed:\n' + log.read_text(encoding='utf-8-sig')) from None
            raise
        if not managed_build.matches_source_digest(data, digest, METADATA):
            raise ValueError('WPF installer source metadata is missing: ' + leaf)
        return data

    # A signed distribution can sign the helper before embedding it, then sign
    # the complete installer. No executable is recovered by trimming a signed PE.
    helper = build('mpvnet-kit')
    prefix = build('mpvnet-kit-setup', helper)
    exe = staging / 'installer.exe'
    with exe.open('xb') as output, payload.open('rb') as archive:
        output.write(prefix)
        shutil.copyfileobj(archive, output, length=1024 * 1024)
        output.write(bytes(-output.tell() % 8))
        output.write(FOOTER.pack(MAGIC, len(prefix), size))
    return exe, {
        'sdk_version': sdk,
        'compiler_sha256': hashlib.sha256(compiler.read_bytes()).hexdigest(),
        'references_sha256': managed_build.source_digest(refs),
        'payload_sha256': payload_hash, 'zip_sha256': payload_hash,
        'payload_bytes': size, 'payload_offset': len(prefix),
        'maintenance_sha256': hashlib.sha256(helper).hexdigest(), 'maintenance_bytes': len(helper),
        'exe_bytes': exe.stat().st_size,
    }
