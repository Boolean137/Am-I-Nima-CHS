using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;

namespace NimaChineseSearch
{
    [BepInPlugin("com.nima.chinesesearch", "Nima Fuzzy Search", "1.1.0")]
    public class NimaChineseSearchPlugin : BaseUnityPlugin
    {
        private static readonly Dictionary<string, List<string>> _termsByKey = new Dictionary<string, List<string>>();
        private static readonly char[] _spaceSplit = new char[] { ' ', '\t', '\u3000' };

        private void Awake()
        {
            LoadTranslations();

            try
            {
                Harmony harmony = new Harmony("com.nima.chinesesearch");
                Type mgrType = AccessTools.TypeByName("ConceptSearchTermsManager");
                if (mgrType != null)
                {
                    MethodInfo target = AccessTools.Method(mgrType, "IsMatch", new Type[] { typeof(string), typeof(string) });
                    if (target != null)
                    {
                        MethodInfo postfix = typeof(NimaChineseSearchPlugin).GetMethod("IsMatchPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                        harmony.Patch(target, null, new HarmonyMethod(postfix));
                        Logger.LogInfo("NimaChineseSearch v1.1.0 loaded! Indexed concepts: " + _termsByKey.Count);
                        return;
                    }
                }
                Logger.LogWarning("NimaChineseSearch: ConceptSearchTermsManager.IsMatch not found.");
            }
            catch (Exception ex)
            {
                Logger.LogError("NimaChineseSearch patch failed: " + ex);
            }
        }

        private static void AddTerm(string keyUpper, string term)
        {
            if (string.IsNullOrEmpty(keyUpper) || string.IsNullOrEmpty(term)) return;
            string tUpper = term.Trim().ToUpperInvariant();
            if (tUpper.Length == 0) return;

            List<string> list;
            if (!_termsByKey.TryGetValue(keyUpper, out list))
            {
                list = new List<string>();
                _termsByKey.Add(keyUpper, list);
            }
            if (!list.Contains(tUpper))
            {
                list.Add(tUpper);
            }

            string compact = StripPunctuation(tUpper);
            if (compact.Length > 0 && !list.Contains(compact))
            {
                list.Add(compact);
            }
        }

        private static string StripPunctuation(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != ' ' && c != '·' && c != '-' && c != '—' && c != '_' && c != '\'' && c != '.' && c != '(' && c != ')' && c != '（' && c != '）')
                {
                    sb.Append(c);
                }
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

                            string orig = line.Substring(0, eq).Replace("%3D", "=").Trim();
                            if (orig.StartsWith("r:\"") || orig.StartsWith("sr:\"")) continue;

                            string trans = line.Substring(eq + 1).Replace("%3D", "=").Replace("\\n", " ").Trim();
                            if (orig.Length == 0 || orig.Length > 60 || trans.Length == 0) continue;

                            string keyUpper = orig.ToUpperInvariant();
                            AddTerm(keyUpper, orig);
                            AddTerm(keyUpper, trans);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("NimaChineseSearch LoadTranslations failed: " + ex);
            }
        }

        private static bool HasNonAscii(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] > 127) return true;
            }
            return false;
        }

        private static bool IsSubsequence(string needle, string haystack)
        {
            if (needle.Length > haystack.Length) return false;
            int ni = 0;
            for (int hi = 0; hi < haystack.Length && ni < needle.Length; hi++)
            {
                if (haystack[hi] == needle[ni]) ni++;
            }
            return ni == needle.Length;
        }

        private static bool TokenMatchesTerm(string token, string term)
        {
            if (term.Contains(token)) return true;
            if (token.Length >= 2 && HasNonAscii(token))
            {
                if (IsSubsequence(token, term)) return true;
            }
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
            _termsByKey.TryGetValue(keyUpper, out terms);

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