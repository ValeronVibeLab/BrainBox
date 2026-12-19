using System.IO;

namespace LunaLocalLlm;

static class AppDiagnostics
{
    static readonly object Gate = new();
    static readonly string PathName = Path.Combine(Path.GetTempPath(), "brainbox-app.log");

    public static void Log(string message)
    {
        lock (Gate)
        {
            try { File.AppendAllText(PathName, $"{DateTime.Now:O} {message}{Environment.NewLine}"); }
            catch { }
        }
    }
}
