from pathlib import Path
from unittest import TestCase
from zipfile import ZipFile
from hashlib import sha256
import re
import struct
import xml.etree.ElementTree as ET


class ReleaseTests(TestCase):
    """F1. Check the release inputs and the exact ZIPs offered to users."""

    def test_version(self):
        """F3 §1. A local build identifies the stable Exile Lens version."""
        version = ET.parse("Directory.Build.props").findtext(".//Version")
        self.assertRegex(version, r"^(?:[2-9]|\d{2,})\.\d+\.\d+$")

    def test_identity(self):
        """F3 §1. Ship the new identity in every language and preserve the original profile."""
        document = (Path("data/guide") / "README.html").read_text(encoding="utf-8")
        self.assertIn("<title>Exile Lens", document)
        self.assertIn("ExileLens.exe", document)
        self.assertIn("Exile Lens", Path("README.md").read_text(encoding="utf-8"))
        self.assertIn("saxe78", Path("LICENSE").read_text(encoding="utf-8"))
        for language in ("", ".ru", ".de"):
            strings = Path(f"src/Poe2Pricer.Core/Languages/Strings{language}.resx")
            self.assertIn("Exile Lens", ET.parse(strings).findtext(".//data[@name='NoticeText']/value"))
        self.assertIn('LocalApplicationData), "poe2pricer"', Path("src/Poe2Pricer.Core/Settings.cs").read_text(encoding="utf-8"))
        self.assertIn('"poe2pricer.single-instance"', Path("src/Poe2Pricer.App/Program.cs").read_text(encoding="utf-8"))

    def test_mark(self):
        """F3 §2. Distinct tray and desktop sizes are embedded in the Exile Lens icon."""
        icon = Path("assets/ExileLens.ico")
        self.assertTrue(icon.exists())
        blob = icon.read_bytes()
        reserved, kind, count = struct.unpack_from("<HHH", blob)
        self.assertEqual((reserved, kind), (0, 1))
        sizes = set()
        for index in range(count):
            width, height, length, offset = struct.unpack_from("<BB6xII", blob, 6 + 16 * index)
            self.assertEqual(width, height)
            self.assertLessEqual(offset + length, len(blob))
            self.assertEqual(struct.unpack_from(">II", blob, offset + 16), (width or 256, height or 256))
            sizes.add(width or 256)
        self.assertTrue({16, 20, 24, 32, 48, 64, 128, 256}.issubset(sizes))
        self.assertEqual(ET.parse("src/Poe2Pricer.App/Poe2Pricer.App.csproj").findtext(".//ApplicationIcon"), "../../assets/ExileLens.ico")

    def test_security(self):
        """§3. Require the release checks and pinned actions."""
        workflow = Path(".github/workflows/release.yml").read_text(encoding="utf-8")
        for check in ("github/codeql-action/analyze@", "NuGetAuditMode=all", "clamscan",
                      "actions/attest@", "sha256sum --check", "--locked-mode"):
            self.assertIn(check, workflow, check)
        for action in re.findall(r"uses:\s*(\S+)", workflow):
            self.assertRegex(action, r"@[a-f0-9]{40}$")

    def test_downloads(self):
        """F3 §4. Verify names, data, runtime choice, hashes and distribution boundaries."""
        folder = Path("release")
        version = ET.parse("Directory.Build.props").findtext(".//Version")
        names = [f"ExileLens-{version}-win-x64{suffix}.zip" for suffix in ("", "-framework-dependent")]
        self.assertEqual(sorted(p.name for p in folder.iterdir()), sorted(names + ["SHA256SUMS.txt"]))
        sums = []
        for index, name in enumerate(names):
            path = folder / name
            with path.open("rb") as stream:
                digest = sha256()
                for block in iter(lambda: stream.read(1024 * 1024), b""):
                    digest.update(block)
            sums.append(f"{digest.hexdigest()}  {name}")
            with ZipFile(path) as archive:
                self.assertIsNone(archive.testzip())
                files = archive.namelist()
                self.assertEqual(len(files), len(set(p.lower() for p in files)))
                for member in files:
                    self.assertTrue(member.startswith("ExileLens/") and "\\" not in member and ":" not in member)
                    self.assertNotIn("..", member.split("/"))
                    self.assertNotRegex(member.lower(), r"/(\.git|\.local|diagnostics|tests|ninja|fixtures)/|/(settings\.json|log\.txt)$|\.(pdb|lnk)$")
                for required in ("ExileLens.exe", "ExileLens.dll", "ExileLens.ico", "Poe2Pricer.Core.dll", "LICENSE",
                                 "THIRD_PARTY_NOTICES.md", "data/catalog/catalog.json", "data/catalog/recognition-model.json"):
                    self.assertIn("ExileLens/" + required, files)
                self.assertEqual(archive.read("ExileLens/ExileLens.ico"), Path("assets/ExileLens.ico").read_bytes())
                self.assertEqual("ExileLens/coreclr.dll" in files, index == 0)
        self.assertEqual(sorted((folder / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()), sorted(sums))
