using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SoundShelf.Services;

public sealed class AudioPlayer : IDisposable
{
	private WaveOutEvent? _output;
	private WaveStream? _reader;
	private SampleChannel? _channel;
	private float _volume = 0.8f;
	private TimeSpan _seekBase;
	private long _deviceBytesAtSeek;

	/// <summary>最後まで再生した／エラーで止まったとき（UIスレッドで呼ばれる）</summary>
	public event EventHandler<Exception?>? PlaybackEnded;

	public bool HasStream => _reader != null;
	public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;
	public bool IsPaused => _output?.PlaybackState == PlaybackState.Paused;
	public TimeSpan Duration => _reader?.TotalTime ?? TimeSpan.Zero;

	public TimeSpan Position
	{
		get => _reader?.CurrentTime ?? TimeSpan.Zero;
		set
		{
			if (_reader == null) return;
			var total = _reader.TotalTime;
			if (value < TimeSpan.Zero) value = TimeSpan.Zero;
			if (value > total) value = total;
			_reader.CurrentTime = value;
			_seekBase = value;
			_deviceBytesAtSeek = _output?.GetPosition() ?? 0;
		}
	}

	/// <summary>
	/// 実際にスピーカーから出ている位置。
	/// Position（読み込み位置）はバッファの分だけ先行し、しかも塊で進むので表示には使わない。
	/// </summary>
	public TimeSpan PlaybackPosition
	{
		get
		{
			if (_output == null || _channel == null || _reader == null) return TimeSpan.Zero;
			long played = _output.GetPosition() - _deviceBytesAtSeek;
			double sec = played / (double)_channel.WaveFormat.AverageBytesPerSecond;
			var pos = _seekBase + TimeSpan.FromSeconds(Math.Max(0, sec));
			var total = _reader.TotalTime;
			return pos > total ? total : pos;
		}
	}

	public float Volume
	{
		get => _volume;
		set
		{
			_volume = Math.Clamp(value, 0f, 1f);
			if (_channel != null) _channel.Volume = _volume;
		}
	}

	public void Play(string path)
	{
		Stop();
		try
		{
			// WAV / MP3 / AIFF は NAudio のデコーダ
			Start(new AudioFileReader(path));
		}
		catch
		{
			// それで無理な形式（FLAC, M4A, 特殊な WAV など）は Windows 標準のデコーダ
			Stop();
			Start(new MediaFoundationReader(path));
		}
	}

	private void Start(WaveStream reader)
	{
		WaveOutEvent? output = null;
		try
		{
			var channel = new SampleChannel(reader, true) { Volume = _volume };
			output = new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 3 };
			output.Init(channel);
			output.PlaybackStopped += Output_PlaybackStopped;
			_reader = reader;
			_channel = channel;
			_output = output;
			_seekBase = TimeSpan.Zero;
			_deviceBytesAtSeek = 0;
			output.Play();
		}
		catch
		{
			output?.Dispose();
			reader.Dispose();
			_reader = null;
			_channel = null;
			_output = null;
			throw;
		}
	}

	public void Pause() => _output?.Pause();

	public void Resume() => _output?.Play();

	public void Stop()
	{
		var output = _output;
		_output = null;
		if (output != null)
		{
			output.PlaybackStopped -= Output_PlaybackStopped;
			output.Stop();
			output.Dispose();
		}
		_reader?.Dispose();
		_reader = null;
		_channel = null;
	}

	private void Output_PlaybackStopped(object? sender, StoppedEventArgs e)
	{
		if (!ReferenceEquals(sender, _output)) return;
		Stop();
		PlaybackEnded?.Invoke(this, e.Exception);
	}

	public void Dispose() => Stop();
}
