# Contributing

Reports of problems and ideas go into the [issues](../../issues/new/choose). For larger changes, open an issue before you write code.

## Building

Windows and the .NET 10 SDK are all it needs:

```
dotnet build DiGii.TerrainStudio.slnx -c Release
dotnet test --solution DiGii.TerrainStudio.slnx -c Release
```

Tests that need the game's files on a project drive skip themselves without them.
[docs/DESIGN.md](docs/DESIGN.md) says how the program is built and why.

## The manual

Its pages are the Markdown files in `docs/guide`, in [English](docs/guide/en/SUMMARY.md) and in [German](docs/guide/de/SUMMARY.md). The program shows the same files (F1), so change them there and nowhere else.

- A new page also needs a line in `SUMMARY.md`. A page about a tool or window is opened by F1 through `GuideViewModel.PageFor` or `GuideWindow.PageOf`.
- The program understands headings, lists, tables, pictures, links, bold, italic and code. The tests say so if a page uses more.
- Keys are written as `<kbd>T</kbd>`, by their name on an American keyboard. The program shows them as the reader has set them.
- A page has the same links, pictures, lists and keys in both languages. If you only know one of them, change that one and say so in the pull request.
- Pictures lie in `docs/guide/pictures`. No folders or names of your PC should be seen on them.

## Languages

The English texts stand in the code: `Tr("Pick a model")`, or `{Tr 'Pick a model'}` in a view. The German ones are in [de.json](src/DiGii.TerrainStudio.Core/Language/de.json), by the English text.

- A new or changed English text needs its German one there. The tests list those that are missing or no longer used.
- `{0}`, `{1}` are the values in the text. `{0|Objekt|Objekte}` is the word for one and for more of value 0, `"#tree": "Baum|Bäume"` the same for counted things.
- When one English word needs two German ones, tell them apart in the code: `Tr("Cut||and paste")`. What follows `||` is not shown.
- With `DTS_LANGUAGE=de` in the environment the tests run in German. Most look for English words and fail then; `LanguageTests` and `GermanTests` have to pass. `DTS_TEST_SHOTS` names a folder for pictures of the windows, and `DTS_CUT_TEXTS` a file that gets the texts that do not fit.
- For another language, add its file beside `de.json`, its name in `Texts.All`, and its pages in `docs/guide`.

## Titles of commits and pull requests

The change log of a release is made from them, so they say where and what:

```
Roads - Fix a junction without a crossing
Surfaces - Add a brush that keeps roads clear
Views - Improve the speed of forests far away
```

| First word after the dash | In the change log under |
|---|---|
| Add | ADDED |
| Fix | FIXED |
| Improve | IMPROVED |
| Change, Remove and all others | CHANGED |
| anything, with `Translation -` in front | TRANSLATIONS |

Titles that start with `Build`, `Docs`, `Tests` or `CI`, and commits with `[skip changelog]` in the text, are left out.

## Making a release

1. For a word before the list, write `docs/releases/<version>.md` and push it. It is optional, but the first release needs it.
2. On GitHub: Actions › Release › Run workflow. Type the version (`0.9.1`, or `0.9.1-beta.1` for a test version).
3. The release waits as a draft under Releases. Read it, change what you like, and press Publish. Installed programs find it from then on.

`tools/pack.sh` makes the same files on your own PC, without uploading anything.
