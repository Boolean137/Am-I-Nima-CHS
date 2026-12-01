using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;

namespace NimaChinesePatch
{
    [BepInPlugin("com.azure.nima.chinesepatch", "Nima Chinese Complete Patch", "1.1.0")]
    public class NimaChinesePatchPlugin : BaseUnityPlugin
    {
        private static readonly Dictionary<string, List<string>> _searchTerms = new Dictionary<string, List<string>>();
        private static readonly Dictionary<string, string> _exactTrans = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> _normTrans = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> _cleanTrans = new Dictionary<string, string>();
        private static readonly HashSet<int> _patchedFontIds = new HashSet<int>();
        private static readonly char[] _spaceSplit = new char[] { ' ', '\t', '\u3000' };
        private static readonly Regex _tagRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

        private static string _ttfPath = null;
        private static Font _markerOsFont = null;
        private static TMP_FontAsset _handwritingFont = null;
        private static bool _loggedPrefabFonts = false;
        private static BepInEx.Logging.ManualLogSource _log;

        private void Awake()
        {
            _log = Logger;
            LoadTranslations();

            try
            {
                Harmony harmony = new Harmony("com.azure.nima.chinesepatch");

                // 0. 先挂载 FontEngine.LoadFontFace 拦截（必须在 InitHandwritingFont 之前！）
                MethodInfo mLF1 = AccessTools.Method(typeof(FontEngine), "LoadFontFace", new Type[] { typeof(Font) });
                if (mLF1 != null)
                    harmony.Patch(mLF1, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "LoadFontFace1Prefix"), null);

                MethodInfo mLF2 = AccessTools.Method(typeof(FontEngine), "LoadFontFace", new Type[] { typeof(Font), typeof(int) });
                if (mLF2 != null)
                    harmony.Patch(mLF2, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "LoadFontFace2Prefix"), null);

                MethodInfo mLF3 = AccessTools.Method(typeof(FontEngine), "LoadFontFace", new Type[] { typeof(Font), typeof(int), typeof(int) });
                if (mLF3 != null)
                    harmony.Patch(mLF3, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "LoadFontFace3Prefix"), null);

