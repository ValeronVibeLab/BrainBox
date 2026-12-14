namespace LunaLocalLlm;

public sealed class ResponseProcessingPreferences
{
    public bool RemoveMarkdown { get; set; } = true;
    public bool RemoveEmoji { get; set; } = true;
    public bool CleanTextForSpeech { get; set; } = true;
}
