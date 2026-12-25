"""Tests of tools/lang_report.py and of the Turkish and Arabic files. Run: python -m unittest discover -s tools -p "test_*.py" """
import contextlib
import io
import unittest

import lang_report


class Report(unittest.TestCase):
    english = {"Save": "Save", "Wifi": "Wi-Fi", "Items_other": "{0} items", "Open": "Open {0}", "Long": "Pin", "Percent": "{0}%",
               "Number": "{0} / 100", "Gone": "Gone"}

    def report(self, data, code="tr", allowed=()):
        return lang_report.language_report(self.english, {**self.english, **data}, code, set(allowed))

    def test_identical_and_missing_text_is_untranslated(self):
        data = dict(self.english)
        del data["Gone"]
        found = lang_report.language_report(self.english, data, "tr", set())["untranslated"]
        self.assertIn("Save", found)
        self.assertIn("Gone", found)

    def test_allowed_technical_and_wordless_texts_are_not_untranslated(self):
        found = self.report({}, allowed=["Wifi"])["untranslated"]
        self.assertNotIn("Wifi", found)
        self.assertNotIn("Percent", found)  # technical value, check_lang.SKIP
        self.assertNotIn("Number", found)  # no word to translate

    def test_placeholder_mismatch(self):
        found = self.report({"Open": "Aç {1}", "Items_other": "{0} öğe"})["placeholders"]
        self.assertEqual(["Open"], found)

    def test_plural_variant_is_compared_with_other(self):
        found = self.report({"Items_one": "{2} öğe", "Items_few": "bir öğe"})["placeholders"]
        self.assertEqual(["Items_one"], found)

    def test_long_short_label_is_an_overflow_risk(self):
        found = self.report({"Long": "Görev çubuğuna sabitle", "Save": "Kaydet"})["overflow"]
        self.assertEqual(["Long"], found)


class Files(unittest.TestCase):
    def test_turkish_and_arabic_have_nothing_untranslated_or_broken(self):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            code = lang_report.main([])
        self.assertEqual(0, code, out.getvalue()[-3000:])


class Inline(unittest.TestCase):
    def check(self, source, arabic_file=None):
        return [(p, english) for p, english, _ in lang_report.inline_arabic(source, arabic_file or {})]

    def test_good_call(self):
        self.assertEqual([], self.check('T("Open", "فتح")', {"Open": "فتح"}))

    def test_english_left_in_arabic(self):
        self.assertEqual([("not Arabic", "Open")], self.check('T("Open", "Open")'))

    def test_interpolation_lost(self):
        self.assertEqual([("placeholders", "Open {name}")], self.check('T("Open {name}", $"فتح")'))

    def test_interpolated_call_has_no_translation(self):
        self.assertEqual(["Size {size}"], lang_report.interpolated_calls('T($"Size {size}", $"حجم {size}") T("Size", "حجم") DeskUi.T($"{id}", 1)'))

    def test_differs_from_language_file(self):
        self.assertEqual([("differs from ar.json", "Open")], self.check('T("Open", "فتح")', {"Open": "افتح"}))


class DeskTexts(unittest.TestCase):
    def test_counts_calls_and_texts_the_files_have(self):
        source = 'Desk.L("Aç", "Open", "فتح") L("Yok", "Nope", "لا") L("x", $"a {b}", "y") Desk.L(tr, en, ar)'
        self.assertEqual({"calls": 3, "interpolated": 1, "literals": {"Open", "Nope"}}, lang_report.desk_texts(source))


if __name__ == "__main__":
    unittest.main()
