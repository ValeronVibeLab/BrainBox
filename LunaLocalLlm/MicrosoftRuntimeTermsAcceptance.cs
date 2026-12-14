using System.IO;
using System.Text.Json;

namespace LunaLocalLlm;

/// <summary>Per-user record that the bundled CPython Microsoft terms were presented and accepted.</summary>
public static class MicrosoftRuntimeTermsAcceptance
{
    public const string CurrentTermsVersion = "cpython-3.14.7-ms-distributable-code-v1";
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaLocalLlm", "microsoft-runtime-terms.json");

    public static bool HasAccepted(string path)
    {
        try
        {
            var record = JsonSerializer.Deserialize<AcceptanceRecord>(File.ReadAllText(path));
            return record is { Version: CurrentTermsVersion } && record.AcceptedUtc != default;
        }
        catch { return false; }
    }

    public static bool RecordAcceptance(string path, DateTime? acceptedUtc = null)
    {
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(folder)) return false;
            Directory.CreateDirectory(folder);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new AcceptanceRecord(CurrentTermsVersion, acceptedUtc ?? DateTime.UtcNow)));
            File.Move(temporary, path, true);
            return true;
        }
        catch { return false; }
    }

    public static string ExtractTerms(string license)
    {
        const string heading = "Additional Conditions for this Windows binary build";
        var start = license.IndexOf(heading, StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("The expected CPython Microsoft terms section was not found in LICENSE.txt.");
        var ending = license.IndexOf("These restrictions apply only", start, StringComparison.Ordinal);
        if (ending < 0) throw new InvalidDataException("The end of the CPython Microsoft terms section was not found.");
        var endSentence = license.IndexOf("marked.", ending, StringComparison.Ordinal);
        if (endSentence < 0) throw new InvalidDataException("The CPython Microsoft terms section is incomplete.");
        var nextSection = endSentence + "marked.".Length;
        var terms = license[start..nextSection].Trim();
        if (!terms.Contains("external end users to agree to terms", StringComparison.Ordinal) || !terms.Contains("Redistribution of the Windows binary build", StringComparison.Ordinal))
            throw new InvalidDataException("The CPython Microsoft terms section is incomplete.");
        return terms;
    }

    sealed record AcceptanceRecord(string Version, DateTime AcceptedUtc);
}
