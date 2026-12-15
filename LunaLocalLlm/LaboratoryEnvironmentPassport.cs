using System.Diagnostics;
using System.IO;

namespace LunaLocalLlm;

// A small, verified snapshot for each task. No scan is repeated on every tool call.
public sealed record LaboratoryEnvironmentPassport(string Text,string Diagnostic)
{
    static readonly (string Name,string[] Arguments)[] Probes =
    [
        ("python",["--version"]),("py",["--version"]),("uv",["--version"]),
        ("node",["--version"]),("npm",["--version"]),("dotnet",["--version"]),
        ("git",["--version"]),("curl",["--version"]),("tar",["--version"]),
        ("winget",["--version"]),("cmd",["/d","/c","ver"]),
        ("powershell",["-NoProfile","-Command","$PSVersionTable.PSVersion.ToString()"])
    ];

    public static async Task<LaboratoryEnvironmentPassport> CreateAsync(CancellationToken token)
    {
        var checks=await Task.WhenAll(Probes.Select(probe=>ProbeAsync(probe.Name,probe.Arguments,token)));
        var extra=checks.FirstOrDefault(x=>x.StartsWith("uv: ",StringComparison.Ordinal));
        var pythonVersions=extra is not null&&!extra.Contains("unavailable",StringComparison.OrdinalIgnoreCase)
            ?await ProbeAsync("uv",["python","list","--only-installed"],token,1800):null;
        var text="Паспорт окружения (проверено при начале задания; после установки повтори проверку нужной программы):\n"+string.Join("\n",checks);
        if(pythonVersions!=null)text+="\nУстановленные Python через uv: "+pythonVersions;
        return new(text,string.Join("; ",checks.Select(x=>x.Length>100?x[..100]:x)));
    }

    static async Task<string> ProbeAsync(string name,string[] arguments,CancellationToken token,int outputLimit=180)
    {
        try
        {
            var parts=new[]{Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.Machine),Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.User),Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.Process)};
            var path=string.Join(';',parts.Where(x=>!string.IsNullOrWhiteSpace(x)));
            var extensions=name is "npm" or "winget" or "uv"?new[]{".cmd",".exe"}:new[]{".exe",".cmd"};
            var selectedPath=path.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                .SelectMany(directory=>extensions.Select(extension=>Path.Combine(directory,name+extension)))
                .FirstOrDefault(File.Exists);
            var executable=selectedPath??name;
            var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var argument in arguments)start.ArgumentList.Add(argument);
            start.Environment["PATH"]=path;
            using var process=new Process{StartInfo=start};
            if(!process.Start())return $"{name}: unavailable (not started)";
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            var output=process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error=process.StandardError.ReadToEndAsync(timeout.Token);
            try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){if(!process.HasExited)process.Kill(true);token.ThrowIfCancellationRequested();return $"{name}: unavailable (probe timed out)";}
            var value=((await output)+" "+(await error)).Replace('\r',' ').Replace('\n',' ').Trim();
            if(value.Length>outputLimit)value=value[..outputLimit]+"…";
            var pathLabel=selectedPath is null?"path unresolved":$"path={selectedPath}";
            return process.ExitCode==0?$"{name}: {value} ({pathLabel})":$"{name}: unavailable (exit {process.ExitCode}: {value}; {pathLabel})";
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception error){return $"{name}: unavailable ({error.GetType().Name})";}
    }
}
