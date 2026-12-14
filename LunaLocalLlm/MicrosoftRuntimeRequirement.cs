using System.IO;
using System.Diagnostics;

namespace LunaLocalLlm;

public static class MicrosoftRuntimeRequirement
{
    public static readonly Version MinimumMsvcRuntimeVersion = new(14, 40, 33810, 0);
    public const string OfficialDownloadUrl = "https://aka.ms/vc14/vc_redist.x64.exe";

    public static bool IsCompatibleSystemRuntime(string systemDirectory)
    {
        try
        {
            var path = Path.Combine(systemDirectory, "msvcp140.dll");
            if (!File.Exists(path)) return false;
            var version = Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out var parsed) ? parsed : null;
            return IsCompatibleVersion(version);
        }
        catch { return false; }
    }

    public static bool IsCompatibleVersion(Version? version) => version is not null && version >= MinimumMsvcRuntimeVersion;

    public static bool IsCompatibleInstalledRuntime() => OperatingSystem.IsWindows() && IsCompatibleSystemRuntime(Environment.SystemDirectory);
}
