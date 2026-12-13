using NAudio.Wave;

namespace SoundShelf.Services;

/// <summary>プレイヤー部の大きな波形のデータ（チャンネルごとの最小・最大）</summary>
public sealed class DetailWaveform
{
	public DetailWaveform(int channels, int bins)
	{
		Channels = channels;
		Bins = bins;
		Min = new float[channels][];
		Max = new float[channels][];
		for (int c = 0; c < channels; c++)
		{
			Min[c] = new float[bins];
			Max[c] = new float[bins];
		}
	}

	public int Channels { get; }
	public int Bins { get; }
	public float[][] Min { get; }
	public float[][] Max { get; }
}

public static class DetailWaveformGenerator
{
	/// <summary>横 4000 区間。画面幅より多めに取って、描くときに間引く</summary>
	public const int Bins = 4000;

	public static DetailWaveform Generate(string path, CancellationToken ct)
	{
		using var reader = WaveformGenerator.Open(path);
		ISampleProvider sp = reader is ISampleProvider s ? s : reader.ToSampleProvider();
		int channels = Math.Max(1, sp.WaveFormat.Channels);
		long totalFrames = reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign);

		var result = new DetailWaveform(channels, Bins);
		var has = new bool[Bins];
		for (int c = 0; c < channels; c++)
		{
			Array.Fill(result.Min[c], float.MaxValue);
			Array.Fill(result.Max[c], float.MinValue);
		}

		if (totalFrames > 0)
		{
			var buf = new float[8192 * channels];
			long frame = 0;
			int read;
			while ((read = sp.Read(buf, 0, buf.Length)) > 0)
			{
				ct.ThrowIfCancellationRequested();
				for (int i = 0; i + channels <= read; i += channels)
				{
					int b = (int)(frame * Bins / totalFrames);
					if (b >= Bins) b = Bins - 1;
					for (int c = 0; c < channels; c++)
					{
						float v = buf[i + c];
						if (v < result.Min[c][b]) result.Min[c][b] = v;
						if (v > result.Max[c][b]) result.Max[c][b] = v;
					}
					has[b] = true;
					frame++;
				}
			}
		}

		// サンプルが入らなかった区間（ごく短い音のとき）は直前の値で埋める
		for (int c = 0; c < channels; c++)
		{
			float lo = 0, hi = 0;
			for (int b = 0; b < Bins; b++)
			{
				if (has[b])
				{
					lo = result.Min[c][b];
					hi = result.Max[c][b];
				}
				else
				{
					result.Min[c][b] = lo;
					result.Max[c][b] = hi;
				}
			}
		}
		return result;
	}
}
