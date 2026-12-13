using System.ComponentModel;
using System.Text.Json.Serialization;
using SoundShelf.Services;

namespace SoundShelf.Models;

public class SoundFile : INotifyPropertyChanged
{
	private byte[]? _waveform;

	public event PropertyChangedEventHandler? PropertyChanged;

	public string Path { get; set; } = "";
	public long Size { get; set; }
	public DateTime LastWriteUtc { get; set; }
	public double DurationSec { get; set; }
	public int SampleRate { get; set; }
	public int Channels { get; set; }
	public int Bits { get; set; }
	public string? Error { get; set; }

	/// <summary>波形の縮小データ。[振幅, 色] × 本数。null は未作成（表示されたときに裏で作る）</summary>
	public byte[]? Waveform
	{
		get => _waveform;
		set
		{
			_waveform = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Waveform)));
		}
	}

	/// <summary>波形を作れなかった（何度も試さないための印。保存はしない）</summary>
	[JsonIgnore]
	public bool WaveformFailed { get; set; }

	[JsonIgnore]
	public string FileName => System.IO.Path.GetFileName(Path);

	[JsonIgnore]
	public string FolderName => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path) ?? "");

	[JsonIgnore]
	public string TypeText => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();

	[JsonIgnore]
	public string DurationText => Error != null ? "" : TimeFormat.Format(DurationSec);

	[JsonIgnore]
	public string SampleRateText => SampleRate > 0 ? $"{SampleRate / 1000.0:0.###} kHz" : "";

	[JsonIgnore]
	public string BitsText => Bits > 0 ? $"{Bits} bit" : "";

	[JsonIgnore]
	public string ChannelsText => Channels switch
	{
		0 => "",
		1 => "Mono",
		2 => "Stereo",
		_ => $"{Channels}ch",
	};

	[JsonIgnore]
	public string SizeText
	{
		get
		{
			if (Size >= 1024L * 1024 * 1024) return $"{Size / 1024.0 / 1024 / 1024:0.00} GB";
			if (Size >= 1024L * 1024) return $"{Size / 1024.0 / 1024:0.0} MB";
			return $"{Size / 1024.0:0} KB";
		}
	}

	[JsonIgnore]
	public string NoteText => Error ?? "";
}
