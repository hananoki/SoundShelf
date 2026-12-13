using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SoundShelf.Services;

/// <summary>
/// Windows 11 の角丸と枠線の色を DWM に頼む。
/// Windows 10 では角丸の指定が失敗する（false を返す）ので、呼び出し側は自前の枠線を残す。
/// </summary>
public static class WindowEffects
{
	private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
	private const int DWMWA_BORDER_COLOR = 34;
	private const int DWMWCP_ROUND = 2;

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

	/// <summary>角を丸くする。成功したら true（Windows 11）</summary>
	public static bool TryRoundCorners(Window window)
	{
		var hwnd = new WindowInteropHelper(window).Handle;
		if (hwnd == IntPtr.Zero) return false;
		int value = DWMWCP_ROUND;
		try
		{
			return DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int)) == 0;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>DWM が描く枠線の色を変える（Windows 11 のみ有効）</summary>
	public static void SetBorderColor(Window window, Color color)
	{
		var hwnd = new WindowInteropHelper(window).Handle;
		if (hwnd == IntPtr.Zero) return;
		int value = color.R | (color.G << 8) | (color.B << 16);
		try
		{
			DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref value, sizeof(int));
		}
		catch
		{
		}
	}
}
