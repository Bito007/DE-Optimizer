using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace DEOptimizer.Core
{
    public class FoundFile
    {
        public string Path, Folder, Name;
        public long Size;
        public DateTime Modified;
        public string DupGroup; // mesmo valor = arquivos idênticos
    }

    /// <summary>Procura arquivos grandes, baixados e duplicados para o usuário liberar espaço.</summary>
    public static class FileScan
    {
        public static string Downloads
        {
            get
            {
                try
                {
                    string p = Reg.GetStr(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders", "{374DE290-123F-4565-9164-39C4925E467B}");
                    if (!string.IsNullOrEmpty(p)) p = Environment.ExpandEnvironmentVariables(p);
                    if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
                }
                catch { }
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }

        public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Pastas que não vale a pena varrer (sistema, caches, lixeira)
        static readonly string[] Skip = { "windows", "$recycle.bin", "system volume information", "program files", "program files (x86)", "programdata", "appdata\\local\\temp" };

        static bool Ignore(string dir)
        {
            string l = dir.ToLowerInvariant();
            return Skip.Any(s => l.Contains("\\" + s) || l.EndsWith("\\" + s));
        }

        static IEnumerable<string> Walk(string root, bool skipSystem, Func<bool> cancel)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                if (cancel != null && cancel()) yield break;
                string dir = stack.Pop();
                string[] subs = null, files = null;
                try { subs = Directory.GetDirectories(dir); } catch { }
                try { files = Directory.GetFiles(dir); } catch { }
                if (files != null) foreach (var f in files) yield return f;
                if (subs != null)
                    foreach (var s in subs)
                    {
                        try { if ((new DirectoryInfo(s).Attributes & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                        if (skipSystem && Ignore(s)) continue;
                        stack.Push(s);
                    }
            }
        }

        static FoundFile Info(string f)
        {
            try
            {
                var fi = new FileInfo(f);
                return new FoundFile { Path = f, Folder = fi.DirectoryName, Name = fi.Name, Size = fi.Length, Modified = fi.LastWriteTime };
            }
            catch { return null; }
        }

        /// <summary>Arquivos acima de um tamanho mínimo (MB), do maior para o menor.</summary>
        public static List<FoundFile> Large(string root, long minBytes, Func<bool> cancel, int max = 300)
        {
            var list = new List<FoundFile>();
            foreach (var f in Walk(root, true, cancel))
            {
                if (cancel != null && cancel()) break;
                var i = Info(f);
                if (i != null && i.Size >= minBytes) list.Add(i);
            }
            return list.OrderByDescending(x => x.Size).Take(max).ToList();
        }

        /// <summary>Tudo na pasta Downloads, do maior para o menor.</summary>
        public static List<FoundFile> DownloadsList(Func<bool> cancel, int max = 500)
        {
            var list = new List<FoundFile>();
            if (!Directory.Exists(Downloads)) return list;
            foreach (var f in Walk(Downloads, false, cancel))
            {
                var i = Info(f);
                if (i != null) list.Add(i);
            }
            return list.OrderByDescending(x => x.Size).Take(max).ToList();
        }

        static string QuickHash(string path, long size)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                using (var md5 = MD5.Create())
                {
                    // Amostra: começo, meio e fim — rápido mesmo em arquivos enormes
                    byte[] buf = new byte[65536];
                    void Feed(long pos)
                    {
                        if (pos < 0) return;
                        fs.Position = Math.Min(pos, Math.Max(0, size - buf.Length));
                        int n = fs.Read(buf, 0, buf.Length);
                        if (n > 0) md5.TransformBlock(buf, 0, n, null, 0);
                    }
                    Feed(0);
                    if (size > buf.Length) Feed(size / 2);
                    if (size > buf.Length * 2) Feed(size - buf.Length);
                    md5.TransformFinalBlock(BitConverter.GetBytes(size), 0, 8);
                    return BitConverter.ToString(md5.Hash);
                }
            }
            catch { return null; }
        }

        /// <summary>Arquivos idênticos (mesmo tamanho e conteúdo). Agrupados por DupGroup.</summary>
        public static List<FoundFile> Duplicates(string root, long minBytes, Func<bool> cancel, int maxGroups = 200)
        {
            // 1ª passada: agrupa por tamanho
            var bySize = new Dictionary<long, List<string>>();
            foreach (var f in Walk(root, true, cancel))
            {
                if (cancel != null && cancel()) return new List<FoundFile>();
                var i = Info(f);
                if (i == null || i.Size < minBytes) continue;
                if (!bySize.TryGetValue(i.Size, out var l)) bySize[i.Size] = l = new List<string>();
                l.Add(f);
            }
            // 2ª passada: só grupos com mais de 1, confirma por hash
            var result = new List<FoundFile>();
            int group = 0;
            foreach (var kv in bySize.Where(k => k.Value.Count > 1).OrderByDescending(k => k.Key))
            {
                if (cancel != null && cancel()) break;
                var byHash = new Dictionary<string, List<string>>();
                foreach (var f in kv.Value)
                {
                    var h = QuickHash(f, kv.Key);
                    if (h == null) continue;
                    if (!byHash.TryGetValue(h, out var l)) byHash[h] = l = new List<string>();
                    l.Add(f);
                }
                foreach (var hg in byHash.Where(h => h.Value.Count > 1))
                {
                    if (group >= maxGroups) return result;
                    string gid = "G" + (++group);
                    foreach (var f in hg.Value)
                    {
                        var i = Info(f);
                        if (i != null) { i.DupGroup = gid; result.Add(i); }
                    }
                }
            }
            return result;
        }

        public static long WastedByDuplicates(List<FoundFile> dups) =>
            dups.GroupBy(d => d.DupGroup).Sum(g => g.Skip(1).Sum(f => f.Size));

        /// <summary>Pastas vazias (sem nenhum arquivo em toda a subárvore). Devolve só as de nível mais alto.</summary>
        public static List<FoundFile> EmptyFolders(string root, Func<bool> cancel, int max = 1000)
        {
            var tops = new List<string>();
            bool Walk(string dir)
            {
                if (cancel != null && cancel()) return false;
                string[] files = null, subs = null;
                try { files = Directory.GetFiles(dir); } catch { return false; } // inacessível: trata como não vazia
                bool hasFile = files.Length > 0;
                try { subs = Directory.GetDirectories(dir); } catch { subs = new string[0]; }
                bool allChildEmpty = true;
                var childFlags = new List<(string path, bool empty)>();
                foreach (var s in subs)
                {
                    try { if ((new DirectoryInfo(s).Attributes & FileAttributes.ReparsePoint) != 0) { allChildEmpty = false; continue; } } catch { allChildEmpty = false; continue; }
                    bool e = Walk(s);
                    childFlags.Add((s, e));
                    if (!e) allChildEmpty = false;
                }
                bool empty = !hasFile && allChildEmpty;
                if (!empty)
                    foreach (var cf in childFlags)
                        if (cf.empty && tops.Count < max) tops.Add(cf.path);
                return empty;
            }
            try { if (Walk(root) && !Ignore(root)) tops.Add(root); } catch { }
            return tops.Select(p =>
            {
                try { var di = new DirectoryInfo(p); return new FoundFile { Path = p, Folder = di.Parent?.FullName ?? p, Name = di.Name, Size = 0, Modified = di.LastWriteTime }; }
                catch { return null; }
            }).Where(x => x != null).OrderBy(x => x.Path).ToList();
        }
    }
}
