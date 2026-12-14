namespace LunaLocalLlm;

/// <summary>Build-time feature gate for the shareable BrainBox Core edition.</summary>
internal static class CoreEdition
{
#if BRAINBOX_CORE
    public static readonly bool IsEnabled = true;
#else
    public static readonly bool IsEnabled = false;
#endif
}
