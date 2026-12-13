using System.Windows;
using System.Windows.Threading;
using NAudio.Wave;
using SoundShelf.Models;

namespace SoundShelf.Services;

/// <summary>
/// 一覧に表示された行の波形を裏で作る。
/// 最後に頼まれたもの（＝今見えている行）から順に処理する。
/// </summary>
public static class WaveformService
{
	private const int MaxWorkers = 2;
	private const int MaxQueue = 300;

	private static readonly object _lock = new();
	private static readonly LinkedList<SoundFile> _queue = new();
	private static readonly HashSet<SoundFile> _queued = new();
	private static readonly HashSet<SoundFile> _processing = new();
	private static int _workers;
	private static Dispatcher? _dispatcher;

	/// <summary>新しく作った波形がある（終了時にキャッシュを保存する目印）</summary>
	public static bool Dirty { get; set; }

	public static void Request(SoundFile file)
	{
		if (file.Waveform != null || file.WaveformFailed || file.Error != null) return;
		_dispatcher ??= Application.Current.Dispatcher;

		lock (_lock)
		{
			if (_processing.Contains(file)) return;

			if (_queued.Contains(file))
			{
				// 先頭に移動（今見えているものを優先）
				_queue.Remove(file);
				_queue.AddFirst(file);
				return;
			}

			_queue.AddFirst(file);
			_queued.Add(file);

			// スクロールで通り過ぎた古い依頼は捨てる（また表示されたら頼み直される）
			while (_queue.Count > MaxQueue)
			{
				var last = _queue.Last!.Value;
				_queue.RemoveLast();
				_queued.Remove(last);
			}

			if (_workers < MaxWorkers)
			{
				_workers++;
				Task.Run(Worker);
			}
		}
	}

	private static void Worker()
	{
		while (true)
		{
			SoundFile file;
			lock (_lock)
			{
				if (_queue.Count == 0)
				{
					_workers--;
					return;
				}
				file = _queue.First!.Value;
				_queue.RemoveFirst();
				_queued.Remove(file);
				_processing.Add(file);
			}

			byte[]? data = null;
			try
			{
				data = WaveformGenerator.Generate(file.Path);
			}
			catch
			{
				data = null;
			}

			_dispatcher!.BeginInvoke(() =>
			{
				if (data != null)
				{
					file.Waveform = data;
					Dirty = true;
				}
				else
				{
					file.WaveformFailed = true;
				}
				lock (_lock)
				{
					_processing.Remove(file);
				}
			}, DispatcherPriority.Background);
		}
	}
}

public static class WaveformGenerator
{
	public const int Bins = 200;

	/// <summary>
	/// 区間ごとに [最大振幅(0-255), 色(0-255)] を返す。
	/// 色はゼロ交差の多さから大まかな音の高さを出したもの（0=低い=赤 … 255=高い=青）。
	/// </summary>
	public static byte[] Generate(string path)
	{
		using var reader = Open(path);
		ISampleProvider sp = reader is ISampleProvider s ? s : reader.ToSampleProvider();
		int channels = sp.WaveFormat.Channels;
		int sampleRate = sp.WaveFormat.SampleRate;
		long totalFrames = reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign);

		var peak = new float[Bins];
		var cross = new int[Bins];
		var count = new int[Bins];

		if (totalFrames > 0 && channels > 0)
		{
			var buf = new float[8192 * channels];
			long frame = 0;
			float prev = 0;
			int read;
			while ((read = sp.Read(buf, 0, buf.Length)) > 0)
			{
				for (int i = 0; i + channels <= read; i += channels)
				{
					int b = (int)(frame * Bins / totalFrames);
					if (b >= Bins) b = Bins - 1;

					float mono = 0;
					float pk = 0;
					for (int c = 0; c < channels; c++)
					{
						float v = buf[i + c];
						mono += v;
						float a = v < 0 ? -v : v;
						if (a > pk) pk = a;
					}
					mono /= channels;

					if (pk > peak[b]) peak[b] = pk;
					// 小さなノイズでの交差は数えない
					if ((mono >= 0) != (prev >= 0) && Math.Abs(mono - prev) > 0.004f) cross[b]++;
					prev = mono;
					count[b]++;
					frame++;
				}
			}
		}

		var data = new byte[Bins * 2];
		double logRange = Math.Log(10000.0 / 80.0);
		for (int b = 0; b < Bins; b++)
		{
			data[b * 2] = (byte)Math.Round(Math.Min(1f, peak[b]) * 255);

			double t = 0;
			if (count[b] > 0 && cross[b] > 0)
			{
				// 交差の回数 ≒ 周波数 × 2
				double freq = cross[b] / (double)count[b] * sampleRate / 2;
				t = Math.Clamp(Math.Log(freq / 80.0) / logRange, 0, 1);
			}
			data[b * 2 + 1] = (byte)Math.Round(t * 255);
		}
		return data;
	}

	public static WaveStream Open(string path)
	{
		try
		{
			return new AudioFileReader(path);
		}
		catch
		{
			return new MediaFoundationReader(path);
		}
	}
}
