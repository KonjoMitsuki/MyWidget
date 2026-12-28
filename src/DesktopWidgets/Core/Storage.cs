using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace DesktopWidgets.Core
{
    internal static class Validation
    {
        internal static bool Identifier(string text) =>
            text != null && Regex.IsMatch(text, @"\A[a-z][a-z0-9_.-]{0,63}\z");
        internal static bool Color(string text) =>
            text != null && Regex.IsMatch(text, @"\A#[a-fA-F0-9]{6}\z");

        internal static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        internal static void CheckKey(string key)
        {
            Require(key != null && Regex.IsMatch(key, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,63}\z"),
                "設定キーには半角英数字、ハイフン、ピリオド、下線を使ってください。");
        }

        internal static void CheckSettings(Dictionary<string, string> values)
        {
            Require(values != null && values.Count <= 128, "インスタンスの設定が多すぎます。");
            int length = 0;
            foreach (var item in values)
            {
                CheckKey(item.Key);
                Require(item.Value != null && item.Value.Length <= 8192, "設定値が長すぎます。");
                length += item.Key.Length + item.Value.Length;
            }
            Require(length <= 32768, "インスタンスの設定が大きすぎます。");
        }

        internal static void CheckLayout(Layout layout)
        {
            Require(layout != null && layout.Version == 1, "未対応のレイアウト形式です。");
            Require(layout.Grid >= 0 && layout.Grid <= 128, "グリッドの値が範囲外です。");
            Require(layout.Items != null && layout.Items.Count <= 128, "配置数は128個までです。");
            CheckLook(layout.Look);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in layout.Items)
            {
                Require(p != null && Identifier(p.PluginId) &&
                    Guid.TryParseExact(p.InstanceId, "N", out Guid guid) &&
                    p.InstanceId == guid.ToString("N") && ids.Add(p.InstanceId), "ウィジェットの識別子が不正です。");
                p.Label = p.Label ?? "";
                Require(p.Label.Length <= 80 && !p.Label.Any(char.IsControl), "表示名が不正です。");
                var area = p.Position;
                Require(area != null && (area.Monitor ?? "").Length <= 128 &&
                    Math.Abs(area.X) <= 1000000 && Math.Abs(area.Y) <= 1000000 &&
                    area.Width >= LayoutMath.MinWidth && area.Width <= 32768 &&
                    area.Height >= LayoutMath.MinHeight && area.Height <= 32768, "位置または大きさが範囲外です。");
                p.Look = p.Look ?? new Appearance();
                CheckLook(p.Look);
                p.Settings = p.Settings ?? new Dictionary<string, string>();
                CheckSettings(p.Settings);
            }
        }

        internal static void CheckPreferences(Preferences settings)
        {
            Require(settings != null && settings.Version == 1, "未対応の設定形式です。");
            Require(settings.Trusted != null && settings.Trusted.All(p => Identifier(p.Key) &&
                p.Value != null && Regex.IsMatch(p.Value, @"\A[A-F0-9]{64}\z")) &&
                settings.Disabled != null && settings.Disabled.All(Identifier), "信頼済み一覧が不正です。");
        }

        private static void CheckLook(Appearance look)
        {
            Require(look != null && (look.Theme == null || look.Theme == "Light" ||
                look.Theme == "Dark" || look.Theme == "System") &&
                (look.Background == null || look.Background == "Solid" ||
                look.Background == "Tinted" || look.Background == "Clear") &&
                (look.Radius ?? 0) >= 0 && (look.Radius ?? 0) <= 32 &&
                (look.Transparency ?? 0) >= 0 && (look.Transparency ?? 0) <= 100 &&
                (look.Accent == null || Color(look.Accent)) &&
                (look.Font == null || (look.Font.Length <= 100 && !look.Font.Any(char.IsControl) &&
                    look.Font.IndexOfAny(new[] { '/', '\\', ':', '#', '?' }) < 0)), "外観設定が不正です。");
        }
    }

    internal static class JsonFiles
    {
        internal const int MaxBytes = 2 * 1024 * 1024;
        private static DataContractJsonSerializer Serializer<T>() =>
            new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true, MaxItemsInObjectGraph = 100000
            });

        internal static byte[] ReadBytes(string path, int limit)
        {
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Validation.Require(input.Length <= limit, "ファイルが大きすぎます。");
                var buffer = new byte[(int)input.Length];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    int n = input.Read(buffer, offset, buffer.Length - offset);
                    if (n == 0) throw new EndOfStreamException();
                    offset += n;
                }
                return buffer;
            }
        }

        internal static T Parse<T>(byte[] data)
        {
            try
            {
                // Windows editors and Windows PowerShell can prefix UTF-8 JSON with a BOM.
                int skip = data.Length >= 3 && data[0] == 0xef && data[1] == 0xbb && data[2] == 0xbf ? 3 : 0;
                using (var stream = new MemoryStream(data, skip, data.Length - skip, false))
                {
                    var value = (T)Serializer<T>().ReadObject(stream);
                    Validation.Require(value != null, "空の JSON です。");
                    return value;
                }
            }
            catch (Exception ex) when (ex is SerializationException || ex is XmlException ||
                ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                throw new InvalidDataException("JSON を読み取れません。形式を確認してください。", ex);
            }
        }

        internal static byte[] Encode<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                Serializer<T>().WriteObject(stream, value);
                Validation.Require(stream.Length <= MaxBytes, "設定ファイルは 2 MiB までです。");
                return stream.ToArray();
            }
        }

        internal static T Read<T>(string path, Action<T> validate)
        {
            var value = Parse<T>(ReadBytes(path, MaxBytes));
            validate(value);
            return value;
        }

        internal static void Write<T>(string path, T value, bool backup)
        {
            byte[] data = Encode(value);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, backup ? path + ".bak" : null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal sealed class SettingsStore
    {
        internal readonly string DirectoryPath;
        internal readonly List<string> Warnings = new List<string>();
        private readonly HashSet<string> recovered = new HashSet<string>();

        internal SettingsStore(string directory)
        {
            Directory.CreateDirectory(directory);
            DirectoryPath = directory;
        }

        internal static SettingsStore Open(string basePath)
        {
            try
            {
                var store = new SettingsStore(Path.Combine(basePath, "Data"));
                using (new FileStream(Path.Combine(store.DirectoryPath, Guid.NewGuid().ToString("N") + ".tmp"),
                    FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return store;
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
            {
                var store = new SettingsStore(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopWidgets"));
                store.Warnings.Add("アプリのフォルダーに書き込めないため、ローカルのアプリデータに保存します。");
                return store;
            }
        }

        internal T Load<T>(string name, Action<T> validate, bool allowBackup = true) where T : new()
        {
            var path = Path.Combine(DirectoryPath, name);
            if (!File.Exists(path) && !File.Exists(path + ".bak")) return new T();
            foreach (var file in allowBackup ? new[] { path, path + ".bak" } : new[] { path })
            {
                if (!File.Exists(file)) continue;
                try
                {
                    var result = JsonFiles.Read(file, validate);
                    if (file != path)
                    {
                        recovered.Add(name);
                        Warnings.Add(name + " をバックアップから復元しました。");
                    }
                    return result;
                }
                catch (Exception e) when (e is InvalidDataException || e is IOException ||
                    e is UnauthorizedAccessException) { }
            }
            Warnings.Add(allowBackup ? name + " を読めないため初期値を使います。次の保存時に元のファイルを .bak に残します。"
                : name + " を読めないため初期値を使います。DLL の信頼を確認し直してください。");
            return new T();
        }

        internal void Save<T>(string name, T value)
        {
            JsonFiles.Write(Path.Combine(DirectoryPath, name), value, !recovered.Contains(name));
            recovered.Remove(name);
        }
    }
}
