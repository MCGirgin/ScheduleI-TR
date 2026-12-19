using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2CppScheduleOne.Localization;
using Il2CppScheduleOne.Quests;
using Il2CppScheduleOne.UI.Settings;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.SmartFormat.PersistentVariables;
using UnityEngine.Localization.Tables;
using UnityEngine.ResourceManagement.AsyncOperations;

[assembly: MelonInfo(typeof(ScheduleITR.Core), "ScheduleITR", "0.1.1", "ScheduleITR")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace ScheduleITR
{
    public class Core : MelonMod
    {
        private const string TrCode = "tr";
        private const string TrDisplayName = "Türkçe";
        private const string SafeFormatterCode = "en-US";
        private const int MaxHookHitLogs = 6;
        private const int MaxFallbackHitLogs = 5;
        private const int MaxFallbackPatternHitLogs = 5;
        private const int MinPatternMessageLength = 8;
        private const int MaxPatternMessageLength = 400;
        private const string FallbackFileName = "tr_fallback.json";
        private const string FallbackPatternsFileName = "tr_fallback_patterns.json";

        private static readonly string[] FallbackTargetPrefixes =
        {
            "ComicNeue-Bold",
            "ComicNeue-BoldItalic",
            "fs-sevegment",
            "VPPixel-Simplified",
            "Handlee-Regular"
        };

        internal static MelonLogger.Instance Log;
        private static string _stringsPath;
        private static string _fallbackPath;
        private static string _fallbackPatternsPath;

        // collection -> (decimal id string -> tr value)
        private static Dictionary<string, Dictionary<string, string>> _trTables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        // collection -> (decimal id string -> original en value)
        private static readonly Dictionary<string, Dictionary<string, string>> _enCache =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        // English quest title -> Turkish quest title (used to repair Quest.GetQuest lookups while TR is active)
        private static readonly Dictionary<string, string> _questTitleEnToTr =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Exact English -> Turkish fallback for raw TMP_Text values that bypass Unity Localization
        private static Dictionary<string, string> _fallbackEnToTr =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Compiled regex fallbacks for dynamic EN templates containing runtime variables
        private static FallbackPattern[] _fallbackPatterns = Array.Empty<FallbackPattern>();

        private static readonly Regex TrPlaceholderRegex = new Regex(
            @"\{([A-Za-z_][A-Za-z0-9_]*|\d+)\}",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static int _fallbackHitCount;
        private static int _fallbackPatternHitCount;

        private sealed class FallbackPatternEntry
        {
            [JsonPropertyName("en")]
            public string En { get; set; }

            [JsonPropertyName("tr")]
            public string Tr { get; set; }

            [JsonPropertyName("regex")]
            public string RegexSource { get; set; }

            [JsonPropertyName("placeholders")]
            public string[] Placeholders { get; set; }
        }

        private sealed class FallbackPattern
        {
            public string En;
            public string Tr;
            public Regex Regex;
            public string[] Placeholders;
        }

        // Tracks loaded StringTable instances so switching en <-> tr or F9 reload updates live tables
        private static readonly Dictionary<string, StringTable> _loadedTables =
            new Dictionary<string, StringTable>(StringComparer.Ordinal);

        private static readonly HashSet<string> _patchedFonts =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static Locale _trLocale;
        private static Locale _enLocale;
        private static bool _localeInitialized;
        private static bool _subscribedLocaleChanged;
        private static bool _f9Available = true;
        private static int _hookHitCount;
        private static int _genHitCount;

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance;
            string dataDir = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "ScheduleITR");
            _stringsPath = Path.Combine(dataDir, "tr_strings.json");
            _fallbackPath = Path.Combine(dataDir, FallbackFileName);
            _fallbackPatternsPath = Path.Combine(dataDir, FallbackPatternsFileName);
            LoadTranslations();
            LoadFallbackTranslations();
            LoadFallbackPatterns();
            ApplyPatches();
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            TryInitializeTurkishLocale();
            EnsureFontFallbacks();
        }

        public override void OnUpdate()
        {
            if (!_localeInitialized)
            {
                TryInitializeTurkishLocale();
            }

            if (_f9Available)
            {
                try
                {
                    if (Input.GetKeyDown(KeyCode.F9))
                    {
                        Log.Msg("F9 pressed — hot-reloading tr_strings.json, tr_fallback.json and tr_fallback_patterns.json...");
                        LoadTranslations();
                        LoadFallbackTranslations();
                        LoadFallbackPatterns();
                        if (IsTurkishSelected())
                        {
                            ApplyAllLoadedTables(true);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _f9Available = false;
                    Log.Warning($"F9 hot-reload disabled: {ex.Message}");
                }
            }
        }

        internal static void LoadTranslations()
        {
            var next = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            _questTitleEnToTr.Clear();
            int entryCount = 0;

            try
            {
                if (!File.Exists(_stringsPath))
                {
                    Log.Warning($"Missing translation file: {_stringsPath}");
                    _trTables = next;
                    return;
                }

                string json = File.ReadAllText(_stringsPath, Encoding.UTF8);
                var raw = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
                if (raw != null)
                {
                    foreach (var tablePair in raw)
                    {
                        if (string.IsNullOrEmpty(tablePair.Key) || tablePair.Value == null)
                            continue;

                        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var entryPair in tablePair.Value)
                        {
                            if (!string.IsNullOrEmpty(entryPair.Key) && entryPair.Value != null)
                            {
                                entries[entryPair.Key] = entryPair.Value;
                                entryCount++;
                            }
                        }

                        if (entries.Count > 0)
                            next[tablePair.Key] = entries;
                    }
                }

                _trTables = next;
                Log.Msg($"Loaded {_trTables.Count} table(s), {entryCount} entry/entries from {_stringsPath}");
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to load {_stringsPath}: {ex}");
            }
        }

        internal static void LoadFallbackTranslations()
        {
            var next = new Dictionary<string, string>(StringComparer.Ordinal);

            try
            {
                if (string.IsNullOrEmpty(_fallbackPath) || !File.Exists(_fallbackPath))
                {
                    Log.Warning($"Missing fallback file: {_fallbackPath}");
                    _fallbackEnToTr = next;
                    return;
                }

                string json = File.ReadAllText(_fallbackPath, Encoding.UTF8);
                var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (raw != null)
                {
                    foreach (var pair in raw)
                    {
                        if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(pair.Value))
                            next[pair.Key] = pair.Value;
                    }
                }

                _fallbackEnToTr = next;
                Log.Msg($"Loaded {next.Count} fallback EN->TR entries from {_fallbackPath}");
            }
            catch (Exception ex)
            {
                _fallbackEnToTr = next;
                Log.Error($"Failed to load {_fallbackPath}: {ex}");
            }
        }

        internal static void LoadFallbackPatterns()
        {
            var next = new List<FallbackPattern>();

            try
            {
                if (string.IsNullOrEmpty(_fallbackPatternsPath) || !File.Exists(_fallbackPatternsPath))
                {
                    Log.Warning($"Missing fallback patterns file: {_fallbackPatternsPath}");
                    _fallbackPatterns = next.ToArray();
                    return;
                }

                string json = File.ReadAllText(_fallbackPatternsPath, Encoding.UTF8);
                var raw = JsonSerializer.Deserialize<List<FallbackPatternEntry>>(json);
                if (raw != null)
                {
                    for (int i = 0; i < raw.Count; i++)
                    {
                        var entry = raw[i];
                        if (entry == null
                            || string.IsNullOrEmpty(entry.RegexSource)
                            || string.IsNullOrEmpty(entry.Tr)
                            || entry.Placeholders == null
                            || entry.Placeholders.Length == 0)
                        {
                            continue;
                        }

                        try
                        {
                            var compiled = new Regex(
                                entry.RegexSource,
                                RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Singleline);
                            next.Add(new FallbackPattern
                            {
                                En = entry.En ?? string.Empty,
                                Tr = entry.Tr,
                                Regex = compiled,
                                Placeholders = entry.Placeholders,
                            });
                        }
                        catch (Exception ex)
                        {
                            Log.Warning($"Skipped invalid fallback pattern #{i}: {ex.Message}");
                        }
                    }
                }

                _fallbackPatterns = next.ToArray();
                Log.Msg($"Loaded {next.Count} fallback EN->TR pattern(s) from {_fallbackPatternsPath}");
            }
            catch (Exception ex)
            {
                _fallbackPatterns = next.ToArray();
                Log.Error($"Failed to load {_fallbackPatternsPath}: {ex}");
            }
        }

        private void ApplyPatches()
        {
            var harmony = HarmonyInstance;
            var dbType = typeof(LocalizedDatabase<StringTable, StringTableEntry>);
            var sdbType = typeof(LocalizedStringDatabase);

            TryPatch(
                harmony,
                AccessTools.Method(dbType, nameof(LocalizedDatabase<StringTable, StringTableEntry>.GetTable),
                    new[] { typeof(TableReference), typeof(Locale) }),
                prefix: nameof(GetTable_Prefix),
                postfix: nameof(GetTable_Postfix),
                label: "LocalizedDatabase<StringTable,StringTableEntry>.GetTable");

            TryPatch(
                harmony,
                AccessTools.Method(dbType, nameof(LocalizedDatabase<StringTable, StringTableEntry>.GetTableAsync),
                    new[] { typeof(TableReference), typeof(Locale) }),
                prefix: nameof(GetTableAsync_Prefix),
                postfix: nameof(GetTableAsync_Postfix),
                label: "LocalizedDatabase<StringTable,StringTableEntry>.GetTableAsync");

            TryPatch(
                harmony,
                AccessTools.Method(dbType, nameof(LocalizedDatabase<StringTable, StringTableEntry>.GetTableEntry),
                    new[] { typeof(TableReference), typeof(TableEntryReference), typeof(Locale), typeof(FallbackBehavior) }),
                prefix: nameof(GetTableEntry_Prefix),
                postfix: nameof(GetTableEntry_Postfix),
                label: "LocalizedDatabase<StringTable,StringTableEntry>.GetTableEntry");

            TryPatch(
                harmony,
                AccessTools.Method(dbType, nameof(LocalizedDatabase<StringTable, StringTableEntry>.GetTableEntryAsync),
                    new[] { typeof(TableReference), typeof(TableEntryReference), typeof(Locale), typeof(FallbackBehavior) }),
                prefix: nameof(GetTableEntryAsync_Prefix),
                postfix: nameof(GetTableEntryAsync_Postfix),
                label: "LocalizedDatabase<StringTable,StringTableEntry>.GetTableEntryAsync");

            TryPatch(
                harmony,
                AccessTools.Method(dbType, nameof(LocalizedDatabase<StringTable, StringTableEntry>.PreloadTables),
                    new[] { typeof(TableReference), typeof(Locale) }),
                prefix: nameof(PreloadTable_Prefix),
                postfix: null,
                label: "LocalizedDatabase<StringTable,StringTableEntry>.PreloadTables(TableReference,Locale)");

            TryPatch(
                harmony,
                AccessTools.Method(dbType, nameof(LocalizedDatabase<StringTable, StringTableEntry>.PreloadTables),
                    new[] { typeof(Il2CppSystem.Collections.Generic.IList<TableReference>), typeof(Locale) }),
                prefix: nameof(PreloadTables_Prefix),
                postfix: null,
                label: "LocalizedDatabase<StringTable,StringTableEntry>.PreloadTables(IList<TableReference>,Locale)");

            TryPatch(
                harmony,
                AccessTools.Method(sdbType, nameof(LocalizedStringDatabase.GetLocalizedStringAsyncInternal),
                    new[]
                    {
                        typeof(TableReference),
                        typeof(TableEntryReference),
                        typeof(Il2CppSystem.Collections.Generic.IList<Il2CppSystem.Object>),
                        typeof(Locale),
                        typeof(FallbackBehavior),
                        typeof(IVariableGroup),
                        typeof(bool)
                    }),
                prefix: nameof(GetLocalizedStringAsyncInternal_Prefix),
                postfix: null,
                label: "LocalizedStringDatabase.GetLocalizedStringAsyncInternal");

            TryPatch(
                harmony,
                AccessTools.Method(sdbType, nameof(LocalizedStringDatabase.GenerateLocalizedString),
                    new[]
                    {
                        typeof(StringTable),
                        typeof(StringTableEntry),
                        typeof(TableReference),
                        typeof(TableEntryReference),
                        typeof(Locale),
                        typeof(Il2CppSystem.Collections.Generic.IList<Il2CppSystem.Object>)
                    }),
                prefix: nameof(GenerateLocalizedString_Prefix),
                postfix: null,
                label: "LocalizedStringDatabase.GenerateLocalizedString");

            TryPatch(
                harmony,
                AccessTools.Method(typeof(LocalizationUtility), nameof(LocalizationUtility.GetSortedAvailableLocales)),
                prefix: nameof(EnsureLocale_Prefix),
                postfix: null,
                label: "LocalizationUtility.GetSortedAvailableLocales");

            TryPatch(
                harmony,
                AccessTools.Method(typeof(LanguageDropdown), "Awake"),
                prefix: nameof(EnsureLocale_Prefix),
                postfix: null,
                label: "LanguageDropdown.Awake");

            TryPatch(
                harmony,
                AccessTools.Method(typeof(Quest), "GetQuest", new[] { typeof(string) }),
                prefix: nameof(GetQuest_Prefix),
                postfix: null,
                label: "Quest.GetQuest");

            TryPatch(
                harmony,
                AccessTools.Method(typeof(TMP_Text), "set_text", new[] { typeof(string) }),
                prefix: nameof(TMPText_set_text_Prefix),
                postfix: null,
                label: "TMP_Text.set_text");
        }

        private static void TryPatch(HarmonyLib.Harmony harmony, System.Reflection.MethodInfo target, string prefix, string postfix, string label)
        {
            try
            {
                if (target == null)
                {
                    Log.Warning($"Patch target NOT FOUND: {label}");
                    return;
                }

                var pre = prefix != null ? new HarmonyMethod(typeof(Core), prefix) : null;
                var post = postfix != null ? new HarmonyMethod(typeof(Core), postfix) : null;
                harmony.Patch(target, pre, post);
                Log.Msg($"Hooked OK: {label}");
            }
            catch (Exception ex)
            {
                Log.Error($"Hook FAILED: {label} -> {ex.Message}");
            }
        }

        internal static void TryInitializeTurkishLocale()
        {
            if (_localeInitialized)
                return;

            try
            {
                var settings = LocalizationSettings.GetInstanceDontCreateDefault();
                if (settings == null)
                    return;

                var initOp = LocalizationSettings.InitializationOperation;
                if (!initOp.IsDone)
                    return;

                var available = LocalizationSettings.AvailableLocales;
                if (available == null || available.Locales == null)
                    return;

                if (_enLocale == null)
                {
                    for (int i = 0; i < available.Locales.Count; i++)
                    {
                        var loc = available.Locales[i];
                        if (loc != null && string.Equals(loc.Identifier.Code, "en", StringComparison.OrdinalIgnoreCase))
                        {
                            _enLocale = loc;
                            break;
                        }
                    }
                }

                Locale existingTr = null;
                for (int i = 0; i < available.Locales.Count; i++)
                {
                    var loc = available.Locales[i];
                    if (loc != null && string.Equals(loc.Identifier.Code, TrCode, StringComparison.OrdinalIgnoreCase))
                    {
                        existingTr = loc;
                        break;
                    }
                }

                if (existingTr != null)
                {
                    _trLocale = existingTr;
                }
                else
                {
                    _trLocale = Locale.CreateLocale(TrCode);
                    _trLocale.name = "Turkish (tr)";
                    _trLocale.LocaleName = TrDisplayName;
                    _trLocale.UseCustomFormatter = true;
                    _trLocale.CustomFormatterCode = SafeFormatterCode;
                    _trLocale.SortOrder = 100;
                    available.AddLocale(_trLocale);
                    Log.Msg($"Registered locale '{TrCode}' ({TrDisplayName}, formatter={SafeFormatterCode}, enFallback={_enLocale?.Identifier.Code ?? "NULL"})");
                }

                if (!_subscribedLocaleChanged)
                {
                    LocalizationSettings.add_SelectedLocaleChanged((Il2CppSystem.Action<Locale>)OnSelectedLocaleChanged);
                    _subscribedLocaleChanged = true;
                }

                _localeInitialized = true;

                if (IsTurkishSelected())
                {
                    ApplyAllLoadedTables(true);
                }
            }
            catch (Exception ex)
            {
                Log.Error($"TryInitializeTurkishLocale error: {ex.Message}");
            }
        }

        private static void OnSelectedLocaleChanged(Locale newLocale)
        {
            bool useTr = IsTurkish(newLocale);
            Log.Msg($"SelectedLocaleChanged -> {newLocale?.Identifier.Code ?? "null"} (applyTR={useTr}, loadedTables={_loadedTables.Count})");
            ApplyAllLoadedTables(useTr);
        }

        private static Locale GetSelectedLocaleSafe()
        {
            try
            {
                var settings = LocalizationSettings.GetInstanceDontCreateDefault();
                if (settings == null || !LocalizationSettings.InitializationOperation.IsDone)
                    return null;
                return LocalizationSettings.SelectedLocale;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsTurkish(Locale locale)
        {
            return locale != null && string.Equals(locale.Identifier.Code, TrCode, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTurkishSelected()
        {
            return IsTurkish(GetSelectedLocaleSafe());
        }

        private static bool TryRedirectToEnglish(string hookName, TableReference tableRef, ref Locale locale)
        {
            bool wasNull = locale == null;
            Locale effective = locale ?? GetSelectedLocaleSafe();
            if (!IsTurkish(effective))
                return false;

            if (_enLocale == null)
            {
                TryInitializeTurkishLocale();
                if (_enLocale == null)
                    return false;
            }

            if (_hookHitCount < MaxHookHitLogs)
            {
                _hookHitCount++;
                string col = SafeCollectionName(tableRef);
                Log.Msg($"Hook hit #{_hookHitCount}: {hookName} (table='{col}', wasNull={wasNull}, redirected tr->en)");
            }

            locale = _enLocale;
            return true;
        }

        private static string SafeCollectionName(TableReference tableRef)
        {
            try
            {
                return tableRef.TableCollectionName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        // --- Harmony Prefixes & Postfixes ---
        private static void EnsureLocale_Prefix()
        {
            if (!_localeInitialized)
                TryInitializeTurkishLocale();
        }

        private static void GetQuest_Prefix(ref string questName)
        {
            if (string.IsNullOrEmpty(questName))
                return;

            if (!IsTurkishSelected())
                return;

            if (_questTitleEnToTr.TryGetValue(questName, out string translated) && !string.IsNullOrEmpty(translated))
            {
                questName = translated;
            }
        }

        private static void TMPText_set_text_Prefix(ref string value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            // Fast path: exact dictionary lookup (O(1)).
            var fallback = _fallbackEnToTr;
            if (fallback.Count > 0 && fallback.TryGetValue(value, out string translated) && !string.IsNullOrEmpty(translated))
            {
                if (!IsTurkishSelected())
                    return;

                string exactOriginalEn = value;
                value = translated;

                if (_fallbackHitCount < MaxFallbackHitLogs)
                {
                    _fallbackHitCount++;
                    string preview = exactOriginalEn.Length > 90 ? exactOriginalEn.Substring(0, 90) + "..." : exactOriginalEn;
                    Log.Msg($"Fallback TMP_Text hit #{_fallbackHitCount}: '{preview}' -> TR");
                }
                return;
            }

            // Pattern fallback only runs for reasonable message-length strings after exact misses.
            if (value.Length < MinPatternMessageLength || value.Length > MaxPatternMessageLength)
                return;

            var patterns = _fallbackPatterns;
            if (patterns.Length == 0)
                return;

            if (!IsTurkishSelected())
                return;

            if (!TryTranslateWithFallbackPattern(value, out string patternTranslated) || string.IsNullOrEmpty(patternTranslated))
                return;

            string originalEn = value;
            value = patternTranslated;

            if (_fallbackPatternHitCount < MaxFallbackPatternHitLogs)
            {
                _fallbackPatternHitCount++;
                string preview = originalEn.Length > 90 ? originalEn.Substring(0, 90) + "..." : originalEn;
                string translatedPreview = patternTranslated.Length > 90 ? patternTranslated.Substring(0, 90) + "..." : patternTranslated;
                Log.Msg($"Pattern fallback TMP_Text hit #{_fallbackPatternHitCount}: '{preview}' -> '{translatedPreview}'");
            }
        }

        private static bool TryTranslateWithFallbackPattern(string input, out string translated)
        {
            translated = null;
            var patterns = _fallbackPatterns;

            for (int i = 0; i < patterns.Length; i++)
            {
                var pattern = patterns[i];
                if (pattern == null || pattern.Regex == null || pattern.Placeholders == null || pattern.Placeholders.Length == 0)
                    continue;

                Match match;
                try
                {
                    match = pattern.Regex.Match(input);
                }
                catch (RegexMatchTimeoutException)
                {
                    continue;
                }
                catch (Exception)
                {
                    continue;
                }

                if (!match.Success || match.Length != input.Length)
                    continue;
                if (match.Groups.Count != pattern.Placeholders.Length + 1)
                    continue;

                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                var exactFallback = _fallbackEnToTr;
                bool complete = true;
                for (int p = 0; p < pattern.Placeholders.Length; p++)
                {
                    string name = pattern.Placeholders[p];
                    string captured = match.Groups[p + 1].Value;
                    if (string.IsNullOrEmpty(name) || captured.Length == 0)
                    {
                        complete = false;
                        break;
                    }

                    // Captured values are sometimes exact table strings too (e.g. location descriptions).
                    if (exactFallback.Count > 0
                        && exactFallback.TryGetValue(captured, out string capturedTr)
                        && !string.IsNullOrEmpty(capturedTr))
                    {
                        captured = capturedTr;
                    }

                    values[name] = captured;
                }
                if (!complete)
                    continue;

                string result = TrPlaceholderRegex.Replace(pattern.Tr, m =>
                {
                    string name = m.Groups[1].Value;
                    return values.TryGetValue(name, out string replacement) ? replacement : m.Value;
                });

                if (!string.IsNullOrEmpty(result))
                {
                    translated = result;
                    return true;
                }
            }

            return false;
        }

        private static void GetTable_Prefix(TableReference tableReference, ref Locale locale, out bool __state)
        {
            __state = TryRedirectToEnglish("GetTable", tableReference, ref locale);
        }

        private static void GetTable_Postfix(StringTable __result, bool __state)
        {
            if (__result == null) return;
            RegisterAndSyncTable(__result, __state || IsTurkishSelected());
        }

        private static void GetTableAsync_Prefix(TableReference tableReference, ref Locale locale, out bool __state)
        {
            __state = TryRedirectToEnglish("GetTableAsync", tableReference, ref locale);
        }

        private static void GetTableAsync_Postfix(AsyncOperationHandle<StringTable> __result, bool __state)
        {
            try
            {
                if (__result.IsDone)
                {
                    var table = __result.Result;
                    if (table != null)
                        RegisterAndSyncTable(table, __state || IsTurkishSelected());
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"GetTableAsync_Postfix error: {ex.Message}");
            }
        }

        private static void GetTableEntry_Prefix(TableReference tableReference, ref Locale locale, out bool __state)
        {
            __state = TryRedirectToEnglish("GetTableEntry", tableReference, ref locale);
        }

        private static void GetTableEntry_Postfix(LocalizedDatabase<StringTable, StringTableEntry>.TableEntryResult __result, bool __state)
        {
            var table = __result.Table;
            if (table != null)
                RegisterAndSyncTable(table, __state || IsTurkishSelected());
        }

        private static void GetTableEntryAsync_Prefix(TableReference tableReference, ref Locale locale, out bool __state)
        {
            __state = TryRedirectToEnglish("GetTableEntryAsync", tableReference, ref locale);
        }

        private static void GetTableEntryAsync_Postfix(AsyncOperationHandle<LocalizedDatabase<StringTable, StringTableEntry>.TableEntryResult> __result, bool __state)
        {
            try
            {
                if (__result.IsDone)
                {
                    var table = __result.Result.Table;
                    if (table != null)
                        RegisterAndSyncTable(table, __state || IsTurkishSelected());
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"GetTableEntryAsync_Postfix error: {ex.Message}");
            }
        }

        private static void PreloadTable_Prefix(TableReference tableReference, ref Locale locale)
        {
            TryRedirectToEnglish("PreloadTables(single)", tableReference, ref locale);
        }

        private static void PreloadTables_Prefix(ref Locale locale)
        {
            TryRedirectToEnglish("PreloadTables(list)", default, ref locale);
        }

        private static void GetLocalizedStringAsyncInternal_Prefix(TableReference tableReference, ref Locale locale)
        {
            TryRedirectToEnglish("GetLocalizedStringAsyncInternal", tableReference, ref locale);
        }

        private static void GenerateLocalizedString_Prefix(StringTable table, StringTableEntry entry, TableReference tableReference, Locale locale)
        {
            if (table == null) return;
            bool useTr = IsTurkish(locale) || IsTurkishSelected();
            if (_genHitCount < 3 && useTr)
            {
                _genHitCount++;
                Log.Msg($"GenerateLocalizedString hit #{_genHitCount}: table='{table.TableCollectionName}', entryId='{entry?.KeyId.ToString(CultureInfo.InvariantCulture) ?? "null"}', useTr={useTr}");
            }
            RegisterAndSyncTable(table, useTr);
        }

        private static void RegisterAndSyncTable(StringTable table, bool applyTr)
        {
            string collection = table.TableCollectionName;
            if (string.IsNullOrEmpty(collection))
                return;

            _loadedTables[collection] = table;
            SyncTable(collection, table, applyTr);
        }

        private static void ApplyAllLoadedTables(bool applyTr)
        {
            foreach (var pair in _loadedTables)
            {
                if (pair.Value == null) continue;
                try
                {
                    SyncTable(pair.Key, pair.Value, applyTr);
                }
                catch (Exception ex)
                {
                    Log.Warning($"SyncTable error on '{pair.Key}': {ex.Message}");
                }
            }
        }

        private static void SyncTable(string collection, StringTable table, bool applyTr)
        {
            if (!_trTables.TryGetValue(collection, out var trMap) || trMap.Count == 0)
            {
                if (!applyTr && _enCache.TryGetValue(collection, out var oldCache))
                {
                    foreach (var pair in oldCache)
                    {
                        if (long.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out long keyId))
                        {
                            var entry = table.GetEntry(keyId);
                            if (entry != null) entry.Value = pair.Value;
                        }
                    }
                }
                return;
            }

            if (!_enCache.TryGetValue(collection, out var enMap))
            {
                enMap = new Dictionary<string, string>(StringComparer.Ordinal);
                _enCache[collection] = enMap;
            }

            bool isQuestsTable = string.Equals(collection, "Quests", StringComparison.Ordinal);

            foreach (var pair in trMap)
            {
                if (!long.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out long keyId))
                    continue;

                var entry = table.GetEntry(keyId);
                if (entry == null)
                    continue;

                string idStr = entry.KeyId.ToString(CultureInfo.InvariantCulture);
                if (!enMap.ContainsKey(idStr))
                {
                    enMap[idStr] = entry.Value;
                }

                if (isQuestsTable)
                {
                    string entryKey = entry.Key;
                    bool isQuestTitleKey = !string.IsNullOrEmpty(entryKey)
                        && entryKey.StartsWith("Quest_", StringComparison.Ordinal)
                        && entryKey.EndsWith(".Title", StringComparison.Ordinal)
                        && !entryKey.Contains(".Entry", StringComparison.Ordinal);

                    if (isQuestTitleKey)
                    {
                        string enValue = enMap[idStr];
                        string trValue = pair.Value;
                        if (!string.IsNullOrEmpty(enValue) && !string.IsNullOrEmpty(trValue)
                            && !string.Equals(enValue, trValue, StringComparison.Ordinal))
                        {
                            _questTitleEnToTr.TryAdd(enValue, trValue);
                        }
                    }
                }

                if (applyTr)
                {
                    entry.Value = pair.Value;
                }
                else if (enMap.TryGetValue(idStr, out string origEn))
                {
                    entry.Value = origEn;
                }
            }
        }

        private static void EnsureFontFallbacks()
        {
            try
            {
                var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                if (fonts == null || fonts.Length == 0)
                    return;

                TMP_FontAsset fallback = null;
                TMP_FontAsset libFallback = null;
                for (int i = 0; i < fonts.Length; i++)
                {
                    var f = fonts[i];
                    if (f == null) continue;
                    if (string.Equals(f.name, "OpenSans-SemiBold SDF", StringComparison.OrdinalIgnoreCase))
                        fallback = f;
                    else if (string.Equals(f.name, "LiberationSans SDF - Fallback", StringComparison.OrdinalIgnoreCase))
                        libFallback = f;
                }

                fallback ??= libFallback;
                if (fallback == null)
                    return;

                for (int i = 0; i < fonts.Length; i++)
                {
                    var f = fonts[i];
                    if (f == null || f == fallback) continue;
                    string fname = f.name ?? string.Empty;
                    if (_patchedFonts.Contains(fname)) continue;

                    bool isTarget = false;
                    for (int p = 0; p < FallbackTargetPrefixes.Length; p++)
                    {
                        if (fname.StartsWith(FallbackTargetPrefixes[p], StringComparison.OrdinalIgnoreCase))
                        {
                            isTarget = true;
                            break;
                        }
                    }

                    if (!isTarget) continue;

                    var table = f.fallbackFontAssetTable;
                    if (table == null)
                    {
                        table = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                        f.fallbackFontAssetTable = table;
                    }

                    bool alreadyPresent = false;
                    for (int j = 0; j < table.Count; j++)
                    {
                        if (table[j] == fallback)
                        {
                            alreadyPresent = true;
                            break;
                        }
                    }

                    if (!alreadyPresent)
                    {
                        table.Add(fallback);
                        Log.Msg($"Added '{fallback.name}' fallback to '{fname}'");
                    }

                    _patchedFonts.Add(fname);
                }
            }
            catch (Exception ex)
            {
                Log.Warning($"EnsureFontFallbacks error: {ex.Message}");
            }
        }
    }
}
