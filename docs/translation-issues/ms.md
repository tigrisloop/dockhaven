DRAFT, not opened. Review it, then create the issue yourself on GitHub.

**Title:** Native-speaker review of the Malay translation (Bahasa Melayu)
**Labels:** help wanted, good first issue, translation

---

Malay (Bahasa Melayu, `ms`) is machine translated and needs review by a native speaker.

**How:** run Dockhaven in your language (Settings, Language, then search for "Bahasa Melayu"), note texts that are wrong, awkward or too long for their button, then fix them in `Assets/Lang/ms.json` (editing on GitHub is enough) and open a pull request. Keep `{0}` placeholders and the word Dockhaven. See [CONTRIBUTING.md](../blob/main/CONTRIBUTING.md#translations).

Comment with the part you are taking so we do not duplicate work. Run `python tools/check_lang.py` before you send the change if you can; CI runs it too.
