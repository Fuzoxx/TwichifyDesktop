using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TwichifyDesktop.Services;

/// <summary>Barre de titre Windows assortie à l'application.</summary>
public static class TitleBar
{
    private const int UseDarkMode = 20;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    // Fond de la fenêtre (#08090D) au format COLORREF : 0x00BBGGRR.
    private const int Background = 0x000D0908;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Apply(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;

            // Windows 10 : thème sombre seulement. Windows 11 : couleur exacte et nom masqué
            // (texte de la même couleur que le fond ; il reste visible dans la barre des tâches).
            Set(handle, UseDarkMode, 1);
            Set(handle, CaptionColor, Background);
            Set(handle, TextColor, Background);
        };
    }

    // Un attribut non pris en charge renvoie une erreur sans effet : elle est ignorée.
    private static void Set(IntPtr handle, int attribute, int value) =>
        _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
}
