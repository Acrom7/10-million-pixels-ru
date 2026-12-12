using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

sealed class Compatibility {
    public sealed class Profile {
        public string gameVersion { get; set; }
        public int steamBuild { get; set; }
        public string original { get; set; }
        public string patched { get; set; }
        public Dictionary<string, string> files { get; set; }
        public string Label { get { return gameVersion + " (Steam " + steamBuild + ")"; } }
    }

    public Profile[] builds { get; set; }
    public Dictionary<string, string> shared { get; set; }

    public static Compatibility Load(string json) {
        var config = new JavaScriptSerializer().Deserialize<Compatibility>(json);
        foreach (var profile in config.builds) {
            foreach (var item in config.shared) profile.files.Add(item.Key, item.Value);
        }
        return config;
    }

    public string Supported {
        get { return String.Join(", ", builds.Select(p => p.Label)); }
    }

    public static string Hash(string path) {
        using (var file = File.OpenRead(path))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }

    public Profile Original(string hash) {
        return builds.FirstOrDefault(p => p.original == hash);
    }

    public Profile Identify(string hash, bool acceptPatched) {
        var profile = Original(hash);
        if (profile == null && acceptPatched) profile = builds.FirstOrDefault(p => p.patched == hash);
        if (profile == null)
            throw new InvalidDataException("Неизвестная или изменённая Assembly-CSharp.dll. Проверены " + Supported +
                ". Используйте подходящую версию перевода. Не заменяйте библиотеку файлом из другой сборки.");
        return profile;
    }

    public static void VerifyFiles(string data, Profile profile) {
        foreach (var kv in profile.files) {
            string path = Path.Combine(data, kv.Key);
            if (!File.Exists(path) || Hash(path) != kv.Value)
                throw new InvalidDataException("Файл " + kv.Key + " не совпадает с проверенной версией " + profile.Label +
                    ". Возможны обновление игры или другой мод.");
        }
        const string bundles = "StreamingAssets/aa/StandaloneWindows64";
        foreach (var file in Directory.GetFiles(Path.Combine(data, bundles), "*.bundle")) {
            if (!profile.files.ContainsKey(bundles + "/" + Path.GetFileName(file)))
                throw new InvalidDataException("Обнаружен дополнительный пакет " + Path.GetFileName(file) +
                    ". Состав языков или ресурсов мог измениться.");
        }
    }
}
