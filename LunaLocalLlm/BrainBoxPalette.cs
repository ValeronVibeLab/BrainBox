using System.Windows;
using Brush = System.Windows.Media.Brush;

namespace LunaLocalLlm;

internal static class BrainBoxPalette
{
    internal static Brush Get(string key) =>
        (Brush)(System.Windows.Application.Current?.FindResource(key)
            ?? throw new InvalidOperationException("BrainBox application resources are unavailable."));
}


