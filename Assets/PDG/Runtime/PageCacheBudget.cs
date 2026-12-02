using System;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;

namespace PdgWorld
{
    public static class PageCacheBudget
    {
        // Only visit the cache's own two-hex shard / matching 64-hex filename layout. Never follow links.
        static bool Hex(string name) => name.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');
        public static long Trim(string root, long maxBytes)
        {
            if (maxBytes < 0)
                throw new ArgumentOutOfRangeException();
            var dir = new DirectoryInfo(root);
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                return 0;
            var files = new List<FileInfo>();
            foreach (var shard in dir.EnumerateDirectories())
            {
                if (shard.Name.Length != 2 || !Hex(shard.Name) || (shard.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                foreach (var file in shard.EnumerateFiles("*.page"))
                {
                    var name = Path.GetFileNameWithoutExtension(file.Name);
                    if (name.Length == 64 && Hex(name) && name.StartsWith(shard.Name, StringComparison.Ordinal) && (file.Attributes & FileAttributes.ReparsePoint) == 0)
                        files.Add(file);
                }
            }

            long bytes = 0;
            var items = new List<(FileInfo file, long length, DateTime age)>();
            foreach (var f in files)
                try
                {
                    long len = f.Length;
                    items.Add((f, len, f.LastWriteTimeUtc));
                    bytes += len;
                }
                catch (IOException)
                {
                }

            foreach (var item in items.OrderBy(f => f.age))
            {
                if (bytes <= maxBytes)
                    break;
                try
                {
                    item.file.Delete();
                    bytes -= item.length;
                }
                catch (IOException)
                {
                }
            }

            return bytes;
        }

        static readonly HashSet<string> running = new HashSet<string>();
        public static void Request(string root, long limit)
        {
            lock (running)
            {
                if (!running.Add(root))
                    return;
            }

            Task.Run(() =>
            {
                try
                {
                    Trim(root, limit);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
                finally
                {
                    lock (running)
                        running.Remove(root);
                }
            });
        }
    }
}
