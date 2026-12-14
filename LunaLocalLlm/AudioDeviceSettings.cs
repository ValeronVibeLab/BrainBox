using System.IO;
using System.Text.Json;
using NAudio.CoreAudioApi;

namespace LunaLocalLlm;

public sealed record AudioDeviceOption(string? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed class AudioDeviceSettings
{
    public string? CaptureDeviceId { get; set; }
    public string? RenderDeviceId { get; set; }

    static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaLocalLlm", "audio-settings.json");

    public static AudioDeviceSettings Load()
    {
        try { return JsonSerializer.Deserialize<AudioDeviceSettings>(File.ReadAllText(SettingsPath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

public static class AudioDevices
{
    public static IReadOnlyList<AudioDeviceOption> Enumerate(DataFlow flow)
    {
        var result = new List<AudioDeviceOption> { new(null, AppText.Pick("По умолчанию (Windows)", "Default (Windows)")) };
        using var enumerator = new MMDeviceEnumerator();
        var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
        foreach (var device in devices) { result.Add(new(device.ID, device.FriendlyName)); device.Dispose(); }
        return result;
    }

    public static MMDevice Resolve(DataFlow flow, string? id, out bool usedFallback)
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!string.IsNullOrWhiteSpace(id))
        {
            try
            {
                var selected = enumerator.GetDevice(id);
                if (selected.State == DeviceState.Active && selected.DataFlow == flow) { usedFallback = false; return selected; }
                selected.Dispose();
            }
            catch { }
        }
        usedFallback = !string.IsNullOrWhiteSpace(id);
        return enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
    }
}
