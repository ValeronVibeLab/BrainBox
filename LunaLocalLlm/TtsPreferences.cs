using System.IO;
using System.Text.Json;

namespace LunaLocalLlm;

public sealed class TtsPreferences
{
    public const string DefaultVoice = "xenia";
    public static readonly string[] KnownVoices = ["xenia", "kseniya", "baya", "aidar", "eugene"];

    public string Voice { get; set; } = DefaultVoice;
    public double Speed { get; set; } = 1.0;
    public string Pitch { get; set; } = "medium";
    public int PauseMilliseconds { get; set; }

    static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaLocalLlm", "tts-settings.json");
    public static TtsPreferences Load()
    {
        try
        {
            var settings=JsonSerializer.Deserialize<TtsPreferences>(File.ReadAllText(PathName))??new();
            settings.Voice=KnownVoices.Contains(settings.Voice,StringComparer.OrdinalIgnoreCase)
                ? settings.Voice.ToLowerInvariant() : DefaultVoice;
            settings.Speed=settings.Speed switch { <=.7=>.6,<=.9=>.8,<=1.12=>1.0,<=1.37=>1.25,_=>1.5 };
            settings.Pitch=settings.Pitch is "low" or "medium" or "high"?settings.Pitch:"medium";
            settings.PauseMilliseconds=Math.Clamp(settings.PauseMilliseconds,0,1000);return settings;
        }
        catch{return new();}
    }
    public void Save()
    {
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";File.WriteAllText(temporary,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));File.Move(temporary,PathName,true);
    }
}
