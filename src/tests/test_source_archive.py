"""Prevent private files, build artifacts and branding in the source package."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'installer'))
from source_archive import portable, tracked


class SourceArchiveTests(unittest.TestCase):
    def test_files_excluded_and_source_retained(self):
        for filename in ['src/airdrop/service.py', 'src/desktop/Session.cs', 'installer/ezdrop.iss',
                         'src/assets/artwork/Plane.png', 'src/assets/sounds/success.wav',
                         'radio/devourer-files.json', 'scripts/Build-Protocol.ps1', 'src/LICENSE']:
            self.assertTrue(portable(Path(filename)), filename)
        for filename in ['src/assets/app.ico', 'src/assets/mark.png', 'src/airdrop/private.key',
                         'src/desktop/profile.json', 'src/desktop/logs/demo.md', 'src/desktop/obj/cache.cs',
                         'dist/identity.json', '../scripts/demo.py', 'src/desktop/preview.png',
                         'src/tests/secret.pem', 'deps/private.py', 'installer/driver-state/log.md']:
            self.assertFalse(portable(Path(filename)), filename)

    def test_rejects_staged_private_state_and_ignores_untracked_files(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            subprocess.run(['git', '-C', tmp, 'init', '-q'], check=True)
            (root / 'src').mkdir()
            (root / 'src/hello.py').write_text('# demo\n', encoding='utf-8')
            (root / 'src/local.md').write_text('private', encoding='utf-8')
            subprocess.run(['git', '-C', tmp, 'add', 'src/hello.py'], check=True)
            self.assertEqual(list(tracked(root)), [Path('src/hello.py')])
            (root / 'src/profile.json').write_text('{}', encoding='utf-8')
            subprocess.run(['git', '-C', tmp, 'add', '-f', 'src/profile.json'], check=True)
            with self.assertRaisesRegex(ValueError, 'profile.json'):
                list(tracked(root))
