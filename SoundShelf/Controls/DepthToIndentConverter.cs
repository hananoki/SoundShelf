using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SoundShelf.Controls;

/// <summary>ツリーの深さ（0, 1, 2…）を左のインデント（Thickness）に変える</summary>
public class DepthToIndentConverter : IValueConverter
{
	/// <summary>1 段あたりの幅（標準の TreeView と同じ 19）</summary>
	public double IndentSize { get; set; } = 19;

	public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
	{
		int depth = value is int d ? d : 0;
		return new Thickness(depth * IndentSize, 0, 0, 0);
	}

	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
	{
		throw new NotSupportedException();
	}
}
