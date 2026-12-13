using System.IO;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace SoundShelf.Services;

/// <summary>
/// 設定・キャッシュの置き場所。
/// 既定は %AppData%\SoundShelf。exe の横に "portable" ファイルがあるときは exe の横（ポータブル）。
/// ポータブルの切り替えは画面のチェックボックスから行う。
/// </summary>
public static class AppPaths
{
	public static string ExeDir { get; } = AppContext.BaseDirectory;
	public static string AppDataDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundShelf");
	public static string PortableMarker => Path.Combine(ExeDir, "portable");

	public static bool IsPortable { get; private set; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable"));

	public static string BaseDir => IsPortable ? ExeDir : AppDataDir;
	public static string SettingsFile => Path.Combine(BaseDir, "settings.json");
	public static string DataDir => Path.Combine(BaseDir, "Data");
	public static string LibraryFile => Path.Combine(DataDir, "library.json");

	/// <summary>目印ファイルを作る／消す。exe の横に書けないときは例外</summary>
	public static void SetPortable(bool portable)
	{
		if (portable)
		{
			File.WriteAllText(PortableMarker, "このファイルがあると、SoundShelf は設定とキャッシュを exe と同じフォルダに保存します。\r\n");
		}
		else
		{
			File.Delete(PortableMarker);
		}
		IsPortable = portable;
	}

	/// <summary>
	/// 以前の版（exe の横に保存していた）からの引っ越し。
	/// ポータブルでなく、%AppData% にまだ設定がなく、exe の横に設定があるときだけ移す。
	/// </summary>
	public static void MigrateLegacy()
	{
		if (IsPortable) return;
		var oldSettings = Path.Combine(ExeDir, "settings.json");
		var oldLibrary = Path.Combine(ExeDir, "Data", "library.json");
		if (File.Exists(SettingsFile) || !File.Exists(oldSettings)) return;

		try
		{
			Directory.CreateDirectory(DataDir);
			File.Copy(oldSettings, SettingsFile, false);
			if (File.Exists(oldLibrary) && !File.Exists(LibraryFile)) File.Copy(oldLibrary, LibraryFile, false);
			DeleteFiles(oldSettings, oldLibrary);
		}
		catch
		{
			// 移せなくても起動は続ける（元のファイルは残っている）
		}
	}

	/// <summary>設定とキャッシュを消し、空になった Data フォルダも消す（失敗しても無視）</summary>
	public static void DeleteFiles(string settingsFile, string libraryFile)
	{
		try { File.Delete(settingsFile); } catch { }
		try { File.Delete(libraryFile); } catch { }
		try
		{
			var dir = Path.GetDirectoryName(libraryFile);
			if (dir != null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
		}
		catch { }
	}
}

public static class PathUtil
{
	public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

	public static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	public static bool IsUnder(string path, string root)
	{
		if (root.Length == 0) return false;
		var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
		return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
	}
}

/// <summary>エクスプローラーと同じ並び（kick_2 が kick_10 より前）</summary>
public static class NaturalComparer
{
	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int StrCmpLogicalW(string x, string y);

	public static int Compare(string? a, string? b) => StrCmpLogicalW(a ?? "", b ?? "");
}

public static class TimeFormat
{
	public static string Format(double seconds)
	{
		var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
		if (t.TotalHours >= 1) return t.ToString(@"h\:mm\:ss");
		return $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
	}
}

public static class JsonUtil
{
	public static readonly JsonSerializerOptions Indented = new()
	{
		WriteIndented = true,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
	};

	public static readonly JsonSerializerOptions Compact = new()
	{
		WriteIndented = false,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
	};

	public static T? Read<T>(string path)
	{
		if (!File.Exists(path)) return default;
		using var s = File.OpenRead(path);
		return JsonSerializer.Deserialize<T>(s, Indented);
	}

	/// <summary>一時ファイルに書いてから置き換える（書き込み途中で落ちても壊れない）</summary>
	public static void WriteAtomic<T>(string path, T value, JsonSerializerOptions options)
	{
		var dir = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
		var tmp = path + ".tmp";
		using (var s = File.Create(tmp))
		{
			JsonSerializer.Serialize(s, value, options);
		}
		File.Move(tmp, path, true);
	}
}
