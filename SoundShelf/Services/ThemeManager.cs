using System.Windows;

namespace SoundShelf.Services;

public static class ThemeManager
{
	public static bool IsDark { get; private set; }

	public static void Apply(bool dark)
	{
		IsDark = dark;
		var uri = new Uri(dark ? "/SoundShelf;component/Themes/Dark.xaml" : "/SoundShelf;component/Themes/Light.xaml", UriKind.Relative);
		var dicts = Application.Current.Resources.MergedDictionaries;
		var dict = new ResourceDictionary { Source = uri };
		if (dicts.Count > 0) dicts[0] = dict;
		else dicts.Add(dict);
	}
}
