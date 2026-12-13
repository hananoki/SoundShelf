using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Diagnostics;
using System.Windows.Media;
using Microsoft.Win32;
using SoundShelf.Models;
using SoundShelf.Services;

namespace SoundShelf;

public partial class MainWindow : Window
{
	private readonly AudioPlayer _player = new();
	private readonly Stopwatch _clock = new();
	private double _anchorSec;
	private bool _rendering;
	private bool _roundedCorners;
	private Point _dragStart;
	private SoundFile? _dragCandidate;
	private CancellationTokenSource? _detailCts;
	private string? _detailPath;
	private SoundFile? _detailFile;
	private readonly AppSettings _settings;
	private LibraryCache _cache = new();
	private List<SoundFile> _currentFiles = new();
	private FolderNode? _currentNode;
	private string _sortKey = "Name";
	private bool _sortAscending = true;
	private bool _updatingSeek;
	private bool _dragging;
	private bool _suppressAutoPlay;
	private bool _scanning;

	public MainWindow()
	{
		AppPaths.MigrateLegacy();
		_settings = AppSettings.Load();
		ThemeManager.Apply(_settings.DarkMode);
		InitializeComponent();
		ApplyWindowBounds();
		UpdateThemeButton();
		UpdateMaximizeButton();

		VolumeSlider.Value = _settings.Volume;
		AutoPlayCheck.IsChecked = _settings.AutoPlay;
		IncludeSubfoldersCheck.IsChecked = _settings.IncludeSubfolders;
		PortableCheck.IsChecked = AppPaths.IsPortable;
		UpdatePortableToolTip();
		_player.Volume = (float)_settings.Volume;

		_player.PlaybackEnded += Player_PlaybackEnded;
		DetailWave.SeekRequested += DetailWave_SeekRequested;
	}

	// ───────── タイトルバー ─────────

	private void ThemeButton_Click(object sender, RoutedEventArgs e)
	{
		_settings.DarkMode = !_settings.DarkMode;
		ThemeManager.Apply(_settings.DarkMode);
		UpdateThemeButton();
		ApplyDwmBorderColor();
		SaveSettingsSafe();
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		// Windows 11 なら角丸にして、枠線は DWM に描かせる（自前の枠線は角で切れるので消す）
		_roundedCorners = WindowEffects.TryRoundCorners(this);
		ApplyDwmBorderColor();
		UpdateMaximizeButton();
	}

	private void ApplyDwmBorderColor()
	{
		if (!_roundedCorners) return;
		if (TryFindResource("Border.Main") is SolidColorBrush b) WindowEffects.SetBorderColor(this, b.Color);
	}

	private void UpdateThemeButton()
	{
		// ライト時は月（ダークへ）、ダーク時は太陽（ライトへ）
		ThemeButton.Content = _settings.DarkMode ? "" : "";
		ThemeButton.ToolTip = _settings.DarkMode ? "ライトモードに切り替え" : "ダークモードに切り替え";
	}

	private void MinimizeButton_Click(object sender, RoutedEventArgs e)
	{
		SystemCommands.MinimizeWindow(this);
	}

	private void MaximizeButton_Click(object sender, RoutedEventArgs e)
	{
		if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
		else SystemCommands.MaximizeWindow(this);
	}

	private void CloseButton_Click(object sender, RoutedEventArgs e)
	{
		SystemCommands.CloseWindow(this);
	}

	private void Window_StateChanged(object? sender, EventArgs e)
	{
		UpdateMaximizeButton();
	}

	private void UpdateMaximizeButton()
	{
		bool max = WindowState == WindowState.Maximized;
		MaximizeButton.Content = max ? "" : "";
		MaximizeButton.ToolTip = max ? "元に戻す（縮小）" : "最大化";

		// 最大化時は枠の分だけ画面外にはみ出すので、その分内側に寄せる
		var rb = SystemParameters.WindowResizeBorderThickness;
		RootBorder.Margin = max ? new Thickness(rb.Left + 4, rb.Top + 4, rb.Right + 4, rb.Bottom + 4) : new Thickness(0);
		RootBorder.BorderThickness = max || _roundedCorners ? new Thickness(0) : new Thickness(1);
	}

	private void Window_Activated(object? sender, EventArgs e)
	{
		TitleText.Opacity = 1.0;
	}

	private void Window_Deactivated(object? sender, EventArgs e)
	{
		TitleText.Opacity = 0.5;
	}

