"""Build the offline Windows installer using the verified local bundle and runtime."""
from importlib import metadata
from pathlib import Path
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile
from source_archive import package, tracked

root = Path(__file__).resolve().parents[1]
repo = root / 'src'
deps = root / 'deps'
bundle = root / 'build/bundle'
compiler = Path(os.environ.get('EZDROP_ISCC', root / 'build/inno-compiler/ISCC.exe'))
if not compiler.is_file():
    raise SystemExit('Set EZDROP_ISCC to the path of the Inno Setup 6 ISCC.exe compiler.')
stage = Path(tempfile.mkdtemp(prefix='assistant-', dir=root / 'build'))
dotnet = Path(shutil.which('dotnet')).parent
# Include the newest matching stable .NET 10 Desktop and Core patch on the build machine.
components = ['host/fxr', 'shared/Microsoft.NETCore.App', 'shared/Microsoft.WindowsDesktop.App']
versions = set.intersection(*[{v.name for v in (dotnet / part).iterdir()
                              if v.is_dir() and v.name.startswith('10.0.') and v.name[5:].isdigit()}
                             for part in components])
if not versions:
    raise SystemExit('Install a matching x64 .NET 10 runtime and Windows Desktop runtime.')
runtime_ver = max(versions, key=lambda version: int(version.split('.')[-1]))


def copy(src, dest):
    dest = stage / dest
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, dest)


def script(src, dest):
    # Windows PowerShell 5.1 needs a BOM for Chinese text.
    path = stage / dest
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(src.read_text(encoding='utf-8-sig'), encoding='utf-8-sig')


def tree(src, dest, ignore=None):
    shutil.copytree(src, stage / dest, ignore=ignore, dirs_exist_ok=True)


if sys.version_info[:2] != (3, 12) or struct.calcsize('P') != 8:
    raise SystemExit('Use deps/airdrop-venv/Scripts/python.exe (CPython 3.12 x64)')
# Build directly from this checkout, even if the local test window is running an older version.
subprocess.run([dotnet / 'dotnet.exe', 'build', repo / 'desktop/ezdrop.csproj',
                '-c', 'Release', '--no-restore', '-o', stage], check=True)
(stage / 'ezdrop.pdb').unlink(missing_ok=True)
# Assemble the runtime from reviewed inputs. Never sweep the user's local bundle.
for path in tracked(root):
    if path.parent == Path('src/airdrop'):
        copy(root / path, 'airdrop/' + path.name)
for name in ('OWL-GPL-3.txt', 'devourer-GPL-2.txt', 'THIRD_PARTY_NOTICES.md'):
    copy(bundle / 'licenses' / name, 'licenses/' + name)
for name in ('bleprobe.exe', 'bleprobe.dll', 'bleprobe.runtimeconfig.json', 'bleprobe.deps.json',
             'Microsoft.Windows.SDK.NET.dll', 'WinRT.Runtime.dll'):
    copy(bundle / 'engine/bleprobe' / name, 'engine/bleprobe/' + name)
for name in ('libgcc_s_seh-1.dll', 'libstdc++-6.dll', 'libwinpthread-1.dll'):
    copy(deps / 'mingw64/bin' / name, 'engine/' + name)
link = root / 'build/awdl-ascii/awdl_link.exe'
if link.stat().st_mtime_ns < (repo / 'tools/awdl_link.c').stat().st_mtime_ns or b'managed' not in link.read_bytes():
    raise RuntimeError('Run scripts/Build-Protocol.ps1 before building the installer')
copy(link, 'engine/awdl_link.exe')
copy(root / 'build/installer/Release/rtl8821cu-usb.exe', 'engine/rtl8821cu-usb.exe')
expected = (root / 'build/radio/bridge.sha256').read_text(encoding='ascii').strip().lower()
for bridge in [root / 'build/radio/Release/devourer-bridge.exe', bundle / 'engine/devourer-bridge.exe']:
    if hashlib.sha256(bridge.read_bytes()).hexdigest() != expected:
        raise RuntimeError('Radio output changed after testing. Rebuild the radio and local bundle.')