                // 1. 中文 & 模糊搜索 Hook
                Type searchType = AccessTools.TypeByName("ConceptSearchTermsManager");
                if (searchType != null)
                {
                    MethodInfo mSearch = AccessTools.Method(searchType, "IsMatch", new Type[] { typeof(string), typeof(string) });
                    if (mSearch != null)
                        harmony.Patch(mSearch, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "IsMatchPostfix"));
                }

                // 2. StoryText.setStoryText
                Type storyTextType = AccessTools.TypeByName("StoryText");
                if (storyTextType != null)
                {
                    MethodInfo mSetStory = AccessTools.Method(storyTextType, "setStoryText", new Type[] { typeof(string) });
                    if (mSetStory != null)
                        harmony.Patch(mSetStory, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "SetStoryTextPrefix"), null);
                }

                // 3. BasicInkExample
                Type inkType = AccessTools.TypeByName("BasicInkExample");
                if (inkType != null)
                {
                    MethodInfo mCreateContent = AccessTools.Method(inkType, "CreateContentView", new Type[] { typeof(string), typeof(string) });
                    if (mCreateContent != null)
                        harmony.Patch(mCreateContent,
                            new HarmonyMethod(typeof(NimaChinesePatchPlugin), "CreateContentViewPrefix"),
                            new HarmonyMethod(typeof(NimaChinesePatchPlugin), "CreateContentViewPostfix"));

                    MethodInfo mSplitDirty = AccessTools.Method(inkType, "SplitDirtyMessage");
                    if (mSplitDirty != null)
                        harmony.Patch(mSplitDirty, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "SplitDirtyPostfix"));

                    MethodInfo mCreateChoice = AccessTools.Method(inkType, "CreateChoiceView", new Type[] { typeof(string), typeof(bool) });
                    if (mCreateChoice != null)
                        harmony.Patch(mCreateChoice, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "CreateChoicePrefix"), null);
                }

                // 4. LocalizedFontSwapper
                Type swapperType = AccessTools.TypeByName("LocalizedFontSwapper");
                if (swapperType != null)
                {
                    MethodInfo mSwap = AccessTools.Method(swapperType, "OnFontAssetChanged");
                    if (mSwap != null)
                        harmony.Patch(mSwap, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "OnFontSwappedPostfix"));
                }

                // 5. 修复官方 Word History 满15条旧词覆盖 Bug
                Type conceptType = AccessTools.TypeByName("Concept");
                if (conceptType != null)
                {
                    MethodInfo mSetText = AccessTools.Method(conceptType, "SetText");
                    if (mSetText != null)
                        harmony.Patch(mSetText, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "ConceptSetTextPostfix"));
                }

                InitHandwritingFont();
                SceneManager.sceneLoaded += OnSceneLoaded;

                Logger.LogInfo("NimaChinesePatch v1.1.0 loaded! SearchKeys=" + _searchTerms.Count + ", TransEntries=" + _exactTrans.Count);
            }
            catch (Exception ex)
            {
                Logger.LogError("NimaChinesePatch init error: " + ex);
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            AttachHandwritingFallbackToTargetFonts();
        }

        private void InitHandwritingFont()
        {
            try
            {
                string path = Path.Combine(Paths.PluginPath, "YangRenDongZhuShiTi-2.ttf");
                if (!File.Exists(path))
                {
                    Logger.LogWarning("Handwriting TTF not found at: " + path);
                    return;
                }
                _ttfPath = path;

                string[] osFonts = Font.GetOSInstalledFontNames();
                string baseFontName = "Arial";
                if (osFonts != null && osFonts.Length > 0)
                {
                    bool hasArial = false;
                    for (int i = 0; i < osFonts.Length; i++)
                    {
                        if (string.Equals(osFonts[i], "Arial", StringComparison.OrdinalIgnoreCase))
                        {
                            hasArial = true;
                            break;
                        }
                    }
                    if (!hasArial) baseFontName = osFonts[0];
                }

                _markerOsFont = Font.CreateDynamicFontFromOSFont(baseFontName, 36);
                if (_markerOsFont == null)
                {
                    Logger.LogWarning("Failed to create marker OS font.");
                    return;
                }
                _markerOsFont.hideFlags = HideFlags.DontUnloadUnusedAsset;
                UnityEngine.Object.DontDestroyOnLoad(_markerOsFont);

                _handwritingFont = TMP_FontAsset.CreateFontAsset(_markerOsFont, 90, 9, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true);
                if (_handwritingFont == null)
                {
                    Logger.LogWarning("TMP_FontAsset.CreateFontAsset returned null.");
                    return;
                }

                _handwritingFont.name = "YangRenDongZhuShiTi_Dynamic_SDF";
                _handwritingFont.hideFlags = HideFlags.DontUnloadUnusedAsset;
                UnityEngine.Object.DontDestroyOnLoad(_handwritingFont);

                string missing;
                bool ok = _handwritingFont.TryAddCharacters("我你是谁妈妈记住千万别做自己", out missing);
                Logger.LogInfo("Handwriting SDF created! family=" + _handwritingFont.faceInfo.familyName + " | TryAdd ok=" + ok + ", missing='" + missing + "'");
            }
            catch (Exception ex)
            {
                Logger.LogError("InitHandwritingFont failed: " + ex);
            }
        }

        private static bool LoadFontFace1Prefix(Font __0, ref FontEngineError __result)
        {
            if (__0 != null && __0 == _markerOsFont && !string.IsNullOrEmpty(_ttfPath))
            {
                __result = FontEngine.LoadFontFace(_ttfPath);
                return false;
            }
            return true;
        }

        private static bool LoadFontFace2Prefix(Font __0, int __1, ref FontEngineError __result)
        {
            if (__0 != null && __0 == _markerOsFont && !string.IsNullOrEmpty(_ttfPath))
            {
                __result = FontEngine.LoadFontFace(_ttfPath, __1);
                return false;
            }
            return true;
        }

        private static bool LoadFontFace3Prefix(Font __0, int __1, int __2, ref FontEngineError __result)
        {
            if (__0 != null && __0 == _markerOsFont && !string.IsNullOrEmpty(_ttfPath))
            {
                __result = FontEngine.LoadFontFace(_ttfPath, __1, __2);
                return false;
            }
            return true;
        }

        private static void EnsureAttachedToFont(TMP_FontAsset fa, string reason)
        {
            if (_handwritingFont == null || fa == null) return;
            if (fa == _handwritingFont) return;

            if (_handwritingFont.material != null && _handwritingFont.material.shader == null && fa.material != null)
            {
                _handwritingFont.material.shader = fa.material.shader;
            }
            if (fa.fallbackFontAssetTable == null)
            {
                fa.fallbackFontAssetTable = new List<TMP_FontAsset>();
            }
            if (!fa.fallbackFontAssetTable.Contains(_handwritingFont))
            {
                fa.fallbackFontAssetTable.Insert(0, _handwritingFont);
                if (_log != null) _log.LogInfo("Attached handwriting font to [" + fa.name + "] (" + reason + ")");
            }
            else if (fa.fallbackFontAssetTable.IndexOf(_handwritingFont) != 0)
            {
                fa.fallbackFontAssetTable.Remove(_handwritingFont);
                fa.fallbackFontAssetTable.Insert(0, _handwritingFont);
            }
            _patchedFontIds.Add(fa.GetInstanceID());
        }

        private static void AttachHandwritingFallbackToTargetFonts()
        {
            if (_handwritingFont == null) return;
            try
            {
                TMP_FontAsset[] allFonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                for (int i = 0; i < allFonts.Length; i++)
                {
                    TMP_FontAsset fa = allFonts[i];
                    if (fa == null) continue;
                    if (fa.name != null && fa.name.StartsWith("Nima SDF", StringComparison.OrdinalIgnoreCase))
                    {
                        EnsureAttachedToFont(fa, "byName");
                    }
                }
            }
            catch (Exception) { }
        }

        private static void InspectBasicInkFonts(object inkObj)
        {
            if (inkObj == null || _loggedPrefabFonts) return;
            try
            {
                _loggedPrefabFonts = true;
                Type t = inkObj.GetType();
                FieldInfo fi = t.GetField("textThought", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fi != null)
                {
                    object val = fi.GetValue(inkObj);
                    TMP_Text tmp = val as TMP_Text;
                    if (tmp == null && val is GameObject) tmp = ((GameObject)val).GetComponentInChildren<TMP_Text>(true);
                    if (tmp != null && tmp.font != null)
                    {
                        EnsureAttachedToFont(tmp.font, "textThoughtPrefab");
                    }
                }
            }
            catch (Exception) { }
        }

        private static string NormalizePunct(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r\n", "\n")
                    .Replace('\u2019', '\'')
                    .Replace('\u2018', '\'')
                    .Replace('\u201c', '"')
                    .Replace('\u201d', '"')
                    .Replace('\u00a0', ' ')
                    .Trim();
        }

        private static void AddSearchTerm(string keyUpper, string term)
        {
            if (string.IsNullOrEmpty(keyUpper) || string.IsNullOrEmpty(term)) return;
            string tUpper = term.Trim().ToUpperInvariant();
            if (tUpper.Length == 0) return;

            List<string> list;
            if (!_searchTerms.TryGetValue(keyUpper, out list))
            {
                list = new List<string>();
                _searchTerms.Add(keyUpper, list);
            }
            if (!list.Contains(tUpper)) list.Add(tUpper);

            string compact = StripPunctuation(tUpper);
            if (compact.Length > 0 && !list.Contains(compact)) list.Add(compact);
        }

        private static string StripPunctuation(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != ' ' && c != '·' && c != '-' && c != '—' && c != '_' && c != '\'' && c != '.' && c != '(' && c != ')' && c != '（' && c != '）')
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private void LoadTranslations()
        {
            try
            {
                string transRoot = Path.Combine(Paths.BepInExRootPath, "Translation");
                if (!Directory.Exists(transRoot)) return;

                string[] langDirs = Directory.GetDirectories(transRoot);
                Array.Sort(langDirs, StringComparer.OrdinalIgnoreCase);

                for (int d = 0; d < langDirs.Length; d++)
                {
                    string textDir = Path.Combine(langDirs[d], "Text");
                    if (!Directory.Exists(textDir)) continue;

                    string[] files = Directory.GetFiles(textDir, "*.txt");
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                    for (int i = 0; i < files.Length; i++)
                    {
                        string[] lines = File.ReadAllLines(files[i], Encoding.UTF8);
                        for (int j = 0; j < lines.Length; j++)
                        {
                            string line = lines[j].Trim();
                            if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;

                            int eq = line.IndexOf('=');
                            if (eq <= 0) continue;

                            string orig = line.Substring(0, eq).Replace("%3D", "=").Replace("\\n", "\n").Trim();
                            if (orig.StartsWith("r:\"") || orig.StartsWith("sr:\"")) continue;

                            string trans = line.Substring(eq + 1).Replace("%3D", "=").Replace("\\n", "\n").Trim();
                            if (orig.Length == 0 || trans.Length == 0) continue;

                            if (orig.Length <= 60)
                            {
                                string keyUpper = orig.ToUpperInvariant();
                                AddSearchTerm(keyUpper, orig);
                                AddSearchTerm(keyUpper, trans.Replace("\n", " "));
                            }

                            if (!_exactTrans.ContainsKey(orig))
                                _exactTrans[orig] = trans;

                            string norm = NormalizePunct(orig);
                            if (norm.Length > 0 && !_normTrans.ContainsKey(norm))
                                _normTrans[norm] = trans;

                            string clean = _tagRegex.Replace(norm, "").Trim();
                            if (clean.Length > 0 && !_cleanTrans.ContainsKey(clean))
                                _cleanTrans[clean] = trans;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("LoadTranslations error: " + ex);
            }
        }

        private static string TranslateDialogue(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            string trimmed = input.Replace("\r\n", "\n").Trim();
            if (trimmed.Length == 0) return input;

            string result;
            if (_exactTrans.TryGetValue(trimmed, out result)) return result;

            string norm = NormalizePunct(trimmed);
            if (_normTrans.TryGetValue(norm, out result)) return result;

            string clean = _tagRegex.Replace(norm, "").Trim();
            if (clean.Length > 0 && _normTrans.TryGetValue(clean, out result)) return result;
            if (clean.Length > 0 && _cleanTrans.TryGetValue(clean, out result)) return result;

            return input;
        }

        private static void SetStoryTextPrefix(ref string toSet)
        {
            AttachHandwritingFallbackToTargetFonts();
            toSet = TranslateDialogue(toSet);
        }

        private static void CreateContentViewPrefix(string name, ref string text)
        {
            AttachHandwritingFallbackToTargetFonts();
            text = TranslateDialogue(text);
        }

        private static void CreateContentViewPostfix(object __instance)
        {
            InspectBasicInkFonts(__instance);
            AttachHandwritingFallbackToTargetFonts();
        }

        private static void SplitDirtyPostfix(ref string text)
        {
            AttachHandwritingFallbackToTargetFonts();
            text = TranslateDialogue(text);
        }

        private static void CreateChoicePrefix(ref string text)
        {
            text = TranslateDialogue(text);
        }

        private static void OnFontSwappedPostfix()
        {
            AttachHandwritingFallbackToTargetFonts();
        }

        private static void ConceptSetTextPostfix(object __instance)
        {
            try
            {
                if (__instance == null) return;
                Component comp = __instance as Component;
                if (comp == null) return;

                Type cType = __instance.GetType();
                FieldInfo fText = cType.GetField("conceptText", BindingFlags.Instance | BindingFlags.Public);
                FieldInfo fTable = cType.GetField("keywordsLocalization", BindingFlags.Static | BindingFlags.Public);
                if (fText == null || fTable == null) return;

                string conceptText = fText.GetValue(__instance) as string;
                object table = fTable.GetValue(null);
                if (string.IsNullOrEmpty(conceptText) || table == null) return;

                MethodInfo mGetEntry = table.GetType().GetMethod("GetEntry", new Type[] { typeof(string) });
                if (mGetEntry == null) return;

                object entry = mGetEntry.Invoke(table, new object[] { conceptText });
                Behaviour locEvent = comp.GetComponent("LocalizeStringEvent") as Behaviour;
                if (locEvent == null) return;

                if (entry == null)
                {
                    if (locEvent.enabled) locEvent.enabled = false;
                    TMP_Text tmp = comp.GetComponentInChildren<TMP_Text>(true);
                    if (tmp != null) tmp.text = conceptText;
                }
                else
                {
                    if (!locEvent.enabled) locEvent.enabled = true;
                }
            }
            catch (Exception) { }
        }

        private static bool HasNonAscii(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (s[i] > 127) return true;
            return false;
        }

        private static bool IsSubsequence(string needle, string haystack)
        {
            if (needle.Length > haystack.Length) return false;
            int ni = 0;
            for (int hi = 0; hi < haystack.Length && ni < needle.Length; hi++)
                if (haystack[hi] == needle[ni]) ni++;
            return ni == needle.Length;
        }

        private static bool TokenMatchesTerm(string token, string term)
        {
            if (term.Contains(token)) return true;
            if (token.Length >= 2 && HasNonAscii(token))
                if (IsSubsequence(token, term)) return true;
            return false;
        }

        private static void IsMatchPostfix(string keyTerm, string searchUpperInvariant, ref bool __result)
        {
            if (__result) return;
            if (string.IsNullOrEmpty(keyTerm) || string.IsNullOrEmpty(searchUpperInvariant)) return;

            string query = searchUpperInvariant.Trim();
            if (query.Length == 0) return;

            string keyUpper = keyTerm.ToUpperInvariant();
            string keyCompact = StripPunctuation(keyUpper);
            List<string> terms;
            _searchTerms.TryGetValue(keyUpper, out terms);

            string[] tokens = query.Split(_spaceSplit, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return;

            for (int i = 0; i < tokens.Length; i++)
            {
                string tk = StripPunctuation(tokens[i]);
                if (tk.Length == 0) tk = tokens[i];

                bool tokenMatched = TokenMatchesTerm(tk, keyUpper) || TokenMatchesTerm(tk, keyCompact);
                if (!tokenMatched && terms != null)
                {
                    for (int j = 0; j < terms.Count; j++)
                    {
                        if (TokenMatchesTerm(tk, terms[j]))
                        {
                            tokenMatched = true;
                            break;
                        }
                    }
                }
                if (!tokenMatched) return;
            }
            __result = true;
        }
    }
}