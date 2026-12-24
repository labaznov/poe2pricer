from pathlib import Path
from unittest import TestCase
from zipfile import ZipFile
from hashlib import sha256
import re
import xml.etree.ElementTree as ET


class ReleaseTests(TestCase):
    """F1. Check the release inputs and the exact ZIPs offered to users."""

    def test_version(self):
        """§1. A local build of the tagged source must also show the fork version."""
        version = ET.parse("Directory.Build.props").findtext(".//Version")
        self.assertRegex(version, r"^\d+\.\d+\.\d+-ritual\.\d+$")

    def test_security(self):
        """§3. Require the release checks and pinned actions."""
        workflow = Path(".github/workflows/release.yml").read_text(encoding="utf-8")
        for check in ("github/codeql-action/analyze@", "NuGetAuditMode=all", "clamscan",
                      "actions/attest@", "sha256sum --check", "--locked-mode"):
            self.assertIn(check, workflow, check)
        for action in re.findall(r"uses:\s*(\S+)", workflow):
            self.assertRegex(action, r"@[a-f0-9]{40}$")

    def test_downloads(self):
        """§2, §4. Verify names, data, runtime choice, hashes and distribution boundaries."""
        folder = Path("release")
        version = ET.parse("Directory.Build.props").findtext(".//Version")
        names = [f"poe2pricer-{version}-win-x64{suffix}.zip" for suffix in ("", "-framework-dependent")]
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
                    self.assertTrue(member.startswith("poe2pricer/") and "\\" not in member and ":" not in member)
                    self.assertNotIn("..", member.split("/"))
                    self.assertNotRegex(member.lower(), r"/(\.git|\.local|diagnostics|tests|ninja|fixtures)/|/(settings\.json|log\.txt)$|\.(pdb|lnk)$")
                for required in ("poe2pricer.exe", "poe2pricer.dll", "Poe2Pricer.Core.dll", "LICENSE",
                                 "THIRD_PARTY_NOTICES.md", "data/catalog/catalog.json", "data/catalog/recognition-model.json"):
                    self.assertIn("poe2pricer/" + required, files)
                self.assertEqual("poe2pricer/coreclr.dll" in files, index == 0)
        self.assertEqual(sorted((folder / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()), sorted(sums))
