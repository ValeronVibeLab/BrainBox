using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;

namespace LunaLocalLlm;

public sealed record LaboratoryExecutionRequest(string Executable,IReadOnlyList<string> Arguments,string WorkingDirectory,int TimeoutSeconds)
{
    public string DisplayCommand=>Arguments.Count==0?Executable:$"{Executable} {string.Join(' ',Arguments.Select(Quote))}";
    static string Quote(string value)=>value.Any(char.IsWhiteSpace)?$"\"{value.Replace("\"","\\\"")}\"":value;
}

public sealed class LaboratoryProcessRunner
{
    static readonly HashSet<string> TrustedCommands=new(StringComparer.OrdinalIgnoreCase){"python","python.exe","python3","python3.exe","py","py.exe","dotnet","dotnet.exe","node","node.exe"};
    string rootPath;
    readonly ConcurrentDictionary<int,RunningProcess> running=new();
    sealed record RunningProcess(Process Process,BoundedTextBuffer Stdout,BoundedTextBuffer Stderr,DateTime Started);
    public LaboratoryProcessRunner(string rootPath)=>this.rootPath=Path.GetFullPath(rootPath);
    public void SetRootPath(string path)=>rootPath=Path.GetFullPath(path);

    public async Task<LaboratoryToolResult> RunAsync(JsonElement arguments,Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? approval,CancellationToken cancellationToken,bool fullAccess=false,bool restrictToRoot=true)
    {
        var executable=Required(arguments,"executable").Trim();var commandArguments=ReadArguments(arguments);var workingDirectory=ResolveWorkingDirectory(Optional(arguments,"working_directory")??".",restrictToRoot);var timeoutSeconds=Math.Clamp(OptionalInt(arguments,"timeout_seconds")??(restrictToRoot?20:600),1,restrictToRoot?60:86400);var resolvedExecutable=ResolveExecutable(executable,restrictToRoot,workingDirectory);
        var request=new LaboratoryExecutionRequest(executable,commandArguments,Path.GetRelativePath(rootPath,workingDirectory),timeoutSeconds);
        if(!fullAccess&&(approval==null||!await approval(request,cancellationToken).ConfigureAwait(false)))return new("EXECUTION_DENIED: пользователь не разрешил запуск процесса.",request.DisplayCommand,IsError:true,Status:"Denied");
        var startInfo=new ProcessStartInfo{FileName=resolvedExecutable,WorkingDirectory=workingDirectory,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};foreach(var argument in commandArguments)startInfo.ArgumentList.Add(argument);
        if(!restrictToRoot)RefreshPath(startInfo);
        if(arguments.TryGetProperty("environment",out var environment)&&environment.ValueKind==JsonValueKind.Object)foreach(var entry in environment.EnumerateObject())if(entry.Value.ValueKind==JsonValueKind.String)startInfo.Environment[entry.Name]=entry.Value.GetString();
        var process=new Process{StartInfo=startInfo,EnableRaisingEvents=true};var stdout=new BoundedTextBuffer();var stderr=new BoundedTextBuffer();process.OutputDataReceived+=(_,e)=>stdout.AppendLine(e.Data);process.ErrorDataReceived+=(_,e)=>stderr.AppendLine(e.Data);var clock=Stopwatch.StartNew();
        try
        {
            if(!process.Start())return new("ERROR: process did not start",request.DisplayCommand,IsError:true,Status:"Failed");process.BeginOutputReadLine();process.BeginErrorReadLine();
            var background=arguments.TryGetProperty("background",out var bg)&&bg.ValueKind==JsonValueKind.True;
            if(Optional(arguments,"stdin") is { } input){await process.StandardInput.WriteAsync(input.AsMemory(),cancellationToken).ConfigureAwait(false);await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);}
            if(background){running[process.Id]=new(process,stdout,stderr,DateTime.UtcNow);return new($"STARTED: pid={process.Id}",request.DisplayCommand,Status:"Running");}
            process.StandardInput.Close();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,timeout.Token);
            try{await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);}
            catch(OperationCanceledException){KillTree(process);await DrainAfterKill(process).ConfigureAwait(false);stdout.Close();stderr.Close();var timedOut=timeout.IsCancellationRequested&&!cancellationToken.IsCancellationRequested;return Result(request,stdout,stderr,null,clock.Elapsed,timedOut?"TimedOut":"Cancelled",true,timedOut?$"TIMEOUT: процесс остановлен через {timeoutSeconds} с.":"CANCELLED: процесс остановлен пользователем.");}
            process.WaitForExit();stdout.Close();stderr.Close();var completed=Result(request,stdout,stderr,process.ExitCode,clock.Elapsed,process.ExitCode==0?"Succeeded":"Failed",process.ExitCode!=0,null);process.Dispose();return completed;
        }
        catch(Exception error){KillTree(process);stdout.Close();stderr.Close();process.Dispose();return Result(request,stdout,stderr,null,clock.Elapsed,"Failed",true,$"ERROR: {error.Message}");}
    }
    public LaboratoryToolResult Status(JsonElement args)
    {
        var id=Pid(args);if(!running.TryGetValue(id,out var item))return new("ERROR: unknown process",id.ToString(),IsError:true);
        var exited=item.Process.HasExited;if(exited){item.Process.WaitForExit();item.Stdout.Close();item.Stderr.Close();}var failed=exited&&item.Process.ExitCode!=0;return new($"PID: {id}\nSTATUS: {(exited?"Exited":"Running")}\nEXIT_CODE: {(exited?item.Process.ExitCode.ToString():"pending")}",id.ToString(),IsError:failed,Status:exited?(failed?"Failed":"Succeeded"):"Running");
    }
    public LaboratoryToolResult Output(JsonElement args)
    {
        var id=Pid(args);if(!running.TryGetValue(id,out var item))return new("ERROR: unknown process",id.ToString(),IsError:true);
        return new($"PID: {id}\nSTDOUT:\n{item.Stdout.TakeNew()}\nSTDERR:\n{item.Stderr.TakeNew()}",id.ToString());
    }
    public async Task<LaboratoryToolResult> WriteStdinAsync(JsonElement args,CancellationToken token)
    {
        var id=Pid(args);if(!running.TryGetValue(id,out var item)||item.Process.HasExited)return new("ERROR: process is not running",id.ToString(),IsError:true);
        await item.Process.StandardInput.WriteAsync(Required(args,"text").AsMemory(),token);await item.Process.StandardInput.FlushAsync(token);return new("OK: stdin written",id.ToString());
    }
    public async Task<LaboratoryToolResult> StopAsync(JsonElement args)
    {
        var id=Pid(args);if(!running.TryRemove(id,out var item))return new("ERROR: unknown process",id.ToString(),IsError:true);
        KillTree(item.Process);await DrainAfterKill(item.Process);item.Stdout.Close();item.Stderr.Close();item.Process.Dispose();return new("OK: process stopped",id.ToString(),Status:"Cancelled");
    }
    public void StopAll(){foreach(var id in running.Keys)if(running.TryRemove(id,out var item)){KillTree(item.Process);try{item.Process.WaitForExit(3000);}catch{}item.Stdout.Close();item.Stderr.Close();item.Process.Dispose();}}
    static int Pid(JsonElement args)=>args.TryGetProperty("pid",out var value)&&value.TryGetInt32(out var id)?id:throw new InvalidOperationException("pid is required");
    static void RefreshPath(ProcessStartInfo info)
    {
        // Installers update registry-backed PATH, while an already running BrainBox
        // retains the environment from its own startup. Merge on every launch.
        var parts=new List<string>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in new[]{Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Machine),Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.User),info.Environment.TryGetValue("PATH",out var inherited)?inherited:null})
            foreach(var part in (value??string.Empty).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
                if(seen.Add(part))parts.Add(part);
        info.Environment["PATH"]=string.Join(';',parts);
    }

    string ResolveExecutable(string executable,bool restrictToRoot,string workingDirectory)
    {
        if(string.IsNullOrWhiteSpace(executable))throw new InvalidOperationException("executable is required");
        if(!restrictToRoot)
        {
            if(Path.IsPathRooted(executable))return executable;
            if(executable.Contains(Path.DirectorySeparatorChar)||executable.Contains(Path.AltDirectorySeparatorChar))return Path.GetFullPath(Path.Combine(workingDirectory,executable));
            foreach(var directory in LivePathDirectories())
                foreach(var extension in Path.HasExtension(executable)?new[]{string.Empty}:new[]{".exe",".cmd",".bat",".com",string.Empty})
                {
                    var candidate=Path.Combine(directory,executable+extension);
                    if(File.Exists(candidate))return candidate;
                }
            return executable;
        }
        if(!Path.IsPathRooted(executable)&&!executable.Contains(Path.DirectorySeparatorChar)&&!executable.Contains(Path.AltDirectorySeparatorChar)){if(!TrustedCommands.Contains(executable))throw new InvalidOperationException("разрешены python, py, dotnet, node или относительный путь к .exe внутри проекта");return executable;}
        if(Path.IsPathRooted(executable))throw new InvalidOperationException("absolute executable path is not allowed");var full=ResolveInsideRoot(executable);if(!string.Equals(Path.GetExtension(full),".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("project executable must have .exe extension");if(!File.Exists(full))throw new FileNotFoundException("project executable not found",executable);return full;
    }
    string ResolveWorkingDirectory(string relative,bool restrictToRoot){var full=!restrictToRoot?(Path.IsPathRooted(relative)?Path.GetFullPath(relative):Path.GetFullPath(Path.Combine(rootPath,relative))):(relative=="."?rootPath:ResolveInsideRoot(relative));if(!Directory.Exists(full))throw new DirectoryNotFoundException("working directory not found");return full;}
    string ResolveInsideRoot(string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative))throw new InvalidOperationException("relative project path required");var full=Path.GetFullPath(Path.Combine(rootPath,relative));if(!full.StartsWith(rootPath+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("path outside laboratory project");var current=rootPath;
        foreach(var part in Path.GetRelativePath(rootPath,full).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){current=Path.Combine(current,part);if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("symbolic links and junctions are not allowed");}return full;
    }
    static IEnumerable<string> LivePathDirectories()
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in new[]{Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Machine),Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.User),Environment.GetEnvironmentVariable("Path",EnvironmentVariableTarget.Process)})
            foreach(var directory in (value??string.Empty).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
                if(seen.Add(directory)&&Directory.Exists(directory))yield return directory;
    }
    static IReadOnlyList<string> ReadArguments(JsonElement root)
    {
        if(!root.TryGetProperty("arguments",out var value))return Array.Empty<string>();if(value.ValueKind!=JsonValueKind.Array)throw new InvalidOperationException("arguments must be an array of strings");var result=new List<string>();foreach(var item in value.EnumerateArray()){if(item.ValueKind!=JsonValueKind.String)throw new InvalidOperationException("every argument must be a string");result.Add(item.GetString()??string.Empty);if(result.Count>64)throw new InvalidOperationException("too many arguments");}return result;
    }
    static LaboratoryToolResult Result(LaboratoryExecutionRequest request,BoundedTextBuffer stdout,BoundedTextBuffer stderr,int? exitCode,TimeSpan elapsed,string status,bool error,string? prefix)
    {
        var text=new StringBuilder();if(prefix!=null)text.AppendLine(prefix);text.AppendLine($"COMMAND: {request.DisplayCommand}").AppendLine($"WORKING_DIRECTORY: {request.WorkingDirectory}").AppendLine($"STATUS: {status}").AppendLine($"EXIT_CODE: {(exitCode?.ToString()??"not available")}").AppendLine($"DURATION_MS: {elapsed.TotalMilliseconds:0}").AppendLine($"STDOUT_FILE: {stdout.FullOutputPath}").AppendLine($"STDERR_FILE: {stderr.FullOutputPath}").AppendLine("STDOUT:").AppendLine(stdout.ToString()).AppendLine("STDERR:").Append(stderr.ToString());return new(text.ToString().TrimEnd(),request.DisplayCommand,IsError:error,Status:status);
    }
    static void KillTree(Process process){try{if(!process.HasExited)process.Kill(true);}catch{}}
    static async Task DrainAfterKill(Process process){try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);}catch{}}
    static string Required(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??string.Empty:throw new InvalidOperationException($"parameter '{name}' is required");
    static string? Optional(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    static int? OptionalInt(JsonElement root,string name)=>root.TryGetProperty(name,out var value)&&value.TryGetInt32(out var result)?result:null;
    sealed class BoundedTextBuffer
    {
        readonly StringBuilder beginning=new();readonly StringBuilder tail=new();readonly object gate=new();readonly StreamWriter writer;long consumedBytes;bool closed;
        public string FullOutputPath {get;}
        public BoundedTextBuffer()
        {
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LunaLocalLlm","ProcessOutput");Directory.CreateDirectory(folder);
            FullOutputPath=Path.Combine(folder,$"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.log");
            writer=new StreamWriter(new FileStream(FullOutputPath,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite),new UTF8Encoding(false)){AutoFlush=true};
        }
        public void AppendLine(string? value){if(value==null)return;lock(gate){if(closed)return;var addition=value+Environment.NewLine;writer.Write(addition);if(beginning.Length<32_000)beginning.Append(addition.AsSpan(0,Math.Min(32_000-beginning.Length,addition.Length)));tail.Append(addition);if(tail.Length>32_000)tail.Remove(0,tail.Length-32_000);}}
        public void Close(){lock(gate){if(closed)return;closed=true;writer.Dispose();}}
        public override string ToString(){lock(gate){var length=new FileInfo(FullOutputPath).Length;if(length<=64_000)return File.ReadAllText(FullOutputPath);return beginning.ToString()+"\n[... middle omitted; full output in file ...]\n"+tail.ToString();}}
        public string TakeNew(){lock(gate){if(!closed)writer.Flush();using var stream=new FileStream(FullOutputPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);stream.Position=consumedBytes;var bytes=new byte[Math.Min(8_000,(int)Math.Min(int.MaxValue,stream.Length-consumedBytes))];var count=stream.Read(bytes,0,bytes.Length);while(count>0){try{var value=new UTF8Encoding(false,true).GetString(bytes,0,count);consumedBytes+=count;return value;}catch(DecoderFallbackException){count--;}}return string.Empty;}}
    }
}
