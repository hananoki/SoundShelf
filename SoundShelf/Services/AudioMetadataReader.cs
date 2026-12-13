using System.IO;
using System.Text;
using NAudio.Wave;
using SoundShelf.Models;

namespace SoundShelf.Services;

public static class AudioMetadataReader
{
	public static SoundFile Read(FileInfo fi)
	{
		var sf = new SoundFile
		{
			Path = fi.FullName,
			Size = fi.Length,
			LastWriteUtc = fi.LastWriteTimeUtc,
		};

		try
		{
			var ext = fi.Extension.ToLowerInvariant();

			// WAV はヘッダーだけ自前で読む（速い）。読めない形式のときだけ NAudio に任せる
			if (ext == ".wav" && WavHeaderReader.TryRead(fi.FullName, out var w))
			{
				sf.SampleRate = w.SampleRate;
				sf.Channels = w.Channels;
				sf.Bits = w.Bits;
				sf.DurationSec = w.DurationSec;
				return sf;
			}

			using WaveStream r = ext switch
			{
				".mp3" => new Mp3FileReader(fi.FullName),
				".aif" or ".aiff" => new AiffFileReader(fi.FullName),
				".wav" => new WaveFileReader(fi.FullName),
				_ => new MediaFoundationReader(fi.FullName),
			};
			sf.DurationSec = r.TotalTime.TotalSeconds;
			sf.SampleRate = r.WaveFormat.SampleRate;
			sf.Channels = r.WaveFormat.Channels;
			// MP3 などはデコード後の値になるのでビット数は出さない
			sf.Bits = ext is ".wav" or ".aif" or ".aiff" ? r.WaveFormat.BitsPerSample : 0;
		}
		catch (Exception ex)
		{
			sf.Error = ex.Message;
		}
		return sf;
	}
}

public readonly record struct WavInfo(int SampleRate, int Channels, int Bits, double DurationSec);

public static class WavHeaderReader
{
	public static bool TryRead(string path, out WavInfo info)
	{
		info = default;
		using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
		using var br = new BinaryReader(fs);
		long len = fs.Length;
		if (len < 12) return false;

		if (ReadId(br) != "RIFF") return false;
		br.ReadUInt32();
		if (ReadId(br) != "WAVE") return false;

		bool hasFmt = false;
		int sampleRate = 0, channels = 0, bits = 0;
		uint byteRate = 0;
		long dataSize = -1;

		while (fs.Position + 8 <= len)
		{
			string id = ReadId(br);
			long size = br.ReadUInt32();
			long start = fs.Position;

			if (id == "fmt ")
			{
				if (size < 16) return false;
				br.ReadUInt16();
				channels = br.ReadUInt16();
				sampleRate = (int)br.ReadUInt32();
				byteRate = br.ReadUInt32();
				br.ReadUInt16();
				bits = br.ReadUInt16();
				hasFmt = true;
			}
			else if (id == "data")
			{
				dataSize = Math.Min(size, len - start);
			}

			if (hasFmt && dataSize >= 0) break;

			long next = start + size + (size & 1);
			if (next <= start || next > len) break;
			fs.Position = next;
		}

		if (!hasFmt || dataSize < 0 || byteRate == 0) return false;
		info = new WavInfo(sampleRate, channels, bits, (double)dataSize / byteRate);
		return true;
	}

	private static string ReadId(BinaryReader br) => Encoding.ASCII.GetString(br.ReadBytes(4));
}
