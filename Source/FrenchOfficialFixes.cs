using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HarmonyLib;
using Verse;

namespace FrenchOfficialFixes
{
    public class FrenchOfficialFixesMod : Mod
    {
        // Built by Source\Build-Corrections.ps1. Outside "Languages" on purpose: the game would load it as a translation.
        private const string CorrectionsFile = "Corrections/French.xml";

        internal static string CorrectionsPath;

        private static bool patched;

        public FrenchOfficialFixesMod(ModContentPack content) : base(content)
        {
            CorrectionsPath = content.foldersToLoadDescendingOrder
                .Select(folder => Path.Combine(folder, CorrectionsFile))
                .FirstOrDefault(File.Exists);

            // mod classes are created again when the language is changed in game
            if (patched)
                return;
            patched = true;
            var harmony = new Harmony("dibolic.FrenchOfficialFixes");
            TryPatch(harmony, typeof(Patch_LoadedLanguage_LoadData));
            TryPatch(harmony, typeof(Patch_LanguageWorker_French));
            TryPatch(harmony, typeof(Patch_LanguageWorker_French_TaggedElision));
        }

        private static void TryPatch(Harmony harmony, Type patch)
        {
            try
            {
                harmony.CreateClassProcessor(patch).Patch();
            }
            catch (Exception ex)
            {
                Log.Warning("[FrenchOfficialFixes] " + patch.Name + " not applied, the game is left unchanged: " + ex.Message);
            }
        }
    }

    /// <summary>Corrects the French texts once they are loaded, before they are injected into the defs.</summary>
    [HarmonyPatch(typeof(LoadedLanguage), nameof(LoadedLanguage.LoadData))]
    internal static class Patch_LoadedLanguage_LoadData
    {
        private static void Prefix(bool ___dataIsLoaded, out bool __state) => __state = ___dataIsLoaded;

        // First: SecondLanguage fills the missing texts with those of another language in its own postfix,
        // and a text that is already there would then look like a translation to leave alone.
        [HarmonyPriority(Priority.First)]
        private static void Postfix(LoadedLanguage __instance, bool __state)
        {
            // LoadData returns at once when the language is already loaded
            if (__state || __instance.LegacyFolderName != "French")
                return;
            try
            {
                if (FrenchOfficialFixesMod.CorrectionsPath == null)
                    Log.Warning("[FrenchOfficialFixes] Corrections file not found.");
                else
                    Log.Message("[FrenchOfficialFixes] " + Corrections.Apply(__instance, XDocument.Load(FrenchOfficialFixesMod.CorrectionsPath, LoadOptions.PreserveWhitespace)));
                PronounGuard.Protect(__instance);
            }
            catch (Exception ex)
            {
                Log.Warning("[FrenchOfficialFixes] Corrections not applied: " + ex);
            }
        }
    }

    /// <summary>
    /// Replaces a text only when it is still the official one the correction was written for: a text
    /// changed by a game update or by another mod is never touched.
    /// </summary>
    internal static class Corrections
    {
        internal struct Summary
        {
            public int applied, upToDate, skipped;

            public override string ToString() =>
                $"{applied} corrections applied, {upToDate} already in the official translation, {skipped} skipped (text changed by the game or by another mod, or DLC not active).";
        }

        private enum Result { Applied, UpToDate, Skipped }

        internal static Summary Apply(LoadedLanguage language, XDocument document)
        {
            var summary = new Summary();
            var packages = new Dictionary<string, DefInjectionPackage>();
            foreach (DefInjectionPackage package in language.defInjections)
                packages[package.defType.Name] = package;

            foreach (XElement item in document.Root.Elements())
            {
                string key = item.Attribute("key").Value;
                XElement oldValue = item.Element("old");
                XElement newValue = item.Element("new");
                Result result = Result.Skipped;
                // a text without <old> is missing from the official translation: only added when its DLC is there
                if (oldValue == null && !ModuleActive(item.Attribute("module").Value))
                {
                    summary.skipped++;
                    continue;
                }
                switch (item.Name.LocalName)
                {
                    case "Keyed":
                        result = ApplyKeyed(language, key, oldValue?.Value, newValue.Value);
                        break;
                    case "Def":
                        if (packages.TryGetValue(item.Attribute("type").Value, out DefInjectionPackage target))
                            result = ApplyInjection(target, key, oldValue, newValue);
                        break;
                    case "Strings":
                        result = ApplyStrings(language, key, oldValue == null ? null : Items(oldValue), Items(newValue));
                        break;
                }
                switch (result)
                {
                    case Result.Applied: summary.applied++; break;
                    case Result.UpToDate: summary.upToDate++; break;
                    default: summary.skipped++; break;
                }
            }
            return summary;
        }

