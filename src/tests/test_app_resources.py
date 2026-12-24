"""The Windows build is text-branded, with only the functional illustration and sounds."""
import re
from pathlib import Path
import unittest
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]


class AppResources(unittest.TestCase):
    def test_no_custom_application_icons(self):
        project = ET.parse(ROOT / 'src/desktop/ezdrop.csproj').getroot()
        for prop in ('Product', 'Title', 'AssemblyName'):
            self.assertEqual(project.findtext('.//' + prop), 'ezdrop')
        self.assertIsNone(project.find('.//ApplicationIcon'))
        resources = {node.attrib['LogicalName'] for node in project.iter('EmbeddedResource')}
        self.assertEqual(resources, {'ezdrop.Plane', 'ezdrop.Success', 'ezdrop.Failure'})
        assets = ROOT / 'src/assets'
        self.assertEqual({p.relative_to(assets).as_posix() for p in assets.rglob('*') if p.is_file()},
                         {'artwork/Plane.png', 'sounds/success.wav', 'sounds/failure.wav'})
        setup = (ROOT / 'installer/ezdrop.iss').read_text(encoding='utf-8-sig')
        for marker in ['SetupIconFile=', 'IconFilename:', 'UninstallDisplayIcon=', 'ValueName: "Icon"']:
            self.assertNotIn(marker, setup)
        self.assertIn('AppName=ezdrop\n', setup)
        self.assertIn('AppVersion=' + project.findtext('.//Version') + '\n', setup)
        window = (ROOT / 'src/desktop/MainForm.cs').read_text(encoding='utf-8')
        self.assertIn('tray.Icon = SystemIcons.Application;', window)
        self.assertNotIn('AppIcon', window)

    def test_file_manager_and_installer_share_the_same_identity(self):
        source = (ROOT / 'src/desktop/ShellDropTarget.cs').read_text(encoding='utf-8')
        clsid = re.search(r'ClassId = new\("([\dA-F-]{36})"\)', source).group(1)
        setup = (ROOT / 'installer/ezdrop.iss').read_text(encoding='utf-8-sig')
        self.assertGreaterEqual(setup.count(clsid), 4)
        self.assertIn(r'{app}\ezdrop.dll', setup)
        self.assertIn(r'{app}\Manage-ezdrop.ps1', setup)
        self.assertNotIn('AppId={{' + clsid, setup)
