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
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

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
        private static Font _cjkOsFont = null;
        private static string _cjkFontPath = null;
        private static TMP_FontAsset _cjkFallbackFont = null;
        private static bool _loggedCjkFallback = false;
        private static readonly Dictionary<string, string> _categoryByZh = new Dictionary<string, string>
        {
            { "肉体与健康", "Body & Health" }, { "身体与健康", "Body & Health" },
            { "生与死", "Life & Death" }, { "生死", "Life & Death" },
            { "心理", "Mental" }, { "地点", "Locations" }, { "自然", "Nature" },
            { "物品", "Objects" }, { "人际关系", "Relationships" },
            { "预兆", "Prophetic" }, { "预言", "Prophetic" },
            { "番茄男孩", "Tomato Boy" }, { "收藏", "Favourite" }
        };
        private static readonly Dictionary<string, string> _textureFiles = new Dictionary<string, string>
        {
            { "DiaryPages", "DiaryPages.png" }, { "DiaryPages_Night", "DiaryPages_Night.png" },
            { "Basement_Corkboard", "Basement_Corkboard.png" }
        };
        private static readonly Dictionary<string, Texture2D> _texturesByFile = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<Sprite, Sprite> _zhByOriginal = new Dictionary<Sprite, Sprite>();
        private static readonly Dictionary<Sprite, Sprite> _originalByZh = new Dictionary<Sprite, Sprite>();
        private static readonly List<SpriteRenderer> _trackedRenderers = new List<SpriteRenderer>();
        private static bool _originalArtworkMode;
        private static HotkeyRunner _hotkeyHost;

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

                // 6. 中文分类筛选：调用期间使用英文内部键，随后恢复中文显示。
                Type wordBankType = AccessTools.TypeByName("WordBank");
                if (wordBankType != null)
                {
                    MethodInfo mFilter = AccessTools.Method(wordBankType, "ddfilter", new Type[] { typeof(int) });
                    if (mFilter != null)
                        harmony.Patch(mFilter, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "FilterPrefix"),
                            new HarmonyMethod(typeof(NimaChinesePatchPlugin), "FilterPostfix"));
                }

                // 7. 日记与软木板定点替换，不扫描其他场景贴图。
                Type diaryType = AccessTools.TypeByName("DiaryController");
                if (diaryType != null)
                {
                    MethodInfo mEnable = AccessTools.Method(diaryType, "OnEnable", Type.EmptyTypes);
                    if (mEnable != null)
                        harmony.Patch(mEnable, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "DiaryPostfix"));
                    MethodInfo mFadeIn = AccessTools.Method(diaryType, "FadeIn", Type.EmptyTypes);
                    if (mFadeIn != null)
                        harmony.Patch(mFadeIn, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "DiaryPostfix"));
                }
                Type roomType = AccessTools.TypeByName("RoomSection");
                if (roomType != null)
                {
                    MethodInfo mEnter = AccessTools.Method(roomType, "EnterRoomSection", Type.EmptyTypes);
                    if (mEnter != null)
                        harmony.Patch(mEnter, null, new HarmonyMethod(typeof(NimaChinesePatchPlugin), "RoomSectionPostfix"));
                }

                InitHandwritingFont();
                InitDynamicCjkFallbackFont();
                SceneManager.sceneLoaded += OnSceneLoaded;
                AttachDynamicCjkFallback();
                if (_hotkeyHost == null)
                {
                    GameObject host = new GameObject("___NimaChinesePatchHost");
                    host.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(host);
                    _hotkeyHost = host.AddComponent<HotkeyRunner>();
                }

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
            AttachDynamicCjkFallback();
        }

        private static void InitDynamicCjkFallbackFont()
        {
            string fontDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string[] installed = Font.GetOSInstalledFontNames();
            string baseFontName = "Arial";
            if (installed != null && installed.Length > 0 && !Array.Exists(installed,
                name => string.Equals(name, baseFontName, StringComparison.OrdinalIgnoreCase)))
                baseFontName = installed[0];
            string[] preferred = { "msyh.ttc", "Deng.ttf", "simhei.ttf", "simsun.ttc" };
            foreach (string fileName in preferred)
            {
                string fontPath = Path.Combine(fontDirectory, fileName);
                if (string.IsNullOrEmpty(fontDirectory) || !File.Exists(fontPath)) continue;
                Font osFont = null;
                TMP_FontAsset fa = null;
                bool accepted = false;
                try
                {
                    // Route the distinct marker before TMP first asks FontEngine to load its face.
                    osFont = Font.CreateDynamicFontFromOSFont(baseFontName, 34);
                    if (osFont == null) continue;
                    _cjkOsFont = osFont;
                    _cjkFontPath = fontPath;
                    fa = TMP_FontAsset.CreateFontAsset(_cjkOsFont, 90, 9, GlyphRenderMode.SDFAA,
                        2048, 2048, AtlasPopulationMode.Dynamic, true);
                    if (fa == null) continue;
                    fa.isMultiAtlasTexturesEnabled = true;
                    FaceInfo faceInfo = fa.faceInfo;
                    faceInfo.scale = 0.85f;
                    fa.faceInfo = faceInfo;
                    string missing;
                    bool ok = fa.TryAddCharacters("中文存档设置新", out missing);
                    if (!ok || !string.IsNullOrEmpty(missing)) continue;
                    _cjkOsFont.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(_cjkOsFont);
                    fa.name = "NimaDynamicCJK_SDF";
                    fa.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    UnityEngine.Object.DontDestroyOnLoad(fa);
                    _cjkFallbackFont = fa;
                    accepted = true;
                    _log.LogInfo("Dynamic CJK fallback SDF created: " + fileName + " (family=" + fa.faceInfo.familyName + ")");
                    return;
                }
                catch (Exception ex)
                {
                    _log.LogWarning("Dynamic CJK font unavailable: " + fileName + " | " + ex.Message);
                }
                finally
                {
                    if (!accepted)
                    {
                        _cjkOsFont = null;
                        _cjkFontPath = null;
                        if (fa != null) UnityEngine.Object.Destroy(fa);
                        if (osFont != null) UnityEngine.Object.Destroy(osFont);
                    }
                }
            }
            _log.LogInfo("No usable system CJK font; keeping the existing arialuni_sdf_u2022 fallback.");
        }

        private static void AttachDynamicCjkFallback()
        {
            if (_cjkFallbackFont == null) return;
            Material material = _cjkFallbackFont.material;
            if (material != null && material.shader == null)
            {
                TMP_FontAsset source = TMP_Settings.defaultFontAsset;
                if (source != null && source.material != null && source.material.shader != null)
                    material.shader = source.material.shader;
                else
                {
                    foreach (TMP_FontAsset font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                    {
                        if (font != null && font.material != null && font.material.shader != null)
                        {
                            material.shader = font.material.shader;
                            break;
                        }
                    }
                }
            }
            List<TMP_FontAsset> fallbacks = TMP_Settings.fallbackFontAssets;
            if (fallbacks == null) return;
            if (fallbacks.IndexOf(_cjkFallbackFont) != 0)
            {
                fallbacks.Remove(_cjkFallbackFont);
                fallbacks.Insert(0, _cjkFallbackFont);
            }
            if (!_loggedCjkFallback)
            {
                _log.LogInfo("Attached dynamic CJK fallback to TMP_Settings.fallbackFontAssets[0]");
                _loggedCjkFallback = true;
            }
        }

        private static void FilterPrefix(object __instance, int i, out string __state)
        {
            __state = null;
            FieldInfo field = __instance.GetType().GetField("filterDropdown", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            TMP_Dropdown dropdown = field == null ? null : field.GetValue(__instance) as TMP_Dropdown;
            if (ReferenceEquals(dropdown, null) || i <= 0 || i >= dropdown.options.Count) return;
            string original = dropdown.options[i].text;
            if (string.IsNullOrEmpty(original)) return;
            string category;
            string key = original.Trim(new char[] { ' ', '\t', '\r', '\n', '\u3000', '\u180e', '\u200b' });
            if (_categoryByZh.TryGetValue(key, out category))
            {
                __state = original;
                dropdown.options[i].text = category;
            }
        }

        private static void FilterPostfix(object __instance, int i, string __state)
        {
            if (__state == null) return;
            FieldInfo field = __instance.GetType().GetField("filterDropdown", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            TMP_Dropdown dropdown = (TMP_Dropdown)field.GetValue(__instance);
            dropdown.options[i].text = __state;
        }

        private static void DiaryPostfix(object __instance)
        {
            FieldInfo field = __instance.GetType().GetField("diary", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            SpriteRenderer renderer = field.GetValue(__instance) as SpriteRenderer;
            RefreshSprite(renderer);
        }

        private static void RoomSectionPostfix(object __instance)
        {
            _trackedRenderers.RemoveAll(renderer => renderer == null);
            FieldInfo field = __instance.GetType().GetField("EnableObjects", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            IEnumerable<GameObject> objects = (IEnumerable<GameObject>)field.GetValue(__instance);
            foreach (GameObject obj in objects)
            {
                if (obj == null) continue;
                foreach (SpriteRenderer renderer in obj.GetComponentsInChildren<SpriteRenderer>(true))
                    RefreshSprite(renderer);
            }
        }

        private static string CustomTextureFile(string spriteName, string textureName)
        {
            string name = (spriteName ?? "") + " " + (textureName ?? "");
            if (name.IndexOf("Basement_Corkboard", StringComparison.OrdinalIgnoreCase) >= 0)
                return _textureFiles["Basement_Corkboard"];
            if (name.IndexOf("DiaryPages", StringComparison.OrdinalIgnoreCase) >= 0)
                return _textureFiles[name.IndexOf("Night", StringComparison.OrdinalIgnoreCase) >= 0 ? "DiaryPages_Night" : "DiaryPages"];
            return null;
        }

        private static void RefreshSprite(SpriteRenderer renderer)
        {
            if (renderer == null || renderer.sprite == null) return;
            Sprite original;
            if (!_originalByZh.TryGetValue(renderer.sprite, out original)) original = renderer.sprite;
            string textureFile = CustomTextureFile(original.name, original.texture == null ? null : original.texture.name);
            if (textureFile == null) return;
            // Track even when first encountered in original mode so F8 can restore Chinese later.
            if (!_trackedRenderers.Contains(renderer)) _trackedRenderers.Add(renderer);
            if (_originalArtworkMode)
            {
                renderer.sprite = original;
                return;
            }
            Texture2D texture;
            if (!_texturesByFile.TryGetValue(textureFile, out texture))
            {
                // Cache a failed attempt as null so a missing variant logs once, independently of the other.
                _texturesByFile.Add(textureFile, null);
                string path = Path.Combine(Paths.BepInExRootPath, "Translation", "zh", "Texture", textureFile);
                if (!File.Exists(path))
                {
                    _log.LogWarning("Chinese texture not found: " + path);
                    return;
                }
                try
                {
                    byte[] png = File.ReadAllBytes(path);
                    Texture2D loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ImageConversion.LoadImage(loaded, png))
                    {
                        UnityEngine.Object.Destroy(loaded);
                        throw new InvalidDataException("Unable to decode custom PNG: " + path);
                    }
                    texture = loaded;
                    _texturesByFile[textureFile] = texture;
                }
                catch (Exception ex)
                {
                    _log.LogError("Chinese texture load failed: " + ex);
                }
            }
            if (texture == null) return;
            Sprite translated;
            if (!_zhByOriginal.TryGetValue(original, out translated))
            {
                Rect rect = original.rect;
                // Preserve the original geometry. The supplied texture is the same full-size asset.
                if (rect.width != texture.width || rect.height != texture.height)
                {
                    _log.LogError("Chinese texture dimensions do not match " + original.name + ": " + rect.size);
                    return;
                }
                Vector2 pivot = new Vector2(original.pivot.x / rect.width, original.pivot.y / rect.height);
                translated = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), pivot, original.pixelsPerUnit);
                translated.name = Path.GetFileNameWithoutExtension(textureFile) + "_zh";
                _zhByOriginal.Add(original, translated);
                _originalByZh.Add(translated, original);
            }
            renderer.sprite = translated;
        }

        private static void ToggleArtworkMode()
        {
            _originalArtworkMode = !_originalArtworkMode;
            _trackedRenderers.RemoveAll(renderer => renderer == null);
            foreach (SpriteRenderer renderer in _trackedRenderers)
                RefreshSprite(renderer);
            _log.LogInfo(_originalArtworkMode ? "F8: original artwork." : "F8: Chinese artwork.");
        }

        private sealed class HotkeyRunner : MonoBehaviour
        {
            private GameObject _toastRoot;
            private TextMeshProUGUI _toastLabel;
            private float _toastRemaining;

            private void Start()
            {
                _log.LogInfo("NimaChinesePatch F8 artwork toggle active.");
                AttachDynamicCjkFallback();
            }

            private void Update()
            {
                if (_toastRoot != null && _toastRoot.activeSelf)
                {
                    _toastRemaining -= Time.unscaledDeltaTime;
                    if (_toastRemaining <= 0f) _toastRoot.SetActive(false);
                }
                if (Input.GetKeyDown(KeyCode.F8))
                {
                    ToggleArtworkMode();
                    ShowToast(_originalArtworkMode ? "F8：场景原图" : "F8：中文重绘图");
                }
            }

            private void ShowToast(string message)
            {
                if (_toastRoot == null)
                {
                    _toastRoot = new GameObject("CHS_F8_Toast", typeof(RectTransform), typeof(Canvas),
                        typeof(CanvasScaler), typeof(CanvasGroup));
                    _toastRoot.hideFlags = HideFlags.HideAndDontSave;
                    _toastRoot.transform.SetParent(transform, false);
                    Canvas canvas = _toastRoot.GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    canvas.sortingOrder = 32767;
                    CanvasScaler scaler = _toastRoot.GetComponent<CanvasScaler>();
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.referenceResolution = new Vector2(1920f, 1080f);
                    CanvasGroup group = _toastRoot.GetComponent<CanvasGroup>();
                    group.blocksRaycasts = false;
                    group.interactable = false;

                    GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
                    panel.transform.SetParent(_toastRoot.transform, false);
                    Image background = panel.GetComponent<Image>();
                    background.color = new Color(0.08f, 0.08f, 0.10f, 0.84f);
                    background.raycastTarget = false;
                    RectTransform panelRt = (RectTransform)panel.transform;
                    panelRt.anchorMin = panelRt.anchorMax = panelRt.pivot = new Vector2(1f, 1f);
                    panelRt.anchoredPosition = new Vector2(-28f, -24f);
                    panelRt.sizeDelta = new Vector2(360f, 44f);

                    GameObject text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
                    text.transform.SetParent(panel.transform, false);
                    RectTransform textRt = (RectTransform)text.transform;
                    textRt.anchorMin = Vector2.zero;
                    textRt.anchorMax = Vector2.one;
                    textRt.offsetMin = textRt.offsetMax = Vector2.zero;
                    _toastLabel = text.GetComponent<TextMeshProUGUI>();
                    _toastLabel.fontSize = 20f;
                    _toastLabel.alignment = TextAlignmentOptions.Center;
                    _toastLabel.color = Color.white;
                    _toastLabel.raycastTarget = false;
                    _toastLabel.enableWordWrapping = false;
                    _toastLabel.overflowMode = TextOverflowModes.Overflow;
                }
                _toastLabel.text = message;
                _toastRemaining = 2.2f;
                _toastRoot.SetActive(true);
            }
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

        private static string GetRedirectFontPath(Font font)
        {
            if (font == null) return null;
            if (font == _markerOsFont) return _ttfPath;
            if (font == _cjkOsFont) return _cjkFontPath;
            return null;
        }

        private static bool LoadFontFace1Prefix(Font __0, ref FontEngineError __result)
        {
            string path = GetRedirectFontPath(__0);
            if (!string.IsNullOrEmpty(path))
            {
                __result = FontEngine.LoadFontFace(path);
                return false;
            }
            return true;
        }

        private static bool LoadFontFace2Prefix(Font __0, int __1, ref FontEngineError __result)
        {
            string path = GetRedirectFontPath(__0);
            if (!string.IsNullOrEmpty(path))
            {
                __result = FontEngine.LoadFontFace(path, __1);
                return false;
            }
            return true;
        }

        private static bool LoadFontFace3Prefix(Font __0, int __1, int __2, ref FontEngineError __result)
        {
            string path = GetRedirectFontPath(__0);
            if (!string.IsNullOrEmpty(path))
            {
                __result = FontEngine.LoadFontFace(path, __1, __2);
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