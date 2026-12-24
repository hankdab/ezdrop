"""Download and validate the fixed build inputs. No drivers or installers are run."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tarfile
from tempfile import TemporaryDirectory
from urllib.request import urlopen
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
DEPS = ROOT / 'deps'
MANIFEST = ROOT / 'src/installer/dependencies.json'


def verify(path, expected):
    with path.open('rb') as data:
        if hashlib.file_digest(data, 'sha256').hexdigest() != expected:
            raise ValueError(f'SHA-256 mismatch: {path}')


def prepare(item, offline):
    archive = DEPS / ('wdk-redist.msi' if item['name'] == 'wdk-redist' else item['name'])
    if not archive.exists() and not offline:
        with TemporaryDirectory(dir=DEPS) as tmp:
            pending = Path(tmp) / archive.name
            print('Downloading', archive.name, flush=True)
            with urlopen(item['url'], timeout=90) as response, pending.open('xb') as out:
                shutil.copyfileobj(response, out)
            verify(pending, item['sha256'])
            pending.replace(archive)
    verify(archive, item['sha256'])
    print('Verified', archive.name, flush=True)
    folder = item.get('folder')
    if not folder or (DEPS / folder).is_dir():
        return
    with TemporaryDirectory(dir=DEPS) as tmp:
        if archive.suffix == '.zip':
            with ZipFile(archive) as z:
                z.extractall(tmp)
        else:
            with tarfile.open(archive) as tar:
                tar.extractall(tmp, filter='data')
        source = Path(tmp) / folder
        if not source.is_dir():
            raise ValueError(f'Unexpected archive layout: {archive.name}')
        source.rename(DEPS / folder)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--offline', action='store_true', help='Read the archives already in deps/')
    p.add_argument('--inno', action='store_true', help='Also download the compiler installer without running it')
    args = p.parse_args()
    DEPS.mkdir(exist_ok=True)
    for item in json.loads(MANIFEST.read_text(encoding='utf-8'))['files']:
        if item['name'] != 'innosetup.exe' or args.inno:
            prepare(item, args.offline)
