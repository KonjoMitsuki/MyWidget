using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DesktopWidgets.Core
{
    [DataContract]
    internal sealed class Manifest
    {
        [DataMember(Name = "id", IsRequired = true)] public string Id { get; set; }
        [DataMember(Name = "name", IsRequired = true)] public string Name { get; set; }
        [DataMember(Name = "apiVersion", IsRequired = true)] public int ApiVersion { get; set; }
        [DataMember(Name = "assembly", IsRequired = true)] public string Assembly { get; set; }
        [DataMember(Name = "entryType", IsRequired = true)] public string EntryType { get; set; }
        [DataMember(Name = "width")] public int Width { get; set; }
        [DataMember(Name = "height")] public int Height { get; set; }
        [DataMember(Name = "refreshSeconds")] public int RefreshSeconds { get; set; }

        internal void Validate(int supportedApi)
        {
            Validation.Require(Validation.Identifier(Id) && !string.IsNullOrWhiteSpace(Name) &&
                Name.Length <= 80 && !Name.Any(char.IsControl), "ID または名前が不正です。");
            Validation.Require(ApiVersion == supportedApi, $"API v{ApiVersion} には対応していません。");
            Validation.Require(Assembly != null &&
                Regex.IsMatch(Assembly, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,119}\.[dD][lL][lL]\z") &&
                !Regex.IsMatch(Assembly, @"\A(?i:con|prn|aux|nul|com[1-9]|lpt[1-9])\."),
                "DLL はウィジェットと同じフォルダーに置いてください。");
            Validation.Require(!string.IsNullOrWhiteSpace(EntryType) && EntryType.Length <= 240 &&
                !EntryType.Any(char.IsControl), "クラス名が不正です。");
            if (Width == 0) Width = 312;
            if (Height == 0) Height = 184;
            Validation.Require(Width >= LayoutMath.MinWidth && Width <= 8192 &&
                Height >= LayoutMath.MinHeight && Height <= 8192, "初期サイズが範囲外です。");
            Validation.Require(RefreshSeconds == 0 || (RefreshSeconds >= 5 && RefreshSeconds <= 86400),
                "更新間隔は 0 または 5〜86400 秒にしてください。");
        }
    }

    internal sealed class PluginEntry
    {
        internal string Folder { get; }
        internal Manifest Info { get; private set; }
        internal string Fingerprint { get; private set; }
        internal string Error { get; set; }
        internal bool Valid => Error == null && Info != null;
        internal string DisplayName => Info?.Name ?? Path.GetFileName(Folder);
        internal bool Trusted(Preferences prefs) => Valid &&
            prefs.Trusted.TryGetValue(Info.Id, out string hash) && hash == Fingerprint;
        internal bool Active(Preferences prefs) => Trusted(prefs) && !prefs.Disabled.Contains(Info.Id);

        private PluginEntry(string folder) { Folder = folder; }

        // Scanning reads data only. No assembly is loaded before the user approves its exact bytes.
        internal static List<PluginEntry> Scan(string root, int api)
        {
            var entries = new List<PluginEntry>();
            if (!Directory.Exists(root)) return entries;
            try
            {
                RejectLink(root);
                foreach (string folder in Directory.EnumerateDirectories(root).OrderBy(p => p, StringComparer.Ordinal))
                {
                    var entry = new PluginEntry(folder);
                    entries.Add(entry);
                    try
                    {
                        entry.ReadPackage(api, false, out var info, out string hash);
                        entry.Info = info;
                        entry.Fingerprint = hash;
                    }
                    catch (InvalidDataException ex) { entry.Error = ex.Message; }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    { entry.Error = "manifest.json または DLL を読めません。"; }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                ex is UnauthorizedAccessException)
            { entries.Add(new PluginEntry(root) { Error = "Widgets フォルダーを読めません。" }); }
            foreach (var group in entries.Where(e => e.Valid).GroupBy(e => e.Info.Id).Where(g => g.Count() > 1))
                foreach (var entry in group) entry.Error = "同じ ID のウィジェットが複数あります。";
            return entries;
        }

        internal byte[] ApprovedImage(Preferences prefs)
        {
            Validation.Require(Active(prefs), "この DLL は有効になっていません。");
            var image = ReadPackage(Info.ApiVersion, true, out var info, out string hash);
            Validation.Require(hash == Fingerprint && info.Id == Info.Id, "ファイルが変更されました。再読み込みしてください。");
            return image;
        }

        private byte[] ReadPackage(int api, bool load, out Manifest info, out string hash)
        {
            RejectLink(Folder);
            string manifest = Path.Combine(Folder, "manifest.json");
            RejectLink(manifest);
            var metadata = JsonFiles.ReadBytes(manifest, 64 * 1024);
            info = JsonFiles.Parse<Manifest>(metadata);
            info.Validate(api);
            string dll = Path.Combine(Folder, info.Assembly);
            RejectLink(dll);
            const int limit = 64 * 1024 * 1024;
            byte[] bytes = null;
            using (var sha = SHA256.Create())
            {
                byte[] dllHash;
                if (load)
                {
                    // Check and load the exact same buffer even if a file is replaced on disk.
                    bytes = JsonFiles.ReadBytes(dll, limit);
                    dllHash = sha.ComputeHash(bytes);
                }
                else using (var stream = File.OpenRead(dll))
                {
                    Validation.Require(stream.Length > 0 && stream.Length <= limit, "DLL のサイズが不正です。");
                    dllHash = sha.ComputeHash(stream);
                }
                var digest = sha.ComputeHash(sha.ComputeHash(metadata).Concat(dllHash).ToArray());
                hash = BitConverter.ToString(digest).Replace("-", "");
            }
            return bytes;
        }

        private static void RejectLink(string file)
        {
            Validation.Require((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0,
                "リンク先のファイルは読み込めません。");
        }
    }
}