	// ───────── 起動・終了 ─────────

	private void ApplyWindowBounds()
	{
		if (_settings.WindowWidth >= 400) Width = _settings.WindowWidth;
		if (_settings.WindowHeight >= 300) Height = _settings.WindowHeight;

		if (_settings.WindowLeft is double left && _settings.WindowTop is double top)
		{
			double vl = SystemParameters.VirtualScreenLeft;
			double vt = SystemParameters.VirtualScreenTop;
			double vw = SystemParameters.VirtualScreenWidth;
			double vh = SystemParameters.VirtualScreenHeight;
			// 画面外（モニター構成が変わった等）なら中央に出す
			if (left >= vl - 50 && top >= vt - 50 && left + 100 <= vl + vw && top + 50 <= vt + vh)
			{
				WindowStartupLocation = WindowStartupLocation.Manual;
				Left = left;
				Top = top;
			}
		}
		if (_settings.Maximized) WindowState = WindowState.Maximized;
	}

	private async void Window_Loaded(object sender, RoutedEventArgs e)
	{
		StatusText.Text = "読み込み中…";
		_cache = await Task.Run(() => LibraryCache.Load());
		BuildTree();

		if (_settings.RootFolders.Count == 0)
		{
			StatusText.Text = "「フォルダを追加」で素材フォルダを登録してください";
		}
		else if (_cache.Files.Count == 0)
		{
			await RescanAsync();
		}
	}

	private void Window_Closing(object? sender, CancelEventArgs e)
	{
		StopPositionUpdates();
		_player.Dispose();

		// 表示中に作った波形をキャッシュに保存
		if (WaveformService.Dirty)
		{
			try { _cache.Save(); } catch { }
		}

		var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
		_settings.WindowLeft = b.Left;
		_settings.WindowTop = b.Top;
		_settings.WindowWidth = b.Width;
		_settings.WindowHeight = b.Height;
		_settings.Maximized = WindowState == WindowState.Maximized;
		SaveSettingsSafe();
	}

	private void SaveSettingsSafe()
	{
		try
		{
			_settings.Save();
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, $"設定を保存できませんでした。\n{AppPaths.SettingsFile}\n\n{ex.Message}", "保存エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
		}
	}

	// ───────── フォルダ管理 ─────────

	private async void AddFolderButton_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new OpenFolderDialog { Title = "素材フォルダを選択", Multiselect = true };
		if (dlg.ShowDialog(this) != true) return;

		bool added = false;
		foreach (var name in dlg.FolderNames)
		{
			var p = PathUtil.Normalize(name);
			if (_settings.RootFolders.Any(r => PathUtil.SamePath(r, p))) continue;
			_settings.RootFolders.Add(p);
			added = true;
		}
		if (!added) return;

