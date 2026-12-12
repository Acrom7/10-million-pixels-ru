using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using System.Threading;

static class Installer {
    const string Game = "10 Million Pixels";
    const string AssemblyName = "Assembly-CSharp.dll";
    const string Plugin = "Pixels.Russian.dll";
    const string Backup = ".10mp-ru-backup";
    const string Receipt = "runtime.sha256";

    static byte[] Resource(string name) {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var buffer = new MemoryStream()) {
            if (stream == null) throw new InvalidDataException("Missing resource " + name);
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
    public static string ReadText(string name) {
        return Encoding.UTF8.GetString(Resource(name));
    }
    public static byte[] Digest(byte[] data) {
        using (var sha = SHA256.Create()) return sha.ComputeHash(data);
    }
    static Compatibility config;
    static string Hash(string file) {
        return Compatibility.Hash(file);
    }
    static void Require(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }
    static void Expect(string path, string hash) {
        Require(File.Exists(path) && Hash(path) == hash, "Отсутствует или изменён файл " + path);
    }
    static void RejectLink(string path) {
        if (File.Exists(path) || Directory.Exists(path))
            Require((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0, "Ссылка вместо файла или папки: " + path);
    }
    static void CheckClosed(string game) {
        string target = Path.GetFullPath(Path.Combine(game, Game + ".exe"));
        foreach (var process in Process.GetProcessesByName(Game)) {
            using (process) {
                string running;
                try { running = process.MainModule.FileName; }
                catch (InvalidOperationException) { if (process.HasExited) continue; throw; }
                Require(!String.Equals(target, running, StringComparison.OrdinalIgnoreCase),
                        "Сначала закройте игру.");
            }
        }
    }
    static string Managed(string game) {
        string data = Path.Combine(game, Game + "_Data");
        string dir = Path.Combine(data, "Managed");
        Require(File.Exists(Path.Combine(game, Game + ".exe")) && Directory.Exists(dir),
                "Выберите папку с файлом " + Game + ".exe.");
        foreach (var path in new[] {game, data, dir, Path.Combine(dir, AssemblyName), Path.Combine(dir, Plugin),
                                   Path.Combine(game, Backup)}) RejectLink(path);
        return dir;
    }
    static void Compile(string dir, string work, Compatibility.Profile profile) {
        var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                               @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        Require(File.Exists(csc), "Не найден системный компилятор .NET Framework 4.x.");
        foreach (string name in new[] {"Russian.cs", "tables.tsv", "extra.tsv"})
            File.WriteAllBytes(Path.Combine(work, name), Resource(name));
        using (var file = new StreamWriter(Path.Combine(work, "addressables.tsv"))) {
            file.WriteLine("path\tsha256");
            foreach (var item in profile.files)
                if (item.Key.StartsWith("StreamingAssets/aa/", StringComparison.Ordinal))
                    file.WriteLine(item.Key + "\t" + item.Value);
        }
        var args = new StringBuilder("/nologo /noconfig /nostdlib /codepage:65001 /optimize+ /target:library ");
        foreach (string line in ReadText("references").Split(new[]{'\n'}, StringSplitOptions.RemoveEmptyEntries)) {
            string file = Path.Combine(dir, line.Trim() + ".dll");
            Require(File.Exists(file), "Не найден файл " + file);
            args.Append("/reference:\"").Append(file).Append("\" ");
        }
        args.Append("/out:Pixels.Russian.dll /resource:tables.tsv,tables.tsv /resource:extra.tsv,extra.tsv /resource:addressables.tsv,addressables.tsv Russian.cs");
        var start = new ProcessStartInfo(csc, args.ToString()) {
            WorkingDirectory = work, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = work;
        using (var proc = Process.Start(start)) {
            string log = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            Require(proc.ExitCode == 0, "Не удалось собрать мод.\n" + log);
        }
    }
    static void Install(string game, string dir) {
        string original = Path.Combine(dir, AssemblyName);
        string plugin = Path.Combine(dir, Plugin);
        string backup = Path.Combine(game, Backup);
        var profile = config.Identify(Hash(original), false);
        string data = Path.GetDirectoryName(dir);
        Compatibility.VerifyFiles(data, profile);
        Require(!File.Exists(plugin) && !Directory.Exists(plugin), "Pixels.Russian.dll уже существует. Удалите предыдущий мод.");
        Require(!Directory.Exists(backup) && !File.Exists(backup), "Обнаружена резервная копия. Проверьте её вручную.");
        string work = Path.Combine(game, ".10mp-stage-" + Guid.NewGuid().ToString("N"));
        string staged = Path.Combine(work, AssemblyName);
        string runtime = Path.Combine(work, Plugin);
        string saved = Path.Combine(backup, AssemblyName);
        string receipt = Path.Combine(backup, Receipt);
        Directory.CreateDirectory(work);
        try {
            Compile(dir, work, profile);
            Patch.Apply(original, runtime, staged);
            Expect(staged, profile.patched);
            string langHash = Hash(runtime);
            CheckClosed(game);
            Compatibility.VerifyFiles(data, profile);
            Expect(original, profile.original);
            string pending = Path.Combine(work, "pending");
            Directory.CreateDirectory(pending);
            File.WriteAllText(Path.Combine(pending, Receipt), langHash);
            Directory.Move(pending, backup);
            bool added = false, replaced = false;
            try {
                File.Move(runtime, plugin);
                added = true;
                File.Replace(staged, original, saved);
                replaced = true;
                Expect(saved, profile.original);
                Expect(original, profile.patched);
                Expect(plugin, langHash);
            } catch {
                if (replaced) {
                    Expect(original, profile.patched);
                    File.Replace(saved, original, null);
                }
                if (added && File.Exists(plugin)) {
                    Expect(plugin, langHash);
                    File.Delete(plugin);
                }
                if (File.Exists(receipt)) File.Delete(receipt);
                if (Directory.GetFileSystemEntries(backup).Length == 0) Directory.Delete(backup);
                throw;
            }
        } finally {
            string pendingDir = Path.Combine(work, "pending");
            if (Directory.Exists(pendingDir)) {
                File.Delete(Path.Combine(pendingDir, Receipt));
                Directory.Delete(pendingDir);
            }
            foreach (var name in new[] {AssemblyName, Plugin, "Russian.cs", "tables.tsv", "extra.tsv", "addressables.tsv"})
                File.Delete(Path.Combine(work, name));
            if (Directory.GetFileSystemEntries(work).Length == 0) Directory.Delete(work);
        }
    }
    static void Remove(string game, string dir) {
        string original = Path.Combine(dir, AssemblyName);
        string plugin = Path.Combine(dir, Plugin);
        string backup = Path.Combine(game, Backup);
        string saved = Path.Combine(backup, AssemblyName);
        string receipt = Path.Combine(backup, Receipt);
        RejectLink(saved);
        RejectLink(receipt);
        string langHash = File.ReadAllText(receipt);
        var profile = File.Exists(saved) ? config.Identify(Hash(saved), false) : null;
        if (File.Exists(plugin)) Expect(plugin, langHash);
        CheckClosed(game);
        // Steam may have restored or replaced the game. Never overwrite a new clean build.
        var current = config.Original(Hash(original));
        if (current != null) {
            Compatibility.VerifyFiles(Path.GetDirectoryName(dir), current);
            Expect(original, current.original);
            if (File.Exists(plugin)) File.Delete(plugin);
            if (File.Exists(saved)) File.Delete(saved);
            File.Delete(receipt);
            if (Directory.GetFileSystemEntries(backup).Length == 0) Directory.Delete(backup);
            return;
        }
        Require(profile != null, "Нет резервной копии исходной DLL.");
        Expect(saved, profile.original);
        Expect(original, profile.patched);
        string held = Path.Combine(backup, Guid.NewGuid().ToString("N"));
        File.Replace(saved, original, held);
        try {
            Expect(held, profile.patched);
            Expect(original, profile.original);
            if (File.Exists(plugin)) {
                Expect(plugin, langHash);
                File.Delete(plugin);
            }
        } catch {
            File.Replace(held, original, saved);
            throw;
        }
        File.Delete(held);
        File.Delete(receipt);
        if (Directory.GetFileSystemEntries(backup).Length == 0) Directory.Delete(backup);
    }

    [STAThread]
    static int Main(string[] args) {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs request) {
            return new System.Reflection.AssemblyName(request.Name).Name == "Mono.Cecil" ? Assembly.Load(Resource("Mono.Cecil.dll")) : null;
        };
        bool interactive = args.Length == 0;
        try {
            config = Compatibility.Load(ReadText("compatibility.json"));
            if (args.Length == 2 && args[0] == "--compat") {
                string directory = Managed(Path.GetFullPath(args[1]));
                string hash = Hash(Path.Combine(directory, AssemblyName));
                var match = config.Identify(hash, true);
                Compatibility.VerifyFiles(Path.GetDirectoryName(directory), match);
                string plugin = Path.Combine(directory, Plugin);
                string backup = Path.Combine(Path.GetFullPath(args[1]), Backup);
                string receipt = Path.Combine(backup, Receipt);
                Console.WriteLine("Проверенные файлы игры соответствуют " + match.Label + ".");
                if (match.patched == hash) {
                    Require(File.Exists(plugin), "Отсутствует Pixels.Russian.dll.");
                    Require(File.Exists(receipt), "Обнаружена ручная установка. Целостность перевода без квитанции не подтверждена.");
                    string saved = Path.Combine(backup, AssemblyName);
                    RejectLink(receipt);
                    RejectLink(saved);
                    Expect(plugin, File.ReadAllText(receipt));
                    Expect(saved, match.original);
                    Console.WriteLine("Установленный перевод и резервная копия проверены.");
                } else {
                    Require(!File.Exists(plugin) && !Directory.Exists(plugin) && !Directory.Exists(backup) && !File.Exists(backup),
                            "В папке есть следы другой установки. Сначала удалите прежнюю версию перевода.");
                    Console.WriteLine("Исходная игровая библиотека. Перевод можно установить.");
                }
                return 0;
            }
            if (args.Length == 1 && args[0] == "--check") {
                foreach (var name in new[] {"Russian.cs","tables.tsv","extra.tsv","references","Mono.Cecil.dll","tokens"})
                    Require(Resource(name).Length > 0 || name == "tokens", "Empty resource: " + name);
                Console.WriteLine("Installer resources OK. " + config.Supported);
                return 0;
            }
            string root;
            bool remove;
            if (interactive) {
                Application.EnableVisualStyles();
                using (var picker = new FolderBrowserDialog()) {
                    picker.Description = "Выберите папку с 10 Million Pixels.exe";
                    picker.ShowNewFolderButton = false;
                    if (picker.ShowDialog() != DialogResult.OK) return 0;
                    root = picker.SelectedPath;
                }
                remove = File.Exists(Path.Combine(root, Backup, Receipt));
                string prompt = remove ? "Удалить перевод и восстановить исходный файл?" :
                    "Установить русский язык? Оригинал будет сохранён в " + Backup + ".";
                if (MessageBox.Show(prompt + "\n\n" + root, Game, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 0;
            } else {
                Require(args.Length == 2 && (args[0] == "install" || args[0] == "remove"),
                    "10MP-RU.exe --compat|install|remove <game folder>");
                remove = args[0] == "remove";
                root = Path.GetFullPath(args[1]);
            }
            bool acquired;
            using (var mutex = new Mutex(true, @"Local\10MP-RU-Setup", out acquired)) {
                Require(acquired, "Дождитесь завершения другого установщика.");
                try {
                    CheckClosed(root);
                    string dir = Managed(root);
                    if (remove) Remove(root, dir); else Install(root, dir);
                } finally { mutex.ReleaseMutex(); }
            }
            string result = remove ? "Оригинал восстановлен." : "Перевод установлен. Запускайте игру в Steam.";
            if (interactive) MessageBox.Show(result, Game); else Console.WriteLine(result);
            return 0;
        } catch (Exception error) {
            if (interactive) MessageBox.Show(error.Message, Game, MessageBoxButtons.OK, MessageBoxIcon.Error);
            else Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
