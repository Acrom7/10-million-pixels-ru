using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// Exercise the same profile matcher as the installer with generated, non-game data.
class ProfileTests {
    static void Check(bool value) {
        if (!value) throw new Exception("Compatibility assertion failed");
    }
    static void Rejected(Action test) {
        try { test(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Unexpectedly accepted incompatible data");
    }

    static void Main(string[] args) {
        var config = Compatibility.Load(File.ReadAllText(args[0]));
        Check(config.builds.Length >= 2);
        Check(config.builds.SelectMany(b => new[]{b.original,b.patched}).Distinct().Count() == config.builds.Length * 2);
        var required = File.ReadAllLines("src/references.txt").Where(s => s != "Assembly-CSharp")
            .Select(s => "Managed/" + s + ".dll");
        foreach (var b in config.builds) {
            Check(b.steamBuild > 0 && !String.IsNullOrWhiteSpace(b.gameVersion));
            Check(config.Identify(b.original, false) == b && config.Identify(b.patched, true) == b);
            Rejected(() => config.Identify(b.patched, false));
            Check(b.files.Values.Concat(new[]{b.original, b.patched}).All(s =>
                s.Length == 64 && s.All(c => "0123456789abcdef".Contains(c))));
            Check(required.All(b.files.ContainsKey) && b.files.ContainsKey("level0") &&
                b.files.ContainsKey("StreamingAssets/aa/catalog.bin") && b.files.ContainsKey("sharedassets0.assets"));
        }
        Rejected(() => config.Identify(new String('0', 64), true));

        var folder = Directory.CreateDirectory(Path.Combine(args[1], "profile-" + Guid.NewGuid().ToString("N"))).FullName;
        string bundles = Path.Combine(folder, "StreamingAssets/aa/StandaloneWindows64");
        Directory.CreateDirectory(bundles);
        string level = Path.Combine(folder, "level0");
        string unexpected = Path.Combine(bundles, "extra.bundle");
        try {
            var first = config.builds[0];
            var second = config.builds[1];
            File.WriteAllText(level, "release");
            first.files = new Dictionary<string,string>{{"level0", Compatibility.Hash(level)}};
            File.WriteAllText(level, "hotfix");
            second.files = new Dictionary<string,string>{{"level0", Compatibility.Hash(level)}};
            Compatibility.VerifyFiles(folder, second);
            Rejected(() => Compatibility.VerifyFiles(folder, first));
            File.WriteAllText(unexpected, "new language");
            Rejected(() => Compatibility.VerifyFiles(folder, second));
            File.Delete(unexpected);
            File.Delete(level);
            Rejected(() => Compatibility.VerifyFiles(folder, second));
        } finally {
            File.Delete(level);
            File.Delete(unexpected);
            Directory.Delete(bundles);
            Directory.Delete(Path.Combine(folder,"StreamingAssets/aa"));
            Directory.Delete(Path.Combine(folder,"StreamingAssets"));
            Directory.Delete(folder);
        }
        Console.WriteLine("Verified " + config.Supported + " and rejected mixed or unknown game files.");
    }
}
