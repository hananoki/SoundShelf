using System.IO;
using SoundShelf.Models;

namespace SoundShelf.Services;

/// <summary>Total が 0 のときは「件数が分からない段階」（ファイルを探している途中）</summary>
public record ScanProgress(string Message, int Done, int Total);

public class ScanResult
{
	public List<SoundFile> Files { get; } = new();
	public List<string> MissingRoots { get; } = new();
	public int Updated { get; set; }
	public int Errors { get; set; }
	public bool Cancelled { get; set; }
}

public static class LibraryScanner
{
	public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
	{
		".wav", ".mp3", ".flac", ".aif", ".aiff", ".m4a", ".wma",
	};

	/// <summary>
	/// サイズと更新日時が前回と同じファイルはキャッシュを使い、変わったものだけ読み直す。
	/// 見つからないフォルダ（外付けを外している等）の分はキャッシュを消さずに残す。
	/// ファイルを探している途中で中止したら OperationCanceledException（何も変えない）。
	/// 情報の読み込み中に中止したら、読み込み済みの分だけ入れて Cancelled = true で返す。
	/// </summary>
	public static ScanResult Scan(IReadOnlyList<string> roots, Dictionary<string, SoundFile> existing, IProgress<ScanProgress>? progress, CancellationToken ct)
	{
		var result = new ScanResult();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var found = new List<FileInfo>();
		var options = new EnumerationOptions
		{
			RecurseSubdirectories = true,
			IgnoreInaccessible = true,
		};

		progress?.Report(new ScanProgress("ファイルを探しています…", 0, 0));

		foreach (var root in roots)
		{
			ct.ThrowIfCancellationRequested();

			if (!Directory.Exists(root))
			{
				result.MissingRoots.Add(root);
				foreach (var e in existing.Values)
				{
					if (PathUtil.IsUnder(e.Path, root) && seen.Add(e.Path)) result.Files.Add(e);
				}
				continue;
			}

			foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*", options))
			{
				if (!Extensions.Contains(fi.Extension)) continue;
				if (fi.Name.StartsWith("._", StringComparison.Ordinal)) continue; // Mac のゴミファイル
				if (!seen.Add(fi.FullName)) continue;
				found.Add(fi);
				if (found.Count % 200 == 0)
				{
					ct.ThrowIfCancellationRequested();
					progress?.Report(new ScanProgress("ファイルを探しています…", found.Count, 0));
				}
			}
		}

		var items = new SoundFile?[found.Count];
		int done = 0;
		int updated = 0;
		int total = found.Count;

		progress?.Report(new ScanProgress("情報を読み込んでいます…", 0, total));

		Parallel.For(0, total, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (i, state) =>
		{
			if (ct.IsCancellationRequested)
			{
				state.Stop();
				return;
			}

			var fi = found[i];
			if (existing.TryGetValue(fi.FullName, out var old)
				&& old.Size == fi.Length
				&& old.LastWriteUtc.Ticks == fi.LastWriteTimeUtc.Ticks)
			{
				items[i] = old;
			}
			else
			{
				items[i] = AudioMetadataReader.Read(fi);
				Interlocked.Increment(ref updated);
			}

			int d = Interlocked.Increment(ref done);
			if (d % 100 == 0) progress?.Report(new ScanProgress("情報を読み込んでいます…", d, total));
		});

		for (int i = 0; i < items.Length; i++)
		{
			var item = items[i];
			if (item != null)
			{
				result.Files.Add(item);
			}
			else if (existing.TryGetValue(found[i].FullName, out var old))
			{
				// 中止で読めなかった分は、前回の情報があればそれを残す
				result.Files.Add(old);
			}
		}

		result.Cancelled = ct.IsCancellationRequested && done < total;
		result.Updated = updated;
		result.Errors = result.Files.Count(f => f.Error != null);
		if (!result.Cancelled) progress?.Report(new ScanProgress("情報を読み込んでいます…", total, total));
		return result;
	}
}
