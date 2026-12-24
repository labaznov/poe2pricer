"""§7. Catalogue refresh must keep the unique artwork when the market returns the base."""
import base64
import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

from tools import catalog_update


class Market:
    """Supply only the two shields that share a market art path."""

    def json(self, url, key):
        if key != "unique-UniqueArmours-Test":
            return {"result": []}
        data = [25, 14, {"f": "2DItems/Offhand/Shields/Crest06", "w": 2, "h": 3}]
        icon = "/gen/image/" + base64.b64encode(json.dumps(data).encode()).decode() + "/test/Crest06.png"
        return {"lines": [{"name": name, "icon": icon} for name in ("Rise of the Phoenix", "Other Shield")]}


class CatalogTests(unittest.TestCase):
    """Check the art selected for each name without contacting the market."""

    def test_only_the_phoenix_uses_its_unique_art(self):
        items = catalog_update.collect(Market(), ["Test"], lambda message: None)
        self.assertEqual({name: row["art"] for name, row in items.items()}, {
            "Rise of the Phoenix": "2DItems/Offhand/Shields/Uniques/RisenPhoenix",
            "Other Shield": "2DItems/Offhand/Shields/Crest06",
        })

    def test_only_bluetongue_keeps_the_sheathed_trade_image(self):
        """§12. The alternate database supplies an outdated sword without its scabbard."""
        art = "2DItems/Weapons/OneHandWeapons/OneHandSwords/Uniques/Bluetongue"
        entries = {
            name: {"art": art, "url": "https://web.poecdn.com/test.png", "w": 2, "h": 3, "kind": "unique", "source": "Test"}
            for name in ("Bluetongue", "Other")
        }
        with (
            tempfile.TemporaryDirectory() as folder,
            patch.object(catalog_update, "collect", return_value=entries),
            patch.object(catalog_update, "leagues_of", return_value=["Test"]),
            patch.object(catalog_update, "Fetcher") as fetcher,
            patch.object(sys, "argv", ["catalog_update", "--out", folder, "--existing", folder, "--unique-pictures", "poe2db"]),
            contextlib.redirect_stdout(io.StringIO()),
        ):
            picture = Path(folder, "input.png")
            picture.write_bytes(b"fixture")
            fetcher.return_value.image.return_value = str(picture)
            catalog_update.main()
            items = json.loads(Path(folder, "catalog.json").read_text(encoding="utf-8"))["items"]
        self.assertEqual({i["nameEn"]: i["imageSource"] for i in items}, {
            "Bluetongue": entries["Bluetongue"]["url"],
            "Other": f"https://cdn.poe2db.tw/image/Art/{art}.webp",
        })
