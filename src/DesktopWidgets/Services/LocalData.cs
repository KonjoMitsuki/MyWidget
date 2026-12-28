using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DesktopWidgets.Core;

namespace DesktopWidgets.Services
{
    internal sealed class CacheStore
    {
        internal const int Limit = 20_000_000;
        private const int Header = sizeof(long);
        private readonly object gate = new object();
        private readonly string folder;
        private readonly Func<DateTime> now;
        private readonly int budget;
        private static readonly Regex FileName = new Regex(@"\A[A-F0-9]{64}\.bin\z");

        internal CacheStore(string path, int budget = Limit, Func<DateTime> clock = null)
        {
            folder = path;
            this.budget = budget;
            now = clock ?? (() => DateTime.UtcNow);
        }

        private string PathFor(string scope, string key)
        {
            Validation.CheckKey(key);
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(scope + "/" + key));
                return Path.Combine(folder, BitConverter.ToString(digest).Replace("-", "") + ".bin");
            }
        }

        private IEnumerable<FileInfo> Files()
        {
            if (!Directory.Exists(folder)) return Enumerable.Empty<FileInfo>();
            var directory = new DirectoryInfo(folder);
            Validation.Require((directory.Attributes & FileAttributes.ReparsePoint) == 0, "キャッシュ先がリンクです。");
            return directory.EnumerateFiles("*.bin").Where(f => FileName.IsMatch(f.Name) &&
                (f.Attributes & FileAttributes.ReparsePoint) == 0);
        }

        internal long Bytes { get { lock (gate) return Files().Sum(f => f.Length); } }

        internal void Clear()
        {
            lock (gate)
                foreach (var file in Files()) file.Delete();
        }

        internal void Prune()
        {
            lock (gate) MakeRoom(0);
        }

        private void MakeRoom(int count)
        {
            var kept = new Queue<FileInfo>();
            long total = count;
            long utc = now().Ticks;
            foreach (var file in Files().OrderBy(f => f.LastWriteTimeUtc))
            {
                bool expired = file.Length < Header || file.Length > budget;
                if (!expired)
                    using (var input = new BinaryReader(file.OpenRead()))
                        expired = input.ReadInt64() <= utc;
                if (expired) { file.Delete(); continue; }
                kept.Enqueue(file);
                total += file.Length;
            }
            while (total > budget || kept.Count + (count > 0 ? 1 : 0) > 2048)
            {
                var oldest = kept.Dequeue();
                total -= oldest.Length;
                oldest.Delete();
            }
        }

        internal void Put(string scope, string key, byte[] bytes, TimeSpan lifetime)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length > budget - Header) throw new ArgumentOutOfRangeException(nameof(bytes));
            if (lifetime <= TimeSpan.Zero) { Remove(scope, key); return; }
            var expiration = now().Add(lifetime > TimeSpan.FromDays(7) ? TimeSpan.FromDays(7) : lifetime);
            lock (gate)
            {
                var path = PathFor(scope, key);
                var directory = Directory.CreateDirectory(folder);
                Validation.Require((directory.Attributes & FileAttributes.ReparsePoint) == 0, "キャッシュ先がリンクです。");
                File.Delete(path);
                MakeRoom(bytes.Length + Header);
                using (var output = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write)))
                {
                    // An interrupted write stays expired until the payload is complete.
                    output.Write(0L);
                    output.Write(bytes);
                    output.Flush();
                    output.Seek(0, SeekOrigin.Begin);
                    output.Write(expiration.Ticks);
                }
            }
        }

        internal byte[] Get(string scope, string key)
        {
            lock (gate)
            {
                var path = PathFor(scope, key);
                if (!File.Exists(path)) return null;
                var file = new FileInfo(path);
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    (file.Directory.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                if (file.Length >= Header && file.Length <= budget)
                    using (var input = new BinaryReader(file.OpenRead()))
                        if (input.ReadInt64() > now().Ticks) return input.ReadBytes((int)file.Length - Header);
                file.Delete();
                return null;
            }
        }

        internal void Remove(string scope, string key)
        {
            lock (gate)
            {
                var path = PathFor(scope, key);
                if (File.Exists(path) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                    File.Delete(path);
            }
        }
    }

    internal sealed class EventLog
    {
        internal const int FileLimit = 1_000_000;
        private readonly object gate = new object();
        private readonly string current, previous;
        private readonly int limit;
        internal EventLog(string directory, int limit = FileLimit)
        {
            current = Path.Combine(directory, "events.log");
            previous = current + ".1";
            this.limit = limit;
        }

        private static long Length(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;
        internal long Bytes { get { lock (gate) return Length(current) + Length(previous); } }

        // Callers supply event names and validated identifiers, never tokens, URLs or exception messages.
        internal void Write(string action, Exception error = null)
        {
            try
            {
                string line = DateTime.UtcNow.ToString("o") + " " + action +
                    (error == null ? "" : " " + error.GetType().Name) + "\r\n";
                var bytes = Encoding.UTF8.GetBytes(line);
                if (bytes.Length > limit) return;
                lock (gate)
                {
                    if (Length(previous) > limit) File.Delete(previous);
                    if (Length(current) + bytes.Length > limit)
                    {
                        File.Delete(previous);
                        if (Length(current) > limit) File.Delete(current);
                        else File.Move(current, previous);
                    }
                    using (var file = new FileStream(current, FileMode.Append, FileAccess.Write, FileShare.Read))
                        file.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }
}