        private static List<string> Items(XElement value) => value.Elements("li").Select(li => li.Value).ToList();

        private static Result ApplyKeyed(LoadedLanguage language, string key, string oldText, string newText)
        {
            if (!language.keyedReplacements.TryGetValue(key, out var entry))
                return oldText == null ? AddKeyed(language, key, newText) : Result.Skipped;
            if (entry.value == newText)
                return Result.UpToDate;
            if (entry.isPlaceholder || entry.value != oldText)
                return Result.Skipped;
            entry.value = newText;
            return Result.Applied;
        }

        private static bool ModuleActive(string module) =>
            module == "Core" || ModsConfig.IsActive("ludeon.rimworld." + module.ToLowerInvariant());

        // Text missing from the official translation (new content of the game): the game would show the English one
        private static Result AddKeyed(LoadedLanguage language, string key, string newText)
        {
            language.keyedReplacements.Add(key, new LoadedLanguage.KeyedReplacement
            {
                key = key,
                value = newText,
                fileSource = "FrenchOfficialFixes",
                fileSourceFullPath = FrenchOfficialFixesMod.CorrectionsPath
            });
            return Result.Applied;
        }

        private static Result ApplyInjection(DefInjectionPackage package, string key, XElement oldValue, XElement newValue)
        {
            if (!package.injections.TryGetValue(key, out var injection))
                return oldValue == null ? AddInjection(package, key, newValue) : Result.Skipped;
            if (injection.isPlaceholder || injection.injected)
                return Result.Skipped;
            if (newValue.HasElements)
            {
                if (!injection.IsFullListInjection)
                    return Result.Skipped;
                List<string> newItems = Items(newValue);
                if (injection.fullListInjection.SequenceEqual(newItems))
                    return Result.UpToDate;
                if (oldValue == null || !injection.fullListInjection.SequenceEqual(Items(oldValue)))
                    return Result.Skipped;
                injection.fullListInjection = newItems;
                injection.fullListInjectionComments = null;
                return Result.Applied;
            }
            if (injection.IsFullListInjection)
                return Result.Skipped;
            if (injection.injection == newValue.Value)
                return Result.UpToDate;
            if (oldValue == null || injection.injection != oldValue.Value)
                return Result.Skipped;
            injection.injection = newValue.Value;
            return Result.Applied;
        }

        // Text missing from the official translation
        private static Result AddInjection(DefInjectionPackage package, string key, XElement newValue)
        {
            // the game refuses a whole list next to translations of its elements
            if (package.injections.Keys.Any(k => k.StartsWith(key + ".", StringComparison.Ordinal)))
                return Result.Skipped;
            package.injections.Add(key, new DefInjectionPackage.DefInjection
            {
                path = key,
                nonBackCompatiblePath = key,
                fileSource = "FrenchOfficialFixes",
                injection = newValue.HasElements ? null : newValue.Value,
                fullListInjection = newValue.HasElements ? Items(newValue) : null
            });
            return Result.Applied;
        }

        // The game appends the word files of every mod to the official one: only the official block is replaced.
        private static Result ApplyStrings(LoadedLanguage language, string key, List<string> oldLines, List<string> newLines)
        {
            if (!language.stringFiles.TryGetValue(key, out List<string> lines))
            {
                if (oldLines != null)
                    return Result.Skipped;
                language.stringFiles.Add(key, newLines);
                return Result.Applied;
            }
            if (IndexOfBlock(lines, newLines) >= 0)
                return Result.UpToDate;
            if (oldLines == null)
                return Result.Skipped;
            int start = IndexOfBlock(lines, oldLines);
            if (start < 0)
                return Result.Skipped;
            lines.RemoveRange(start, oldLines.Count);
            lines.InsertRange(start, newLines);
            return Result.Applied;
        }

