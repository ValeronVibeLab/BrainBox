namespace LunaLocalLlm;

using System.IO;

static class AudioDiagnostics
{
    static readonly object Gate = new();
    static readonly string PathName = Path.Combine(Path.GetTempPath(), "luna-audio.log");

    public static void Log(string message)
    {
        lock (Gate)
        {
            try { File.AppendAllText(PathName, $"{DateTime.Now:O} {message}{Environment.NewLine}"); }
            catch { }
        }
    }
}
