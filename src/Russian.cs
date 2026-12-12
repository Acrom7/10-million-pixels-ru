using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;
using UnityEngine.Localization.Components;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.AddressableAssets;

namespace PixelsRU {
    // Only the Russian locale is served here. Other requests go to Addressables.
    public sealed class Russian : ITableProvider {
        const string Pref = "10MP.Russian.Language";
        static readonly Dictionary<string, string> words = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly Dictionary<long, string> byKey = new Dictionary<long, string>();
        static readonly Dictionary<string, StringTable> tables = new Dictionary<string, StringTable>();
        static readonly Dictionary<TMP_Text,string> labels = new Dictionary<TMP_Text,string>();
        static Locale ru;
        static Sprite flag;
        static bool active;

        static IEnumerable<string[]> Read(string name) {
            using (var reader = new StreamReader(typeof(Russian).Assembly.GetManifestResourceStream(name))) {
                reader.ReadLine();
                string line;
                while ((line = reader.ReadLine()) != null)
                    yield return line.Replace("\\n", "\n").Split(new[]{'\t'});
            }
        }
        // Locale data contains fingerprints instead of a copy of the English strings.
        static readonly Dictionary<string, string> cached = new Dictionary<string, string>(StringComparer.Ordinal);
        static string Lookup(string text) {
            string value;
            if (cached.TryGetValue(text, out value)) return value;
            using (var sha = SHA256.Create()) {
                string key = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
                if (words.TryGetValue(key, out value)) cached[text] = value;
                return value;
            }
        }
        static void Load() {
            ru = Locale.CreateLocale("ru");
            ru.LocaleName = "Русский";
            ru.SortOrder = 3;
            ru.hideFlags = HideFlags.HideAndDontSave;
            foreach (var row in Read("tables.tsv")) {
                StringTable table;
                if (!tables.TryGetValue(row[0], out table)) {
                    var shared = ScriptableObject.CreateInstance<SharedTableData>();
                    shared.hideFlags = HideFlags.HideAndDontSave;
                    shared.TableCollectionName = row[0];
                    typeof(SharedTableData).GetProperty("TableCollectionNameGuid").SetValue(shared, new Guid(row[1]), null);
                    table = ScriptableObject.CreateInstance<StringTable>();
                    table.hideFlags = HideFlags.HideAndDontSave;
                    table.name = row[0] + "_ru";
                    table.LocaleIdentifier = ru.Identifier;
                    table.SharedData = shared;
                    tables.Add(row[0], table);
                }
                long id = long.Parse(row[2]);
                table.SharedData.AddKey(row[3],id);
                var entry = table.AddEntry(id,row[5]);
                if (row[5].Contains("{0}")) entry.IsSmart = true;
                byKey[id] = row[5];
                words[row[4]] = row[5];
            }
            foreach (var row in Read("extra.tsv")) words[row[1]] = row[2];
            LocalizationSettings.StringDatabase.TableProvider = new Russian();
            LocalizationSettings.AvailableLocales.AddLocale(ru);
            LocalizationSettings.SelectedLocaleChanged += Apply;
        }
        public AsyncOperationHandle<T> ProvideTableAsync<T>(string name, Locale locale) where T:LocalizationTable {
            StringTable table;
            if (locale == ru && typeof(T) == typeof(StringTable) && tables.TryGetValue(name,out table))
                return Addressables.ResourceManager.CreateCompletedOperation<T>(table as T, null);
            return default(AsyncOperationHandle<T>);
        }
        static Sprite Flag() {
            if (flag != null) return flag;
            var tex = new Texture2D(18,18,TextureFormat.RGBA32,false);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            var blue = new Color32(0,57,166,255);
            var red = new Color32(213,43,30,255);
            for (int y=0; y<18; y++)
                for(int x=0; x<18; x++)
                    tex.SetPixel(x,y,y<6 ? (Color)red : y<12 ? (Color)blue : Color.white);
            tex.Apply(false,true);
            flag = Sprite.Create(tex, new Rect(0,0,18,18), new Vector2(0.5f,0.5f));
            flag.name = "RU";
            return flag;
        }
        // Steam can update only the language packs while leaving a patched assembly in place.
        static bool SupportsMenu(SettingsManager menu) {
            if (menu.cornerFlags == null || menu.cornerFlags.Length != 3 ||
                menu.countryFlags == null || menu.countryFlags.Length != 3 ||
                menu.languageDropdown == null || menu.languageDropdown.options.Count != 3) return false;
            var locales = LocalizationSettings.AvailableLocales.Locales;
            if (locales.Count != 3) return false;
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var locale in locales) codes.Add(locale.Identifier.Code);
            if (!codes.SetEquals(new[]{"en", "ja", "zh-Hans"})) return false;
            string data = Application.dataPath;
            int count = 0;
            foreach (var row in Read("addressables.tsv")) {
                if (row[0].EndsWith(".bundle", StringComparison.OrdinalIgnoreCase)) count++;
                using (var sha = SHA256.Create())
                using (var file = File.OpenRead(Path.Combine(data, row[0]))) {
                    string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                    if (!String.Equals(hash, row[1], StringComparison.OrdinalIgnoreCase)) return false;
                }
            }
            return Directory.GetFiles(Path.Combine(data, "StreamingAssets/aa/StandaloneWindows64"), "*.bundle").Length == count;
        }
        public static void Init(SettingsManager menu) {
            LocalizationSettings.InitializationOperation.WaitForCompletion();
            // The locale lives across scenes. Once registered, every new menu needs the fourth flag.
            if (ru == null) {
                bool compatible = false;
                try { compatible = SupportsMenu(menu); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (!compatible) {
                    Debug.LogWarning("PixelsRU: unexpected language menu or changed localization files. Skipping Russian locale.");
                    return;
                }
                Load();
            } else if (menu.cornerFlags.Length == 4) {
                return;
            }
            var orig = (RectTransform)menu.cornerFlags[2];
            var tr = UnityEngine.Object.Instantiate(orig,orig.parent,false);
            tr.name = "Russian Button";
            tr.anchoredPosition = orig.anchoredPosition + (orig.anchoredPosition - ((RectTransform)menu.cornerFlags[1]).anchoredPosition);
            var button = tr.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(delegate { menu.SetLanguageFromCorner(3); });
            tr.GetComponent<Image>().sprite = Flag();
            Array.Resize(ref menu.countryFlags,4);
            Array.Resize(ref menu.cornerFlags,4);
            menu.countryFlags[3] = flag;
            menu.cornerFlags[3] = tr;
            menu.languageDropdown.options.Add(new TMP_Dropdown.OptionData("Русский"));
            labels.Clear();
            foreach (var text in Resources.FindObjectsOfTypeAll<TextMeshProUGUI>()) {
                if (!text.gameObject.scene.IsValid() || string.IsNullOrEmpty(text.text) || Lookup(text.text) == null) continue;
                if (text.GetComponent<LocalizeStringEvent>() != null || text.GetComponentInParent<TMP_Dropdown>(true) != null) continue;
                labels.Add(text, text.text);
            }
            var code = PlayerPrefs.GetString(Pref,"ru");
            var selected = LocalizationSettings.AvailableLocales.GetLocale(code);
            if (selected != null && selected != LocalizationSettings.SelectedLocale)
                LocalizationSettings.SelectedLocale = selected;
            Apply(LocalizationSettings.SelectedLocale);
        }
        public static void Remember() {
            if (ru == null) return;
            PlayerPrefs.SetString(Pref,LocalizationSettings.SelectedLocale.Identifier.Code);
            PlayerPrefs.Save();
        }
        static void Apply(Locale locale) {
            active = locale == ru;
            foreach (var pair in labels) {
                if (!pair.Key) continue;
                string tr = Lookup(pair.Value);
                if (pair.Key.text == pair.Value || pair.Key.text == tr)
                    pair.Key.text = active ? tr : pair.Value;
            }
        }
        public static string Translate(string original) {
            return active && original != null ? (Lookup(original) ?? original) : original;
        }
        public static bool PlaceIcons(StatsDialogueLocalization box, Locale locale) {
            if (!box) return true;
            if (ru == null || locale != ru) return false;
            if (!MainMenuManager.inMainMenu) {
                for (int i=0; i<box.icons.Length; i++) {
                    var icon = (RectTransform)box.icons[i];
                    var label = icon.parent.GetComponent<TMP_Text>();
                    var binding = icon.parent.GetComponent<LocalizeStringEvent>();
                    float x = box.offsetsEnglish[i];
                    string value;
                    if (label && binding && byKey.TryGetValue(binding.StringReference.TableEntryReference.KeyId,out value))
                        x = label.rectTransform.rect.xMax - label.GetPreferredValues(value).x - icon.rect.width/2 - 4;
                    icon.localPosition = new Vector3(x,3.5f,0);
                }
            }
            return true;
        }
    }
}