        private static int IndexOfBlock(List<string> lines, List<string> block)
        {
            for (int start = 0; start + block.Count <= lines.Count; start++)
            {
                int i = 0;
                while (i < block.Count && lines[start + i] == block[i])
                    i++;
                if (i == block.Count)
                    return start;
            }
            return -1;
        }
    }

    /// <summary>
    /// The game contracts "de le" and "à le" everywhere, including before a verb, where "le" is a pronoun
    /// ("de le tuer"). In a text written as is, a non-breaking space keeps the two words apart: the regexes
    /// of the game look for a normal space. Contractions built from symbols are not concerned.
    /// </summary>
    internal static class PronounGuard
    {
        private static readonly Regex PronounBeforeVerb = new Regex(
            @"\b(de|à) (les?) (?!(?:dernier|premier|fer|danger|cimetière|titre|nombre|genre|reste|maître|monstre)s?\b)(?=\p{L}+(?:er|ir|ïr|re)\b)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        internal static int Protect(LoadedLanguage language)
        {
            int count = 0;
            foreach (var entry in language.keyedReplacements.Values)
                entry.value = Protect(entry.value, ref count);
            foreach (DefInjectionPackage package in language.defInjections)
            {
                foreach (var injection in package.injections.Values)
                {
                    if (injection.injected)
                        continue;
                    if (injection.IsFullListInjection)
                    {
                        List<string> items = injection.fullListInjection;
                        for (int i = 0; i < items.Count; i++)
                            items[i] = Protect(items[i], ref count);
                    }
                    else
                        injection.injection = Protect(injection.injection, ref count);
                }
            }
            return count;
        }

        private static string Protect(string text, ref int count)
        {
            if (text == null || text.IndexOf(" le", StringComparison.OrdinalIgnoreCase) < 0)
                return text;
            string result = PronounBeforeVerb.Replace(text, "$1\u00A0$2 ");
            if (result != text)
                count++;
            return result;
        }
    }

    /// <summary>"de le" becomes "du" instead of "de" ("de les" already becomes "des").</summary>
    [HarmonyPatch(typeof(LanguageWorker_French), "PostProcessedInt")]
    internal static class Patch_LanguageWorker_French
    {
        private const string VanillaReplacement = "$1$2";

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = instructions.ToList();
            MethodInfo replace = AccessTools.Method(typeof(Regex), nameof(Regex.Replace), new[] { typeof(string), typeof(string) });
            int index = codes.FindIndex(c => c.opcode == OpCodes.Ldstr && (string)c.operand == VanillaReplacement);
            if (index < 0 || index + 1 >= codes.Count || !codes[index + 1].Calls(replace))
            {
                Log.Warning("[FrenchOfficialFixes] \"de le\" replacement not found in LanguageWorker_French, left unchanged (fixed by the game?).");
                return codes;
            }
            codes[index + 1].opcode = OpCodes.Call;
            codes[index + 1].operand = AccessTools.Method(typeof(Patch_LanguageWorker_French), nameof(Contract));
            return codes;
        }

        private static string Contract(Regex deLe, string text, string replacement) => deLe.Replace(text, match =>
        {
            string e = match.Groups[2].Value;
            if (e.Length != 1)
                return match.Result(replacement);
            return match.Groups[1].Value + (e == "E" ? "U" : "u");
        });
    }

    /// <summary>
    /// "de Aliyeva" becomes "d'Aliyeva" when the name is colored: the game looks for a vowel right after the
    /// space and finds the color tag instead. "h" is left out, as it is often aspirated in names ("de Harry").
    /// </summary>
    [HarmonyPatch(typeof(LanguageWorker_French), "PostProcessedInt")]
    internal static class Patch_LanguageWorker_French_TaggedElision
    {
        // a tag is either resolved (<color=...>) or not yet ((*Name))
        private static readonly Regex ElisionBeforeTag = new Regex(
            @"\b(?:([cdjlmnst]|qu|quoiqu|lorsqu)e|(l)a) ((?:<color=[^>]*>|\(\*[^)]*\))+)(?=[aàâäæeéèêëiîïoôöœuùüû])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static void Prefix(ref string str)
        {
            if (str != null && (str.Contains(" <color=") || str.Contains(" (*")))
                str = ElisionBeforeTag.Replace(str, "$1$2'$3");
        }
    }
}
