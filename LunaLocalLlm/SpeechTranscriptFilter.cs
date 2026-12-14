using System.Text.RegularExpressions;

namespace LunaLocalLlm;

public static class SpeechTranscriptFilter
{
    static readonly Regex Timestamp = new(@"^\s*\[[0-9:.]+\s*-->\s*[0-9:.]+\]\s*",RegexOptions.Compiled);
    static readonly Regex NonSpeech = new(@"[\[\(]\s*(?:музыка|шум|тишина|аплодисменты|смех|вздох|кашель|music|noise|silence|applause|laughter|sigh|cough)\s*[\]\)]",RegexOptions.Compiled|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    public static string Normalize(IEnumerable<string> lines)
    {
        var cleaned=lines.Select(line=>Timestamp.Replace(line,string.Empty).Trim())
            .Where(line=>line.Length>0&&!line.StartsWith("whisper_",StringComparison.OrdinalIgnoreCase))
            .Select(line=>NonSpeech.Replace(line," "));
        var text=Regex.Replace(string.Join(" ",cleaned),@"\s+"," ").Trim();
        return text.Any(char.IsLetterOrDigit)?text:string.Empty;
    }
}
