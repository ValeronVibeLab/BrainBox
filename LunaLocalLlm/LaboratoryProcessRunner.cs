using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace LunaLocalLlm;

public sealed record LaboratoryExecutionRequest(string Executable,IReadOnlyList<string> Arguments,string WorkingDirectory,int TimeoutSeconds)
{
    public string DisplayCommand=>Arguments.Count==0?Executable:$"{Executable} {string.Join(' ',Arguments.Select(Quote))}";
    static string Quote(string value)=>value.Any(char.IsWhiteSpace)?$"\"{value.Replace("\"","\\\"")}\"":value;
}

public sealed class LaboratoryProcessRunner
{
    const int MaxOutputCharacters=64_000;
    static readonly HashSet<string> TrustedCommands=new(StringComparer.OrdinalIgnoreCase){"python","python.exe","python3","python3.exe","py","py.exe","dotnet","dotnet.exe","node","node.exe"};
    readonly string rootPath;
    public LaboratoryProcessRunner(string rootPath)=>this.rootPath=Path.GetFullPath(rootPath);

    public async Task<LaboratoryToolResult> RunAsync(JsonElement arguments,Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? approval,CancellationToken cancellationToken,bool fullAccess=false)
    {
        var executable=Required(arguments,"executable").Trim();var commandArguments=ReadArguments(arguments);var workingDirectory=ResolveWorkingDirectory(Optional(arguments,"working_directory")??".");var timeoutSeconds=Math.Clamp(OptionalInt(arguments,"timeout_seconds")??20,1,60);var resolvedExecutable=ResolveExecutable(executable);
        var request=new LaboratoryExecutionRequest(executable,commandArguments,Path.GetRelativePath(rootPath,workingDirectory),timeoutSeconds);
        if(!fullAccess&&(approval==null||!await approval(request,cancellationToken).ConfigureAwait(false)))return new("EXECUTION_DENIED: пользователь не разрешил запуск процесса.",request.DisplayCommand,IsError:true,Status:"Denied");
        var startInfo=new ProcessStartInfo{FileName=resolvedExecutable,WorkingDirectory=workingDirectory,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};foreach(var argument in commandArguments)startInfo.ArgumentList.Add(argument);
        using var process=new Process{StartInfo=startInfo,EnableRaisingEvents=true};var stdout=new BoundedTextBuffer(MaxOutputCharacters);var stderr=new BoundedTextBuffer(MaxOutputCharacters);process.OutputDataReceived+=(_,e)=>stdout.AppendLine(e.Data);process.ErrorDataReceived+=(_,e)=>stderr.AppendLine(e.Data);var clock=Stopwatch.StartNew();
        try
        {
            if(!process.Start())return new("ERROR: process did not start",request.DisplayCommand,IsError:true,Status:"Failed");process.BeginOutputReadLine();process.BeginErrorReadLine();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,timeout.Token);
            try{await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);}
            catch(OperationCanceledException){KillTree(process);await DrainAfterKill(process).ConfigureAwait(false);var timedOut=timeout.IsCancellationRequested&&!cancellationToken.IsCancellationRequested;return Result(request,stdout,stderr,null,clock.Elapsed,timedOut?"TimedOut":"Cancelled",true,timedOut?$"TIMEOUT: процесс остановлен через {timeoutSeconds} с.":"CANCELLED: процесс остановлен пользователем.");}
            process.WaitForExit();return Result(request,stdout,stderr,process.ExitCode,clock.Elapsed,process.ExitCode==0?"Succeeded":"Failed",process.ExitCode!=0,null);
        }
        catch(Exception error){KillTree(process);return Result(request,stdout,stderr,null,clock.Elapsed,"Failed",true,$"ERROR: {error.Message}");}
    }

    string ResolveExecutable(string executable)
    {
        if(string.IsNullOrWhiteSpace(executable))throw new InvalidOperationException("executable is required");
        if(!Path.IsPathRooted(executable)&&!executable.Contains(Path.DirectorySeparatorChar)&&!executable.Contains(Path.AltDirectorySeparatorChar)){if(!TrustedCommands.Contains(executable))throw new InvalidOperationException("разрешены python, py, dotnet, node или относительный путь к .exe внутри проекта");return executable;}
        if(Path.IsPathRooted(executable))throw new InvalidOperationException("absolute executable path is not allowed");var full=ResolveInsideRoot(executable);if(!string.Equals(Path.GetExtension(full),".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("project executable must have .exe extension");if(!File.Exists(full))throw new FileNotFoundException("project executable not found",executable);return full;
    }
    string ResolveWorkingDirectory(string relative){var full=relative=="."?rootPath:ResolveInsideRoot(relative);if(!Directory.Exists(full))throw new DirectoryNotFoundException("working directory not found");return full;}
    string ResolveInsideRoot(string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative))throw new InvalidOperationException("relative project path required");var full=Path.GetFullPath(Path.Combine(rootPath,relative));if(!full.StartsWith(rootPath+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("path outside laboratory project");var current=rootPath;
        foreach(var part in Path.GetRelativePath(rootPath,full).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){current=Path.Combine(current,part);if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("symbolic links and junctions are not allowed");}return full;
    }
    static IReadOnlyList<string> ReadArguments(JsonElement root)
    {
        if(!root.TryGetProperty("arguments",out var value))return Array.Empty<string>();if(value.ValueKind!=JsonValueKind.Array)throw new InvalidOperationException("arguments must be an array of strings");var result=new List<string>();foreach(var item in value.EnumerateArray()){if(item.ValueKind!=JsonValueKind.String)throw new InvalidOperationException("every argument must be a string");result.Add(item.GetString()??string.Empty);if(result.Count>64)throw new InvalidOperationException("too many arguments");}return result;
    }
    static LaboratoryToolResult Result(LaboratoryExecutionRequest request,BoundedTextBuffer stdout,BoundedTextBuffer stderr,int? exitCode,TimeSpan elapsed,string status,bool error,string? prefix)
    {
        var text=new StringBuilder();if(prefix!=null)text.AppendLine(prefix);text.AppendLine($"COMMAND: {request.DisplayCommand}").AppendLine($"WORKING_DIRECTORY: {request.WorkingDirectory}").AppendLine($"STATUS: {status}").AppendLine($"EXIT_CODE: {(exitCode?.ToString()??"not available")}").AppendLine($"DURATION_MS: {elapsed.TotalMilliseconds:0}").AppendLine("STDOUT:").AppendLine(stdout.ToString()).AppendLine("STDERR:").Append(stderr.ToString());return new(text.ToString().TrimEnd(),request.DisplayCommand,IsError:error,Status:status);
    }
    static void KillTree(Process process){try{if(!process.HasExited)process.Kill(true);}catch{}}
    static async Task DrainAfterKill(Process process){try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);}catch{}}
    static string Required(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??string.Empty:throw new InvalidOperationException($"parameter '{name}' is required");
    static string? Optional(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    static int? OptionalInt(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.TryGetInt32(out var result)?result:null;
    sealed class BoundedTextBuffer(int maximum)
    {
        readonly StringBuilder text=new();readonly object gate=new();bool truncated;
        public void AppendLine(string? value){if(value==null)return;lock(gate){if(text.Length>=maximum){truncated=true;return;}var addition=value+Environment.NewLine;var remaining=maximum-text.Length;if(addition.Length>remaining){text.Append(addition.AsSpan(0,remaining));truncated=true;}else text.Append(addition);}}
        public override string ToString(){lock(gate)return text.ToString().TrimEnd()+(truncated?Environment.NewLine+"[output truncated]":string.Empty);}
    }
}
