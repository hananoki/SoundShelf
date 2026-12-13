using System.IO;
using SoundShelf.Services;

namespace SoundShelf.Models;

public class FolderNode
{
	public FolderNode(string name, string fullPath, string rootPath)
	{
		Name = name;
		FullPath = fullPath;
		RootPath = rootPath;
	}

	public string Name { get; }
	public string FullPath { get; }
	public string RootPath { get; }
	public FolderNode? Parent { get; set; }
	public bool IsMissing { get; set; }
	public bool IsExpanded { get; set; }
	public int TotalCount { get; set; }
	public List<FolderNode> Children { get; } = new();
	public List<SoundFile> Files { get; } = new();

	public string DisplayName => IsMissing ? $"{Name}（見つかりません）" : $"{Name} ({TotalCount:N0})";

	public void Collect(List<SoundFile> list, bool recursive)
	{
		list.AddRange(Files);
		if (!recursive) return;
		foreach (var c in Children) c.Collect(list, true);
	}

	private void SortChildren()
	{
		Children.Sort((a, b) => NaturalComparer.Compare(a.Name, b.Name));
		foreach (var c in Children) c.SortChildren();
	}

	public static List<FolderNode> Build(IEnumerable<string> rootPaths, IEnumerable<SoundFile> files)
	{
		var roots = new List<FolderNode>();
		var map = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);

		// 他の登録フォルダの中にある登録フォルダは、上のフォルダのツリーにまとめる（単独では出さない）
		var paths = rootPaths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
		var tops = paths.Where(r => !paths.Any(o => !PathUtil.SamePath(o, r) && PathUtil.IsUnder(r, o)));

		foreach (var r in tops)
		{
			if (map.ContainsKey(r)) continue;
			var node = new FolderNode(r, r, r)
			{
				IsExpanded = true,
				IsMissing = !Directory.Exists(r),
			};
			roots.Add(node);
			map[r] = node;
		}

		foreach (var f in files)
		{
			var root = roots.FirstOrDefault(r => PathUtil.IsUnder(f.Path, r.FullPath));
			if (root == null) continue;
			var dir = Path.GetDirectoryName(f.Path);
			if (dir == null) continue;

			var node = GetOrCreate(dir, root, map);
			node.Files.Add(f);
			for (var n = node; n != null; n = n.Parent) n.TotalCount++;
		}

		foreach (var r in roots) r.SortChildren();
		return roots;
	}

	private static FolderNode GetOrCreate(string dir, FolderNode root, Dictionary<string, FolderNode> map)
	{
		if (map.TryGetValue(dir, out var existing)) return existing;

		var parentDir = Path.GetDirectoryName(dir);
		if (parentDir == null || !PathUtil.IsUnder(dir, root.FullPath)) return root;

		var parent = GetOrCreate(parentDir, root, map);
		var node = new FolderNode(Path.GetFileName(dir), dir, root.FullPath) { Parent = parent };
		parent.Children.Add(node);
		map[dir] = node;
		return node;
	}
}
