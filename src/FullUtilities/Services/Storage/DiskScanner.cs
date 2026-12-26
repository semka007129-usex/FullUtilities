using System.IO;

namespace FullUtilities.Services.Storage;

/// <summary>Узел дерева диска: папка, файл или «прочие мелкие файлы» папки.</summary>
public sealed class DirNode
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public bool IsDir { get; init; }

    /// <summary>Сводный узел для мелких файлов, не вошедших в список крупнейших.</summary>
    public bool IsAggregate { get; init; }
    public long Size { get; set; }
    public int FileCount { get; set; }
    public DirNode? Parent { get; set; }

    /// <summary>Дочерние элементы по убыванию размера.</summary>
    public List<DirNode> Children { get; set; } = [];

    // Кэш раскладки карты (вычисляется по требованию)
    internal System.Windows.Rect[]? LayoutRects;
    internal int LayoutVersion = -1;

    public void Remove(DirNode child)
    {
        if (!Children.Remove(child)) return;
        for (var n = this; n is not null; n = n.Parent)
        {
            n.Size -= child.Size;
            n.LayoutVersion = -1;
        }
    }
}

/// <summary>
/// Быстрый подсчёт занятого места: полное дерево папок, а из файлов в дереве хранятся только
/// самые крупные в каждой папке (остальные объединяются), чтобы большие диски не занимали много памяти.
/// </summary>
public static class DiskScanner
{
    private const int KeepFilesPerDir = 40;

    public sealed class Progress
    {
        public long Files;
        public long Bytes;
        public string Current = "";
    }

    public static DirNode Scan(string root, Progress progress, CancellationToken ct)
    {
        var node = new DirNode
        {
            Name = root.TrimEnd('\\'),
            FullPath = root,
            IsDir = true,
        };
        ScanDir(node, progress, ct, depth: 0);
        return node;
    }

    private static void ScanDir(DirNode node, Progress progress, CancellationToken ct, int depth)
    {
        ct.ThrowIfCancellationRequested();
        if (depth <= 2) progress.Current = node.FullPath;

        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint, // не идём по ссылкам-переходам (иначе двойной подсчёт)
            ReturnSpecialDirectories = false,
        };

        var dirs = new List<DirNode>();
        var files = new List<DirNode>();
        try
        {
            foreach (var info in new DirectoryInfo(node.FullPath).EnumerateFileSystemInfos("*", opts))
            {
                if (info is DirectoryInfo d)
                {
                    dirs.Add(new DirNode { Name = d.Name, FullPath = d.FullName, IsDir = true, Parent = node });
                }
                else if (info is FileInfo f)
                {
                    long len;
                    try { len = f.Length; } catch { continue; }
                    files.Add(new DirNode { Name = f.Name, FullPath = f.FullName, Size = len, Parent = node });
                    Interlocked.Increment(ref progress.Files);
                    Interlocked.Add(ref progress.Bytes, len);
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }

        // Крупные ветки (верхние уровни) сканируем параллельно
        if (depth <= 1 && dirs.Count > 1)
            Parallel.ForEach(dirs, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount },
                d => ScanDir(d, progress, ct, depth + 1));
        else
            foreach (var d in dirs) ScanDir(d, progress, ct, depth + 1);

        files.Sort((a, b) => b.Size.CompareTo(a.Size));
        var kept = files.Take(KeepFilesPerDir).ToList();
        var rest = files.Skip(KeepFilesPerDir).ToList();

        var children = new List<DirNode>(dirs.Count + kept.Count + 1);
        children.AddRange(dirs);
        children.AddRange(kept);
        if (rest.Count > 0)
        {
            children.Add(new DirNode
            {
                Name = L.F("Прочие файлы ({0})", rest.Count),
                FullPath = node.FullPath,
                IsAggregate = true,
                Size = rest.Sum(r => r.Size),
                FileCount = rest.Count,
                Parent = node,
            });
        }
        children.RemoveAll(c => c.Size <= 0 && !c.IsDir);
        children.Sort((a, b) => b.Size.CompareTo(a.Size));

        node.Children = children;
        node.Size = children.Sum(c => c.Size);
        node.FileCount = files.Count + dirs.Sum(d => d.FileCount);
    }
}