		SaveSettingsSafe();
		await RescanAsync();
	}

	private async void RescanButton_Click(object sender, RoutedEventArgs e)
	{
		await RescanAsync();
	}

	/// <summary>ツリーで選んでいる項目の登録フォルダ（まとめ用の見出しを選んでいるときは null）</summary>
	private string? GetSelectedRootPath()
	{
		return FolderTree.SelectedItem is FolderNode { IsGroup: false } node ? node.RootPath : null;
	}

	private async void RelinkButton_Click(object sender, RoutedEventArgs e)
	{
		var root = GetSelectedRootPath();
		if (root == null)
		{
			MessageBox.Show(this, "左のツリーで、場所を変更する素材フォルダを選んでください。", "場所を変更", MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}

		var dlg = new OpenFolderDialog { Title = $"「{root}」の新しい場所を選択" };
		if (dlg.ShowDialog(this) != true) return;

		var newRoot = PathUtil.Normalize(dlg.FolderName);
		if (PathUtil.SamePath(root, newRoot)) return;
		if (_settings.RootFolders.Any(r => PathUtil.SamePath(r, newRoot)))
		{
			MessageBox.Show(this, "そのフォルダは既に登録されています。", "場所を変更", MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}

		// まとめて表示している中の登録フォルダも一緒に付け替える
		bool moved = false;
		for (int i = 0; i < _settings.RootFolders.Count; i++)
		{
			var r = _settings.RootFolders[i];
			if (PathUtil.SamePath(r, root) || PathUtil.IsUnder(r, root))
			{
				_settings.RootFolders[i] = PathUtil.Normalize(Path.Combine(newRoot, Path.GetRelativePath(root, r)));
				moved = true;
			}
		}
		if (!moved) return;
		_settings.RootFolders = _settings.RootFolders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

		// キャッシュのパスも付け替える（中身が同じなら再読み込みは起きない）
		foreach (var f in _cache.Files)
		{
			if (PathUtil.IsUnder(f.Path, root))
			{
				f.Path = Path.Combine(newRoot, Path.GetRelativePath(root, f.Path));
			}
		}

		SaveSettingsSafe();
		await RescanAsync();
	}

	private void RemoveRootButton_Click(object sender, RoutedEventArgs e)
	{
		var root = GetSelectedRootPath();
		if (root == null)
		{
			MessageBox.Show(this, "左のツリーで、登録解除する素材フォルダを選んでください。", "登録解除", MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}

		// まとめて表示している中の登録フォルダも一緒に解除する
		int nested = _settings.RootFolders.Count(r => PathUtil.IsUnder(r, root));
		var message = $"「{root}」の登録を解除しますか？";
		if (nested > 0) message += $"\n中にある登録フォルダ {nested} 件も一緒に解除します。";
		message += "\n（ファイル自体は削除されません）";

		var answer = MessageBox.Show(this, message, "登録解除", MessageBoxButton.YesNo, MessageBoxImage.Question);
		if (answer != MessageBoxResult.Yes) return;

		StopPlayback();
		_settings.RootFolders.RemoveAll(r => PathUtil.SamePath(r, root) || PathUtil.IsUnder(r, root));
		_cache.Files.RemoveAll(f => PathUtil.IsUnder(f.Path, root));
		SaveSettingsSafe();
		try { _cache.Save(); } catch { }
		BuildTree();
	}

	private async Task RescanAsync()
	{
		if (_scanning) return;
		if (_settings.RootFolders.Count == 0)
		{
			BuildTree();
			return;
		}

		_scanning = true;
		SetCommandsEnabled(false);
		try
		{
			var existing = new Dictionary<string, SoundFile>(StringComparer.OrdinalIgnoreCase);
			foreach (var f in _cache.Files) existing[f.Path] = f;
			var roots = _settings.RootFolders.ToList();
			using var cts = new CancellationTokenSource();
			ScanProgressWindow? dialog = null;
			ScanProgress? last = null;
			var progress = new Progress<ScanProgress>(p =>
			{
				last = p;
				StatusText.Text = p.Total > 0 ? $"{p.Message} {p.Done:N0} / {p.Total:N0}" : $"{p.Message} {p.Done:N0} 件";
				dialog?.Report(p);
			});

			var task = Task.Run(() => LibraryScanner.Scan(roots, existing, progress, cts.Token));

			// すぐ終わるとき（差分だけの再スキャン等）はダイアログを出さない
			if (await Task.WhenAny(task, Task.Delay(400)) != task)
			{
				dialog = new ScanProgressWindow(task, cts) { Owner = this };
				if (last != null) dialog.Report(last);
				dialog.ShowDialog();
				dialog = null;
			}

			ScanResult result;
			try
			{
				result = await task;
			}
			catch (OperationCanceledException)
			{
				StatusText.Text = "スキャンを中止しました（ファイル一覧は前回のままです）";
				return;
			}

			_cache.Files = result.Files;
			var cache = _cache;
			await Task.Run(() => cache.Save());

			BuildTree();
			string msg;
			if (result.Cancelled)
			{
				msg = $"スキャンを中止しました。読み込んだ分は保存済みです（「再スキャン」で残りを読み込みます）";
			}
			else
			{
				msg = $"スキャン完了: {result.Files.Count:N0} ファイル（新規・更新 {result.Updated:N0} / 読み込めない {result.Errors:N0}）";
			}
			if (result.MissingRoots.Count > 0) msg += $"　見つからないフォルダ {result.MissingRoots.Count} 件（登録は残しています）";
			StatusText.Text = msg;
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, ex.Message, "スキャンエラー", MessageBoxButton.OK, MessageBoxImage.Error);
		}
		finally
		{
			_scanning = false;
			SetCommandsEnabled(true);
		}
	}

	private void SetCommandsEnabled(bool enabled)
	{
		AddFolderButton.IsEnabled = enabled;
		RescanButton.IsEnabled = enabled;
		RelinkButton.IsEnabled = enabled;
		RemoveRootButton.IsEnabled = enabled;
		PortableCheck.IsEnabled = enabled;
	}

	// ───────── ポータブル ─────────

	private void PortableCheck_Click(object sender, RoutedEventArgs e)
	{
		bool want = PortableCheck.IsChecked == true;
		if (want == AppPaths.IsPortable) return;

		var oldSettings = AppPaths.SettingsFile;
		var oldLibrary = AppPaths.LibraryFile;

		try
		{
			// 切り替えてから、今の設定とキャッシュを新しい場所に書く
			AppPaths.SetPortable(want);
			_settings.Save();
			_cache.Save();
		}
		catch (Exception ex)
		{
			// 元に戻す
			try { AppPaths.SetPortable(!want); } catch { }
			PortableCheck.IsChecked = AppPaths.IsPortable;
			UpdatePortableToolTip();
			var where = want ? AppPaths.ExeDir : AppPaths.AppDataDir;
			MessageBox.Show(this, $"保存場所を切り替えられませんでした。\n{where}\n\n{ex.Message}", "ポータブル", MessageBoxButton.OK, MessageBoxImage.Warning);
			return;
		}

		// 書けたので、古い場所のファイルは消す（移動）
		AppPaths.DeleteFiles(oldSettings, oldLibrary);
		UpdatePortableToolTip();
		StatusText.Text = $"設定の保存場所を変更しました: {AppPaths.BaseDir}";
	}

	private void UpdatePortableToolTip()
	{
		PortableCheck.ToolTip = AppPaths.IsPortable
			? $"設定を exe と同じフォルダに保存しています\n{AppPaths.BaseDir}"
			: $"設定を AppData に保存しています\n{AppPaths.BaseDir}\nチェックすると exe と同じフォルダに保存します（フォルダごとコピーで移行できます）";
	}

	// ───────── ツリーと一覧 ─────────

	private void BuildTree()
	{
		var nodes = FolderNode.Build(_settings.RootFolders, _cache.Files);
		FolderTree.ItemsSource = nodes;
		_currentNode = null;
		ShowFiles(new List<SoundFile>());

		int missing = nodes.Count(n => n.IsMissing);
		StatusText.Text = $"{_cache.Files.Count:N0} ファイル登録済み" + (missing > 0 ? $"（見つからないフォルダ {missing} 件）" : "");
	}

	private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
	{
		_currentNode = e.NewValue as FolderNode;
		RefreshFileList();
	}

	private void IncludeSubfoldersCheck_Click(object sender, RoutedEventArgs e)
	{
		_settings.IncludeSubfolders = IncludeSubfoldersCheck.IsChecked == true;
		RefreshFileList();
	}

	private void RefreshFileList()
	{
		if (_currentNode == null)
		{
			ShowFiles(new List<SoundFile>());
			return;
		}

		var list = new List<SoundFile>();
		_currentNode.Collect(list, _settings.IncludeSubfolders);
		ShowFiles(list);

		double total = list.Sum(f => f.DurationSec);
		StatusText.Text = $"{_currentNode.FullPath}　{list.Count:N0} ファイル / 合計 {TimeFormat.Format(total)}";
	}

	private void ShowFiles(List<SoundFile> list)
	{
		_currentFiles = list;
		SortFiles();
		_suppressAutoPlay = true;
		FileList.ItemsSource = null;
		FileList.ItemsSource = _currentFiles;
		_suppressAutoPlay = false;
		if (_currentFiles.Count > 0) FileList.ScrollIntoView(_currentFiles[0]);
	}

	private void FileList_HeaderClick(object sender, RoutedEventArgs e)
	{
		if (e.OriginalSource is not GridViewColumnHeader { Tag: string key }) return;

		if (_sortKey == key) _sortAscending = !_sortAscending;
		else
		{
			_sortKey = key;
			_sortAscending = true;
		}

		var selected = FileList.SelectedItem;
		_suppressAutoPlay = true;
		SortFiles();
		FileList.ItemsSource = null;
		FileList.ItemsSource = _currentFiles;
		if (selected != null)
		{
			FileList.SelectedItem = selected;
			FileList.ScrollIntoView(selected);
		}
		_suppressAutoPlay = false;
	}

	private void SortFiles()
	{
		_currentFiles.Sort((a, b) =>
		{
			int c = ComparePrimary(a, b);
			if (c == 0) c = NaturalComparer.Compare(a.FileName, b.FileName);
			return _sortAscending ? c : -c;
		});
	}

	private int ComparePrimary(SoundFile a, SoundFile b)
	{
		switch (_sortKey)
		{
			case "Duration": return a.DurationSec.CompareTo(b.DurationSec);
			case "Type": return string.Compare(a.TypeText, b.TypeText, StringComparison.OrdinalIgnoreCase);
			case "SampleRate": return a.SampleRate.CompareTo(b.SampleRate);
			case "Bits": return a.Bits.CompareTo(b.Bits);
			case "Channels": return a.Channels.CompareTo(b.Channels);
			case "Size": return a.Size.CompareTo(b.Size);
			default: return 0;
		}
	}

	private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_suppressAutoPlay) return;
		if (_settings.AutoPlay && FileList.SelectedItem is SoundFile f) PlayFile(f);
	}

	private void FileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
	{
		if (e.OriginalSource is not DependencyObject d) return;
		if (ItemsControl.ContainerFromElement(FileList, d) is ListViewItem { Content: SoundFile f }) PlayFile(f);
	}

	// ───────── ドラッグ（ファイルとして外に持ち出す） ─────────

	private void FileList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
	{
		_dragCandidate = null;
		// 行の上で押したときだけ（見出し・スクロールバーは対象外）
		if (e.OriginalSource is not DependencyObject d) return;
		if (ItemsControl.ContainerFromElement(FileList, d) is not ListViewItem { Content: SoundFile f }) return;
		_dragCandidate = f;
		_dragStart = e.GetPosition(FileList);
	}

	private void FileList_PreviewMouseMove(object sender, MouseEventArgs e)
	{
		if (_dragCandidate == null) return;
		if (e.LeftButton != MouseButtonState.Pressed)
		{
			_dragCandidate = null;
			return;
		}

		var p = e.GetPosition(FileList);
		if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
			&& Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

		var file = _dragCandidate;
		_dragCandidate = null;
		if (!File.Exists(file.Path))
		{
			StatusText.Text = $"ファイルが見つかりません: {file.Path}";
			return;
		}

		// エクスプローラーからファイルをつまんだときと同じ形式（DAW・エクスプローラーにそのままドロップできる）
		var data = new DataObject(DataFormats.FileDrop, new[] { file.Path });
		DragDrop.DoDragDrop(FileList, data, DragDropEffects.Copy);
	}

	// ───────── 再生 ─────────

	private void PlayFile(SoundFile f)
	{
		try
		{
			_player.Play(f.Path);
			NowPlayingText.Text = f.FileName;
			LoadDetailWaveform(f);
			PlayButton.Content = "❚❚";
			StartPositionUpdates();
			UpdatePosition();
		}
		catch (Exception ex)
		{
			_player.Stop();
			ResetPlayerUi();
			StatusText.Text = $"再生できません: {f.FileName}（{ex.Message}）";
		}
	}

	private void StopPlayback()
	{
		_player.Stop();
		ResetPlayerUi();
	}

	private void ResetPlayerUi()
	{
		StopPositionUpdates();
		PlayButton.Content = "▶";
		_updatingSeek = true;
		SeekSlider.Value = 0;
		_updatingSeek = false;
		TimeText.Text = "0:00.0 / 0:00.0";
		DetailWave.Position = 0;
	}

	/// <summary>プレイヤー部の大きな波形を裏で作る（別のファイルに切り替わったら前の作業は捨てる）</summary>
	private async void LoadDetailWaveform(SoundFile f)
	{
		if (_detailPath != null && PathUtil.SamePath(_detailPath, f.Path)) return;

		_detailCts?.Cancel();
		var cts = new CancellationTokenSource();
		_detailCts = cts;
		_detailPath = f.Path;
		_detailFile = f;
		DetailWave.Data = null;
		DetailWave.Duration = f.DurationSec;

		var path = f.Path;
		try
		{
			var data = await Task.Run(() => DetailWaveformGenerator.Generate(path, cts.Token));
			if (!cts.IsCancellationRequested) DetailWave.Data = data;
		}
		catch
		{
			// 中止・読めないファイルは波形なし
		}
	}

	private void DetailWave_SeekRequested(object? sender, double seconds)
	{
		if (!_player.HasStream)
		{
			// 止まっているときは、表示中のファイルをその位置から再生する
			if (_detailFile == null) return;
			PlayFile(_detailFile);
			if (!_player.HasStream) return;
		}
		_player.Position = TimeSpan.FromSeconds(seconds);
		ResyncClock();
		UpdatePosition();
	}

	private void PlayButton_Click(object sender, RoutedEventArgs e)
	{
		if (_player.IsPlaying)
		{
			_player.Pause();
			PlayButton.Content = "▶";
		}
		else if (_player.IsPaused)
		{
			_player.Resume();
			ResyncClock();
			PlayButton.Content = "❚❚";
		}
		else if (FileList.SelectedItem is SoundFile f)
		{
			PlayFile(f);
		}
	}

	private void StopButton_Click(object sender, RoutedEventArgs e)
	{
		StopPlayback();
	}

	private void Player_PlaybackEnded(object? sender, Exception? ex)
	{
		ResetPlayerUi();
		if (ex != null) StatusText.Text = $"再生エラー: {ex.Message}";
	}

	// 再生位置の表示は毎フレーム（CompositionTarget.Rendering）更新する。
	// 実際に鳴っている位置（デバイスの再生位置）を基準に、Stopwatch で間を補間して滑らかに動かす。

	private void StartPositionUpdates()
	{
		ResyncClock();
		if (_rendering) return;
		CompositionTarget.Rendering += OnRendering;
		_rendering = true;
	}

	private void StopPositionUpdates()
	{
		if (!_rendering) return;
		CompositionTarget.Rendering -= OnRendering;
		_rendering = false;
	}

	private void ResyncClock()
	{
		_anchorSec = _player.PlaybackPosition.TotalSeconds;
		_clock.Restart();
	}

	private void OnRendering(object? sender, EventArgs e)
	{
		UpdatePosition();
	}

	private void UpdatePosition()
	{
		if (!_player.HasStream) return;
		double total = _player.Duration.TotalSeconds;
		double device = _player.PlaybackPosition.TotalSeconds;
		double pos;

		if (_player.IsPlaying)
		{
			double predicted = _anchorSec + _clock.Elapsed.TotalSeconds;
			double diff = device - predicted;
			if (Math.Abs(diff) > 0.08)
			{
				// 大きくずれたら（シーク直後など）合わせ直す
				ResyncClock();
				pos = device;
			}
			else
			{
				// 小さなずれは少しずつ寄せる（バーが跳ねないように）
				_anchorSec += diff * 0.05;
				pos = predicted;
			}
		}
		else
		{
			pos = device;
		}
		pos = Math.Max(0, Math.Min(pos, total));

		if (!_dragging)
		{
			_updatingSeek = true;
			SeekSlider.Maximum = total > 0 ? total : 1;
			SeekSlider.Value = pos;
			_updatingSeek = false;
		}

		DetailWave.Duration = total;
		DetailWave.Position = pos;

		var text = $"{TimeFormat.Format(pos)} / {TimeFormat.Format(total)}";
		if (TimeText.Text != text) TimeText.Text = text;
	}

	private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
	{
		if (_updatingSeek || _dragging || !_player.HasStream) return;
		_player.Position = TimeSpan.FromSeconds(e.NewValue);
		ResyncClock();
	}

	private void SeekSlider_DragStarted(object sender, DragStartedEventArgs e)
	{
		_dragging = true;
	}

	private void SeekSlider_DragCompleted(object sender, DragCompletedEventArgs e)
	{
		_dragging = false;
		if (!_player.HasStream) return;
		_player.Position = TimeSpan.FromSeconds(SeekSlider.Value);
		ResyncClock();
	}

	private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
	{
		_player.Volume = (float)e.NewValue;
		_settings.Volume = e.NewValue;
	}

	private void AutoPlayCheck_Click(object sender, RoutedEventArgs e)
	{
		_settings.AutoPlay = AutoPlayCheck.IsChecked == true;
	}

	// ───────── キー操作 ─────────

	private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		if (Keyboard.FocusedElement is TextBox) return;

		switch (e.Key)
		{
			case Key.Space:
				if (_player.IsPlaying || _player.IsPaused) StopPlayback();
				else if (FileList.SelectedItem is SoundFile f1) PlayFile(f1);
				e.Handled = true;
				break;
			case Key.Enter:
				if (FileList.IsKeyboardFocusWithin && FileList.SelectedItem is SoundFile f2)
				{
					PlayFile(f2);
					e.Handled = true;
				}
				break;
			case Key.Escape:
				StopPlayback();
				e.Handled = true;
				break;
		}
	}
}
