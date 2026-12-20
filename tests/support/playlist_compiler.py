"""The playlist input probes and the runner check the same local build inputs."""
import os
from pathlib import Path

from support import dev_imports  # Establish the developer-tool import path.
import managed_build


def playlist_compiler():
    dotnet, compiler, _ = managed_build.compiler()
    sdk = os.environ.get('ProgramFiles(x86)') or os.environ.get('ProgramFiles')
    if not sdk:
        raise RuntimeError('Local .NET Framework 4.7.2 reference assemblies required')
    directory = Path(sdk) / 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.2'
    references = [directory / name for name in (
        'mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Web.Extensions.dll',
        'System.Windows.Forms.dll', 'System.Drawing.dll')]
    for path in references:
        if not path.is_file():
            raise RuntimeError(f'Missing local .NET Framework reference: {path}')
    return [dotnet, str(compiler), *(f'-reference:{path}' for path in references)]
