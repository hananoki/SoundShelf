using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SoundShelf.Services;

namespace SoundShelf.Controls;

/// <summary>
/// プレイヤー部の大きな波形（チャンネルごと）。
/// 波形の形は大きさかデータが変わったときだけ作り直し、毎フレームは「再生済みの塗り」と「再生位置の線」だけ描く。
/// クリック・ドラッグで SeekRequested（秒）を出す。
/// </summary>
public class DetailWaveformView : FrameworkElement
{
	public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
		nameof(Data), typeof(object), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
		nameof(Position), typeof(double), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
		nameof(Duration), typeof(double), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
		nameof(Background), typeof(Brush), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty WaveBrushProperty = DependencyProperty.Register(
		nameof(WaveBrush), typeof(Brush), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty PlayedBrushProperty = DependencyProperty.Register(
		nameof(PlayedBrush), typeof(Brush), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
		nameof(LineBrush), typeof(Brush), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

	public static readonly DependencyProperty PlayheadBrushProperty = DependencyProperty.Register(
		nameof(PlayheadBrush), typeof(Brush), typeof(DetailWaveformView),
		new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

	public object? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
	public double Position { get => (double)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
	public double Duration { get => (double)GetValue(DurationProperty); set => SetValue(DurationProperty, value); }
	public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
	public Brush? WaveBrush { get => (Brush?)GetValue(WaveBrushProperty); set => SetValue(WaveBrushProperty, value); }
	public Brush? PlayedBrush { get => (Brush?)GetValue(PlayedBrushProperty); set => SetValue(PlayedBrushProperty, value); }
	public Brush? LineBrush { get => (Brush?)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
	public Brush? PlayheadBrush { get => (Brush?)GetValue(PlayheadBrushProperty); set => SetValue(PlayheadBrushProperty, value); }

	/// <summary>クリック・ドラッグした位置（秒）</summary>
	public event EventHandler<double>? SeekRequested;

	private Geometry? _waveGeometry;
	private Geometry? _lineGeometry;
	private object? _cachedData;
	private Size _cachedSize;

	public DetailWaveformView()
	{
		Cursor = Cursors.IBeam;
	}

	protected override void OnRender(DrawingContext dc)
	{
		double w = ActualWidth;
		double h = ActualHeight;
		if (w <= 0 || h <= 0) return;

		dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));

		var data = Data as DetailWaveform;
		EnsureGeometry(data, new Size(w, h));

		if (_lineGeometry != null && LineBrush != null) dc.DrawGeometry(LineBrush, null, _lineGeometry);
		if (_waveGeometry == null) return;

		double playX = Duration > 0 ? Math.Clamp(Position / Duration, 0, 1) * w : 0;
		playX = Math.Round(playX);

		// 未再生部分
		dc.PushClip(new RectangleGeometry(new Rect(playX, 0, w - playX, h)));
		dc.DrawGeometry(WaveBrush, null, _waveGeometry);
		dc.Pop();

		// 再生済み部分
		if (playX > 0)
		{
			dc.PushClip(new RectangleGeometry(new Rect(0, 0, playX, h)));
			dc.DrawGeometry(PlayedBrush, null, _waveGeometry);
			dc.Pop();
		}

		// 再生位置
		if (Duration > 0) dc.DrawRectangle(PlayheadBrush, null, new Rect(Math.Min(playX, w - 1), 0, 1, h));
	}

	private void EnsureGeometry(DetailWaveform? data, Size size)
	{
		if (ReferenceEquals(data, _cachedData) && size == _cachedSize) return;
		_cachedData = data;
		_cachedSize = size;
		_waveGeometry = null;
		_lineGeometry = null;
		if (data == null || data.Channels <= 0 || data.Bins <= 0) return;

		int width = (int)Math.Floor(size.Width);
		double laneH = size.Height / data.Channels;

		var wave = new StreamGeometry();
		var lines = new StreamGeometry();
		using (var ctx = wave.Open())
		using (var lctx = lines.Open())
		{
			for (int c = 0; c < data.Channels; c++)
			{
				double mid = Math.Floor(laneH * c + laneH / 2);
				double amp = laneH / 2 * 0.92;
				AddRect(lctx, 0, mid, size.Width, 1);

				var min = data.Min[c];
				var max = data.Max[c];
				for (int x = 0; x < width; x++)
				{
					int b0 = (int)((long)x * data.Bins / width);
					int b1 = (int)((long)(x + 1) * data.Bins / width);
					if (b1 <= b0) b1 = b0 + 1;
					if (b1 > data.Bins) b1 = data.Bins;

					float lo = float.MaxValue, hi = float.MinValue;
					for (int b = b0; b < b1; b++)
					{
						if (min[b] < lo) lo = min[b];
						if (max[b] > hi) hi = max[b];
					}
					if (hi < lo) continue;

					double y0 = mid + 0.5 - Math.Clamp(hi, -1f, 1f) * amp;
					double y1 = mid + 0.5 - Math.Clamp(lo, -1f, 1f) * amp;
					if (y1 - y0 < 1) y1 = y0 + 1;
					AddRect(ctx, x, y0, 1, y1 - y0);
				}
			}
		}
		wave.Freeze();
		lines.Freeze();
		_waveGeometry = wave;
		_lineGeometry = lines;
	}

	private static void AddRect(StreamGeometryContext ctx, double x, double y, double w, double h)
	{
		ctx.BeginFigure(new Point(x, y), true, true);
		ctx.LineTo(new Point(x + w, y), false, false);
		ctx.LineTo(new Point(x + w, y + h), false, false);
		ctx.LineTo(new Point(x, y + h), false, false);
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonDown(e);
		CaptureMouse();
		RaiseSeek(e.GetPosition(this).X);
		e.Handled = true;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (IsMouseCaptured) RaiseSeek(e.GetPosition(this).X);
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		base.OnMouseLeftButtonUp(e);
		if (IsMouseCaptured) ReleaseMouseCapture();
	}

	private void RaiseSeek(double x)
	{
		if (ActualWidth <= 0) return;
		double ratio = Math.Clamp(x / ActualWidth, 0, 1);
		SeekRequested?.Invoke(this, ratio * Duration);
	}
}
