import hashlib
import json
import shutil
import tempfile
import unittest
from pathlib import Path
from tools import catalog


ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "translations"


class CatalogTests(unittest.TestCase):
    def test_bindings_and_coverage(self):
        lock = json.loads((ROOT / "compatibility.json").read_text())
        self.assertEqual(hashlib.sha256((SRC / "catalog.json").read_bytes()).hexdigest(), lock["catalog"])
        data = catalog.collect(SRC)
        tables = [row.split("\t") for row in data["tables.tsv"].splitlines()[1:]]
        other = [row.split("\t") for row in data["extra.tsv"].splitlines()[1:]]
        self.assertEqual((len(tables), len(other)), (176, 79))
        self.assertEqual(len({r[0] for r in tables}), 15)
        self.assertEqual(len({r[-2] for r in tables + other}), 246)
        self.assertEqual(len(data["tokens"].splitlines()), 14)
        for row in tables + other:
            self.assertRegex(row[-2], r"^[A-Za-z0-9+/]{43}=$")
        self.assertTrue(any(int(r[2]) > 2**53 for r in tables))

    def test_spacing(self):
        rows = catalog.read(SRC / "code.tsv", ["key", "en", "ru"])
        ru = {en: value for _, en, value in rows}
        self.assertEqual(ru["Collected "] + "1" + ru[" of "] + "3", "Собрано 1 из 3")
        self.assertEqual(ru["All "] + "3" + ru[" collected"], "Собрано всё: 3")
        self.assertEqual(ru["("] + "30" + ru["s)"], " (30 с)")
        self.assertEqual(ru["Save "] + "2", "Слот 2")
        self.assertEqual("10" + ru[" / s"], "10 / с")

    def test_reject_broken_edits(self):
        for name, before, after in [
            ("MainMenuStrings", "Слот {0}", "Слот"),
            ("MainMenuStrings", "\tPlay\t", "\tReplay\t"),
            ("MainMenuStrings", "play\t", "settings\t"),
            ("MainMenuStrings", "Играть", ""),
            ("PreludeStrings", "<size=84%>", "<size=99%>"),
            ("GoldenStrings", r"Вы нашли\n", "Вы нашли "),
            ("code", "\tСлот ", "\tСлот"),
            ("code", "\t collected\t\n", "\t collected\tлишнее\n"),
        ]:
            with self.subTest(section=name, before=before), tempfile.TemporaryDirectory() as work:
                copy = Path(work) / "translations"
                shutil.copytree(SRC, copy)
                path = copy / (name + ".tsv")
                source = path.read_text(encoding="utf-8")
                self.assertIn(before, source)
                catalog.write(path, source.replace(before, after, 1))
                with self.assertRaises(ValueError):
                    catalog.collect(copy)

    def test_valid_edit_reaches_package(self):
        with tempfile.TemporaryDirectory() as work:
            copy = Path(work) / "translations"
            shutil.copytree(SRC, copy)
            menu = copy / "MainMenuStrings.tsv"
            text = menu.read_text(encoding="utf-8").replace("Играть", "Начать игру", 1)
            catalog.write(menu, text)
            payload = catalog.collect(copy)["tables.tsv"]
            self.assertIn("\tНачать игру\n", payload)
            self.assertNotIn("\tPlay\t", payload)


if __name__ == "__main__":
    unittest.main()
