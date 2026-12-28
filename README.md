# Corrections de la traduction française officielle (French Official Translation Fixes)

Temporary mod: ships the corrections proposed to the official French translation ([Ludeon/RimWorld-fr](https://github.com/Ludeon/RimWorld-fr)) until they are merged and released with the game. RimWorld 1.7, needs Harmony. Other languages are not affected.

Corrections come from pull requests [629](https://github.com/Ludeon/RimWorld-fr/pull/629) (texts), [630](https://github.com/Ludeon/RimWorld-fr/pull/630) (unique weapons, interactions) and [631](https://github.com/Ludeon/RimWorld-fr/pull/631) (generated names), plus six more sent on 27/12/2026, [632](https://github.com/Ludeon/RimWorld-fr/pull/632) to [637](https://github.com/Ludeon/RimWorld-fr/pull/637) (ideoligion descriptions, remaining mistakes, texts missing from the official translation, terms made consistent): 1063 entries (148 Keyed, 701 texts and 176 lists in DefInjected, 38 word files).

## Why code is needed

A mod can override Keyed entries and single DefInjected texts with a plain `Languages` folder, but not:

- **whole lists** (`rulesStrings`): `DefInjectionPackage.TryAddFullListInjection` uses `Dictionary.Add`, so a second translation of the same list throws and the rest of the file is lost;
- **word files** (`Strings`): lines are appended to the official ones, so the wrong words stay;
- the **"de le" contraction** and the **elision before a colored name**, wrong in the game code itself (see below).

## How it works

| Patch | Effect |
|---|---|
| `LoadedLanguage.LoadData` (postfix) | French only. Applies `1.7/Corrections/French.xml` to the loaded texts, before the game injects them into the Defs. |
| `LanguageWorker_French.PostProcessedInt` (transpiler) | "de le" becomes "du". Vanilla replaces it with "de". |
| `LanguageWorker_French.PostProcessedInt` (prefix) | "de Aliyeva" becomes "d'Aliyeva" when the name is colored. Vanilla only elides before a plain vowel, and finds the color tag instead. Names in "h" are left as they are ("de Harry"). |

Every correction stores the old and the new text. It is applied only when the loaded text is exactly the old one, so a text changed by a game update or by another mod is never touched. The log gives the result: `[FrenchOfficialFixes] 1063 corrections applied, 0 already in the official translation, 0 skipped`. With a DLC missing, its corrections count as skipped.

An entry without an old text is missing from the official translation (mostly content added in 1.7, shown in English). It is added only when the key is still absent, and only when its DLC is active.

The game also contracts "de le" before a verb, where "le" is a pronoun ("essayer de le tuer"). In texts written as is, the mod puts a non-breaking space between the two words so that the contraction does not apply. This covers the translations of other mods too.

Names already generated in a save are not changed. No Defs are changed in files, nothing is saved.

## Updating the corrections

After a game update, or when a pull request changes, rebuild `French.xml` from two folders laid out like the RimWorld-fr repository (texts of the game; the same with the pull requests merged):

```powershell
.\Source\Build-Corrections.ps1 -Official <folder> -Corrected <folder>
```

When the log says that all corrections are "already in the official translation", the mod is only useful for "de le" and the elision before colored names.

## Building and deploying

`dotnet build -c Release` in `Source/1.7/` (`net10.0`) → `1.7/Assemblies/`. Edit `<RimWorldPath>` and `<RimWorldModPath>` in the `.csproj` if your paths differ.

`Deploy-Mod.ps1` mirrors the mod (without sources, pdb, git files) to `<RimWorld>\Mods\FrenchOfficialFixes`. Use `-WhatIf` for a dry run.