copy(root / 'build/radio/Release/devourer-bridge.exe', 'engine/devourer-bridge.exe')
script(repo / 'desktop/RecoverBluetooth.ps1', 'RecoverBluetooth.ps1')
script(root / 'installer/Manage-ezdrop.ps1', 'Manage-ezdrop.ps1')
script(root / 'scripts/Setup-Rtl8821CU.ps1', 'scripts/Setup-Rtl8821CU.ps1')
for name in ['install-awdl-tap.ps1', 'configure-awdl-firewall.ps1']:
    script(repo / 'tools' / name, 'scripts/' + name)
for name in ('devcon.exe', 'OemVista.inf', 'tap0901.cat', 'tap0901.sys'):
    copy(deps / 'tap-9.27.0/dist.win10/amd64' / name, 'drivers/tap/' + name)
# A PowerShell 7 parent may export modules incompatible with Windows PowerShell 5.1.
# Resolve only the Windows inbox modules in the signature verification process.
ps = Path(os.environ['SystemRoot']) / 'System32/WindowsPowerShell/v1.0'
verify_env = {key: value for key, value in os.environ.items() if key.upper() != 'PSMODULEPATH'}
verify_env['PSModulePath'] = str(ps / 'Modules')
subprocess.run([ps / 'powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                stage / 'scripts/install-awdl-tap.ps1', '-Package', stage / 'drivers/tap'],
               check=True, env=verify_env)
(stage / 'settings.json').write_text(json.dumps({'PythonExe': 'runtime/python.exe', 'RadioWidth': '80'}), encoding='utf-8')
for name in ['dotnet.exe', 'LICENSE.txt', 'ThirdPartyNotices.txt']:
    copy(dotnet / name, 'dotnet/' + name)
for part in components:
    tree(dotnet / part / runtime_ver, f'dotnet/{part}/{runtime_ver}')

python = Path(sys.base_prefix)
for name in ['python.exe', 'python3.dll', 'python312.dll', 'LICENSE.txt', 'vcruntime140.dll', 'vcruntime140_1.dll']:
    copy(python / name, 'runtime/' + name)
tree(python / 'DLLs', 'runtime/DLLs', shutil.ignore_patterns('*.ico', '_tkinter.pyd', 'tk86t.dll', 'tcl86t.dll'))
tree(python / 'Lib', 'runtime/Lib', shutil.ignore_patterns('site-packages', '__pycache__', 'test', 'tests', 'ensurepip', 'idlelib', 'turtledemo', 'tkinter', '*.pyc'))
for distribution in ['cryptography', 'zeroconf', 'cffi', 'pycparser', 'ifaddr']:
    dist = metadata.distribution(distribution)
    for file in dist.files:
        if '..' in file.parts or '__pycache__' in file.parts or file.suffix == '.pyc' or file.name == 'direct_url.json':
            continue
        copy(dist.locate_file(file), Path('runtime/Lib/site-packages') / file)
(stage / 'runtime/python312._pth').write_text('Lib\nDLLs\nLib/site-packages\n../airdrop\n.\n', encoding='ascii')
for src, dest in [(deps / 'libwdi-1.5.1/COPYING-LGPL', 'libwdi-LGPL.txt'), (deps / 'libusb-1.0.30/COPYING', 'libusb-LGPL.txt'),
                  (deps / 'mingw64/licenses/gcc/COPYING.RUNTIME', 'GCC-runtime-exception.txt'), (deps / 'mingw64/licenses/winpthreads/COPYING', 'winpthreads.txt'),
                  (deps / 'wdk-redist/redist.txt.x64', 'WDK-redist.txt'), (deps / 'wdk-redist/License.rtf', 'WDK-license.rtf'),
                  (repo / 'LICENSE', 'application-license.txt'), (repo / 'COPYING', 'application-copying.txt')]:
    copy(src, 'licenses/' + dest)

package(root, stage / 'source')

subprocess.run([stage / 'runtime/python.exe', '-B', '-E', '-s', '-c', 'import service,send,desktop_discover,announce,ssl,cryptography'], cwd=stage, check=True)
subprocess.run([compiler, '/Qp', '/DStage=' + str(stage), root / 'installer/ezdrop.iss'], check=True)
print(stage, flush=True)
