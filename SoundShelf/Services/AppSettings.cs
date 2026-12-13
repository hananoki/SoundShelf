using System.IO;
namespace SoundShelf.Services;

public class AppSettings
{
	public List<string> RootFolders { get; set; } = new();
	public double Volume { get; set; } = 0.8;
	public bool AutoPlay { get; set; } = true;
	public bool IncludeSubfolders { get; set; } = true;
	public bool DarkMode { get; set; }
	public double? WindowLeft { get; set; }
	public double? WindowTop { get; set; }
	public double WindowWidth { get; set; } = 1200;
	public double WindowHeight { get; set; } = 760;
	public bool Maximized { get; set; }

	public static AppSettings Load()
	{
		try
		{
			return JsonUtil.Read<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings();
		}
		catch
		{
			// 壊れていたら黙って消さず、退避してから初期値で起動する
			try { File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".broken", true); } catch { }
			return new AppSettings();
		}
	}

	public void Save() => JsonUtil.WriteAtomic(AppPaths.SettingsFile, this, JsonUtil.Indented);
}

public class LibraryCache
{
	public int Version { get; set; } = 1;
	public List<Models.SoundFile> Files { get; set; } = new();

	public static LibraryCache Load()
	{
		try
		{
			return JsonUtil.Read<LibraryCache>(AppPaths.LibraryFile) ?? new LibraryCache();
		}
		catch
		{
			// キャッシュは作り直せるので、壊れていたら空にする（再スキャンで復元）
			return new LibraryCache();
		}
	}

	public void Save() => JsonUtil.WriteAtomic(AppPaths.LibraryFile, this, JsonUtil.Compact);
}
