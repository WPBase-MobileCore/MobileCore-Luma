"""Regression checks for the UWP cold-start path and 10240 XAML surface."""
import re
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

SRC = Path(__file__).resolve().parents[1] / "src"
UWP = SRC / "LumiaLightroom.Win10M"
XAML = "{http://schemas.microsoft.com/winfx/2006/xaml}"


class UwpStartupTests(unittest.TestCase):
    def test_theme_brush_keys_are_global(self):
        theme = (SRC / "LumiaLightroom/Services/ThemeManager.cs").read_text(encoding="utf-8")
        keys = set(re.findall(r'SetBrush\("([^"]+)"', theme))
        self.assertIn("EditorCommandBarBrush", keys)
        resources = ET.parse(UWP / "App.xaml")
        brushes = {node.get(XAML + "Key") for node in resources.iter()
                   if node.tag.endswith("}SolidColorBrush")}
        self.assertFalse(keys - brushes, keys - brushes)

    def test_baseline_apis_in_packaged_pages(self):
        project = ET.parse(UWP / "LumiaLightroom.Win10M.csproj")
        self.assertEqual(project.findtext(".//{*}TargetPlatformMinVersion"), "10.0.10240.0")
        for node in project.findall(".//{*}Page"):
            page = UWP / node.get("Include").replace("\\", "/")
            with self.subTest(page=page.name):
                for bar in ET.parse(page).iterfind(".//{*}CommandBar"):
                    self.assertNotIn("DefaultLabelPosition", bar.attrib)
                code = Path(str(page) + ".cs").read_text(encoding="utf-8")
                self.assertNotRegex(code, r"\bCloseButtonText\s*=")

    def test_startup_resources_resolve(self):
        app = ET.parse(UWP / "App.xaml")
        keys = {n.get(XAML + "Key") for n in app.iter()}
        for name in ("HomePage", "LibraryPage"):
            page = UWP / "Views" / (name + ".xaml")
            local = {n.get(XAML + "Key") for n in ET.parse(page).iter()}
            refs = set(re.findall(r"\{StaticResource ([^}]+)\}", page.read_text(encoding="utf-8")))
            self.assertFalse(refs - keys - local, refs - keys - local)
