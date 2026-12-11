DRAFT, not opened. Review it, then create the issue yourself on GitHub.

**Title:** Native-speaker review of the Hebrew translation (עברית)
**Labels:** help wanted, good first issue, translation

---

Hebrew (עברית, `he`) is machine translated and needs review by a native speaker.

**How:** run Dockhaven in your language (Settings, Language, then search for "עברית"), note texts that are wrong, awkward or too long for their button, then fix them in `Assets/Lang/he.json` (editing on GitHub is enough) and open a pull request. Keep `{0}` placeholders and the word Dockhaven. See [CONTRIBUTING.md](../blob/main/CONTRIBUTING.md#translations).

Hebrew has more than two plural forms. Check the count texts (for example `ShelfCount.one`, `ShelfCount.few`, `ShelfCount.other`) read correctly for 1, 2, 5, 21 and so on.

Hebrew is written right to left. Please also check that the layout mirrors correctly and that numbers and English words such as Dockhaven sit in the right place in a sentence.

Comment with the part you are taking so we do not duplicate work. Run `python tools/check_lang.py` before you send the change if you can; CI runs it too.
