using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SoundShelf.Services;

namespace SoundShelf;

/// <summary>
/// スキャンの進捗ダイアログ。渡されたタスクが終わったら自動で閉じる。
/// 中止ボタン・Esc・Alt+F4 はすべて「中止の要求」として扱う。
/// </summary>
public partial class ScanProgressWindow : Window
{
	private readonly Task _task;
	private readonly CancellationTokenSource _cts;
	private bool _completed;

	public ScanProgressWindow(Task task, CancellationTokenSource cts)
	{
		_task = task;
		_cts = cts;
		InitializeComponent();
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		if (WindowEffects.TryRoundCorners(this))
		{
			RootBorder.BorderThickness = new Thickness(0);
			if (TryFindResource("Border.Control") is SolidColorBrush b) WindowEffects.SetBorderColor(this, b.Color);
		}
	}

	private async void Window_Loaded(object sender, RoutedEventArgs e)
	{
		try
		{
			await _task;
		}
		catch
		{
			// 結果や例外は呼び出し側で扱う
		}
		_completed = true;
		Close();
	}

	private void Window_Closing(object? sender, CancelEventArgs e)
	{
		if (_completed) return;
		e.Cancel = true;
		RequestCancel();
	}

	private void CancelButton_Click(object sender, RoutedEventArgs e)
	{
		RequestCancel();
	}

	private void RequestCancel()
	{
		if (_cts.IsCancellationRequested) return;
		_cts.Cancel();
		CancelButton.IsEnabled = false;
		MessageText.Text = "中止しています…";
	}

	public void Report(ScanProgress p)
	{
		if (!_cts.IsCancellationRequested) MessageText.Text = p.Message;

		if (p.Total <= 0)
		{
			Progress.IsIndeterminate = true;
			CountText.Text = $"{p.Done:N0} 件見つかりました";
		}
		else
		{
			Progress.IsIndeterminate = false;
			Progress.Maximum = p.Total;
			Progress.Value = p.Done;
			CountText.Text = $"{p.Done:N0} / {p.Total:N0}";
		}
	}
}
