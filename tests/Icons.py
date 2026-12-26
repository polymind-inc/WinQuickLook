"""Verify the checked-in icons can be reproduced from the vector source alone."""

import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from xml.etree import ElementTree


class IconTests(unittest.TestCase):
    def test_regenerate_from_svg(self):
        root = Path(__file__).resolve().parent.parent
        source = root / "eng" / "Icon.svg"
        self.assertIsNone(ElementTree.parse(source).find(".//{*}image"))

        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            assets = Path("src/WinQuickLook/Assets")
            (work / assets).mkdir(parents=True)
            (work / "docs").mkdir()
            (work / "eng").mkdir()
            shutil.copy(source, work / "eng")
            script = shutil.copy(root / "eng" / "Build-Icons.py", work / "eng")
            subprocess.run([sys.executable, script], cwd=work, check=True)

            expected = {path.name for path in (root / assets).glob("*Logo.*.png")}
            self.assertEqual(expected, {path.name for path in (work / assets).glob("*.png")})
            for path in [assets / name for name in expected] + [assets.parent / "Icon.ico", Path("docs/icon.png")]:
                with self.subTest(path=path):
                    self.assertEqual((root / path).read_bytes(), (work / path).read_bytes())


if __name__ == "__main__":
    unittest.main()
