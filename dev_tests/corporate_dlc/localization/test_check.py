"""Regression cases for literal percent labels and the two formatting styles in the DLC."""
import json
from pathlib import Path
import tempfile
import unittest

from check import audit, audit_calls, signature


class CatalogChecks(unittest.TestCase):
    def test_positional_formats(self):
        self.assertEqual(signature("Quarterly payout (%)"), ([], {}, 0))
        self.assertEqual(signature("%s %+.1f%% / %.2f"), (["%s", "%+.1f", "%.2f"], {}, 1))
        self.assertNotEqual(signature("%s %d"), signature("%d %s"))
        self.assertNotEqual(signature("%.2f"), signature("%.1f"))
        for text in ("%.1f%", "%q", "%d %"):
            with self.subTest(text=text), self.assertRaises(ValueError):
                signature(text)

    def test_named_formats(self):
        self.assertEqual(signature("{months} / {cost}"), signature("{cost} / {months}"))
        self.assertNotEqual(signature("{cash} {cash}"), signature("{cash}"))
        with self.assertRaises(ValueError):
            signature("{month")

    def test_gdscript_key_expressions_and_bilingual_leftovers(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "group_desk.gd"
            path.write_text('''func t(key: String) -> String:
    return model.get_locale().text(key)
func draw(id):
    d.t("save." +
        "saved")
    model.get_locale().text("save." + "absent")
    model.get_locale().text("save." + id)
    t("English", "other")
    label.text = "静态文案"
    var example = 't("example.only")'
    # t("comment.only")
    return t("save.saved") + id
''', "utf-8")
            failures = audit_calls(path, {"save.saved"})
            self.assertEqual(len(failures), 4, failures)
            self.assertIn("missing text key save.absent", failures[0])
            self.assertIn("unchecked dynamic key", failures[1])
            self.assertIn("legacy bilingual call", failures[2])
            self.assertIn("inline UI text", failures[3])

    def test_reports_keys_formats_and_duplicate_definitions(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "locales").mkdir()
            (root / "scripts").mkdir()
            (root / "scripts/guide.gd").write_text('return d.t("missing.in.both")', "utf-8")
            for lang, table in [("en", {"row": "%d", "only.en": "extra"}), ("zh", {"row": "%s"})]:
                (root / f"locales/{lang}.json").write_text(json.dumps(table), "utf-8")
            errors = "\n".join(audit(root)[1])
            for part in ("row: placeholders differ", "only.en: missing zh", "missing text key missing.in.both"):
                self.assertIn(part, errors)
            (root / "locales/en.json").write_text('{"row": "a", "row": "b"}', "utf-8")
            self.assertIn("duplicate key 'row'", "\n".join(audit(root)[1]))


if __name__ == "__main__":
    unittest.main()
