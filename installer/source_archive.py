"""Package only tracked, reviewed source and pinned hardware inputs."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import zipfile

RESOURCES = {'src/assets/artwork/Plane.png', 'src/assets/sounds/success.wav',
             'src/assets/sounds/failure.wav'}
DOCS = {'.gitignore', '.gitattributes', 'README.md', 'LICENSE', 'COPYING',
        'src/COPYING', 'src/LICENSE', 'src/licenses/GPL-2.0.txt', 'src/licenses/MIT.txt',
        'src/airdrop/requirements.txt', 'src/installer/requirements.txt',
        'platform/linux/Dockerfile.validation', 'platform/linux/BUILDING.txt'}
METADATA = {'radio/devourer-files.json', 'platform/support.json',
            'src/installer/ci-dependencies.json', 'src/installer/dependencies.json',
            'src/airdrop/media_capabilities.json'}
CODE = {'.c', '.h', '.cpp', '.hpp', '.cs', '.csproj', '.manifest', '.in', '.cmake',
        '.patch', '.ps1', '.py', '.sh', '.iss', '.md'}


def portable(path):
    if path.is_absolute() or set(path.parts) & {'..', '.git', 'obj', 'bin', 'build', 'logs',
                                                 'deps', 'dist', 'driver-state', '__pycache__'}:
        return False
    if path.as_posix() in RESOURCES | DOCS | METADATA:
        return True
    if not path.parts or path.parts[0] not in {'src', 'scripts', 'installer', 'platform', 'radio', 'docs'}:
        return False
    return path.name == 'CMakeLists.txt' or path.suffix in CODE


def tracked(root):
    # Run inside a clone. A new file must be reviewed and staged before packaging.
    if not (root / '.git').exists():
        raise ValueError('Build the installer from a git clone of ezdrop.')
    data = subprocess.check_output(['git', '-C', str(root), 'ls-files', '-z'])
    for name in sorted(data.decode('utf-8').split('\0')):
        if not name:
            continue
        path = Path(name)
        target = root / path
        if (not portable(path) or not target.is_file() or target.is_symlink()
                or not target.resolve().is_relative_to(root.resolve())):
            raise ValueError(f'Unexpected tracked file: {name}. Review before packaging.')
        yield path


def package(root, output):
    output.mkdir(parents=True, exist_ok=True)
    source = set(tracked(root))
    if not RESOURCES.issubset({p.as_posix() for p in source}):
        raise ValueError('Missing UI resources')
    deps = root / 'deps'
    pin = json.loads((root / 'radio/devourer-files.json').read_text(encoding='utf-8'))
    subprocess.run([sys.executable, '-B', root / 'scripts/fetch-radio-sources.py', '--patched'],
                   check=True)
    with zipfile.ZipFile(output / 'ezdrop-source.zip', 'w', zipfile.ZIP_DEFLATED) as out:
        for path in sorted(source):
            out.write(root / path, path.as_posix())
        for relative in sorted(pin['files']):
            out.write(deps / 'devourer' / relative, 'deps/devourer/' + relative)
    # Supply the exact source archives used before patching, not arbitrary cached trees.
    manifest = json.loads((root / 'src/installer/dependencies.json').read_text(encoding='utf-8'))
    for item in manifest['files']:
        if not item.get('folder'):
            continue
        raw = (deps / item['name']).read_bytes()
        if hashlib.sha256(raw).hexdigest() != item['sha256']:
            raise ValueError('Build input changed: ' + item['name'])
        (output / item['name']).write_bytes(raw)
