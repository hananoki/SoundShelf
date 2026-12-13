using System.Windows;
using System.Windows.Media;
using SoundShelf.Models;
using SoundShelf.Services;

namespace SoundShelf.Controls;

/// <summary>
/// 一覧の波形セル。ビットマップは持たず、毎回 Data から直接描く（メモリを食わない）。
/// Source に SoundFile が入ったとき、波形が未作成なら作成を依頼する。
/// </summary>
public class WaveformView : FrameworkElement
{
	// 型を byte[] にすると、XAML のテンプレート内でバインドしたときにコンパイルエラー（MC4102）になるので object にしている
	public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
		nameof(Data), typeof(object), typeof(WaveformView),
		new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
		nameof(Source), typeof(SoundFile), typeof(WaveformView),
		new PropertyMetadata(null, OnSourceChanged));

	public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
		nameof(Background), typeof(Brush), typeof(WaveformView),
		new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
		nameof(LineBrush), typeof(Brush), typeof(WaveformView),
		new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

	public object? Data
	{
		get => GetValue(DataProperty);
		set => SetValue(DataProperty, value);
	}

	public SoundFile? Source
	{
		get => (SoundFile?)GetValue(SourceProperty);
		set => SetValue(SourceProperty, value);
	}

	public Brush? Background
	{
		get => (Brush?)GetValue(BackgroundProperty);
		set => SetValue(BackgroundProperty, value);
	}

	public Brush? LineBrush
	{
		get => (Brush?)GetValue(LineBrushProperty);
		set => SetValue(LineBrushProperty, value);
	}

	private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (e.NewValue is SoundFile f) WaveformService.Request(f);
	}

	// 赤(低) → 黄 → 緑 → 水色 → 青(高) の 64 色
	private static readonly Brush[] Palette = CreatePalette();

	private static Brush[] CreatePalette()
	{
		var list = new Brush[64];
		for (int i = 0; i < list.Length; i++)
		{
			double hue = i / 63.0 * 240.0;
			var b = new SolidColorBrush(FromHue(hue));
			b.Freeze();
			list[i] = b;
		}
		return list;
	}

	private static Color FromHue(double hue)
	{
		double h = hue / 60.0;
		double x = 1 - Math.Abs(h % 2 - 1);
		double r, g, b;
		if (h < 1) { r = 1; g = x; b = 0; }
		else if (h < 2) { r = x; g = 1; b = 0; }
		else if (h < 3) { r = 0; g = 1; b = x; }
		else { r = 0; g = x; b = 1; }
		return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		// 列幅いっぱいに広がる前提だが、広げてもらえない場合も 190px は確保する
		double w = double.IsInfinity(availableSize.Width) ? 190 : Math.Min(190, availableSize.Width);
		double h = double.IsInfinity(availableSize.Height) ? 18 : Math.Min(18, availableSize.Height);
		return new Size(w, h);
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth;
		double h = ActualHeight;
		if (w <= 0 || h <= 0) return;

		dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));

		double mid = Math.Floor(h / 2);
		if (LineBrush != null) dc.DrawRectangle(LineBrush, null, new Rect(0, mid, w, 1));

		if (Data is not byte[] data || data.Length < 2) return;

		int bins = data.Length / 2;
		double bw = w / bins;
		double maxAmp = h / 2 - 1;

		for (int i = 0; i < bins; i++)
		{
			byte p = data[i * 2];
			if (p == 0) continue;

			double amp = Math.Max(0.5, p / 255.0 * maxAmp);
			double x0 = Math.Floor(i * bw);
			double x1 = Math.Floor((i + 1) * bw);
			if (x1 <= x0) x1 = x0 + 1;

			dc.DrawRectangle(Palette[data[i * 2 + 1] >> 2], null, new Rect(x0, mid + 0.5 - amp, x1 - x0, amp * 2));
		}
	}
}
