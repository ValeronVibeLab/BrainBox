using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LunaLocalLlm;

public static class BrainBoxData
{
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory,"portable-profile.enabled"));
    public static string LocalRoot => IsPortable?Path.Combine(AppContext.BaseDirectory,"Profile"):Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string InstanceSuffix => IsPortable?".Portable."+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant())))[..12]:"";
}
