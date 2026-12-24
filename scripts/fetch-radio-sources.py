"""Fetch only pinned OpenIPC sources. Never overwrite local edits or the approved HAL patch."""
import argparse
import concurrent.futures
import hashlib
import json
from pathlib import Path
import time
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[1]
PIN = json.loads((ROOT / 'radio/devourer-files.json').read_text(encoding='utf-8'))
COMMIT = PIN['commit']
DEST = ROOT / 'deps/devourer'
HAL = 'src/jaguar2/HalJaguar2.cpp'
PATCHED_SHA256 = 'c67c1d31b984120eae0483c08281b7bf7a9c0fd2ae5822cdcae69cb945571c25'


def approved(relative, content, require_patch=False):
    if relative == HAL:
        if hashlib.sha256(content).hexdigest() == PATCHED_SHA256:
            return True
        if require_patch:
            return False
    blob = b'blob ' + str(len(content)).encode('ascii') + b'\0' + content
    return hashlib.sha1(blob).hexdigest() == PIN['files'][relative]


def fetch(relative, *, verify_only, require_patch):
    target = (DEST / relative).resolve()
    if not target.is_relative_to(DEST.resolve()):
        raise ValueError('Invalid source path')
    if target.exists() or verify_only:
        if not target.is_file() or not approved(relative, target.read_bytes(), require_patch):
            raise ValueError(f'Missing or unapproved source: {relative}. Check the pin and the HAL patch.')
        return
    url = f'https://raw.githubusercontent.com/OpenIPC/devourer/{COMMIT}/{relative}'
    target.parent.mkdir(parents=True, exist_ok=True)
    for attempt in range(3):
        try:
            with urlopen(url, timeout=50) as response:
                data = response.read()
            if not approved(relative, data):
                raise ValueError(f'Unexpected Git blob: {relative}')
            with target.open('xb') as out:
                out.write(data)
            return
        except OSError:
            if attempt == 2:
                raise
            time.sleep(attempt + 1)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--verify', action='store_true', help='Offline mode, never download or write files')
    parser.add_argument('--patched', action='store_true', help='Offline verification after applying the HAL patch')
    args = parser.parse_args()
    files = PIN['files']
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
        tasks = [pool.submit(fetch, path, verify_only=args.verify or args.patched,
                             require_patch=args.patched) for path in files]
        for result in concurrent.futures.as_completed(tasks):
            result.result()
    print(f'Verified {len(files)} OpenIPC input files at {COMMIT}.')
