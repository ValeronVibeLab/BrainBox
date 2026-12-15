using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LunaLocalLlm;

public sealed class LaboratoryGenerationLimitException(string message):Exception(message);

public static class LaboratoryDiagnostics
{
    static readonly object Gate=new();
    public static string LogPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LunaLocalLlm","laboratory.log");
    public static void Log(string text)
    {
        try{lock(Gate){Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);File.AppendAllText(LogPath,$"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {text}{Environment.NewLine}");}}
        catch{}
    }
}

public sealed class LaboratoryOperation
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public Guid CorrelationId { get; set; }
    public Guid RequestId { get; set; }
    public Guid ProjectId { get; set; }
    public long Sequence { get; set; }
    public DateTime Time { get; set; }=DateTime.Now;
    public required string Actor { get; set; }
    public string ModelName { get; set; }="Модель";
    public required string Tool { get; set; }
    public string Status { get; set; }="Requested";
    public string Target { get; set; }="";
    public string Parameters { get; set; }="";
    public string Result { get; set; }="";
    public string? Before { get; set; }
    public string? After { get; set; }
    public bool IsError { get; set; }
    [JsonIgnore] public string Summary=>$"{Time:dd.MM.yyyy HH:mm:ss} | {(Actor=="Модель"?ModelName:Actor)} | {Tool} | {Target} | {Short(Result)}";
    static string Short(string text)=>text.Length<=140?text:text[..140]+"…";
}

public sealed record LaboratoryToolResult(string Text,string Target,string? Before=null,string? After=null,bool IsError=false,string? Status=null);

public sealed class LaboratoryWorkspace
{
    static readonly HashSet<string> AllowedExtensions=new(StringComparer.OrdinalIgnoreCase){".py",".txt",".md",".json",".cs",".xaml",".xml",".yml",".yaml",".js",".ts",".html",".css"};
    public string RootPath { get; private set; }
    public bool RestrictToWorkspace { get; set; } = true;
    public string ProjectName=>new DirectoryInfo(RootPath).Name;
    public ObservableCollection<LaboratoryOperation> Operations { get; }=new();
    LaboratoryHistoryStore history;
    public string? HistoryWarning { get; private set; }
    public event EventHandler? Changed;
    public LaboratoryWorkspace(string? rootPath=null,string? historyBase=null)
    {
        RootPath=rootPath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LunaLocalLlm","Laboratory","Projects","Default");
        Directory.CreateDirectory(RootPath);EnsureNoReparsePoints(RootPath);
        var projectFile=Path.Combine(RootPath,"PROJECT.md");
        if(!File.Exists(projectFile))File.WriteAllText(projectFile,"# Экспериментальный проект\n\nРабочая область лаборатории BrainBox.\n");
        history=new LaboratoryHistoryStore(ProjectName,RootPath,historyBase);var loaded=history.Load();foreach(var operation in loaded.Operations)Operations.Add(operation);if(loaded.Warnings.Count>0)SetHistoryWarning(string.Join(" ",loaded.Warnings));RecoverInterruptedOperations();
    }
    public void SetRootPath(string path)
    {
        if(string.IsNullOrWhiteSpace(path))throw new ArgumentException("Рабочая папка не указана.",nameof(path));
        var full=Path.GetFullPath(path);Directory.CreateDirectory(full);
        RootPath=full;history=new LaboratoryHistoryStore(ProjectName,RootPath);
        Operations.Clear();HistoryWarning=null;var loaded=history.Load();foreach(var operation in loaded.Operations)Operations.Add(operation);
        if(loaded.Warnings.Count>0)SetHistoryWarning(string.Join(" ",loaded.Warnings));
        RecoverInterruptedOperations();Changed?.Invoke(this,EventArgs.Empty);
    }
    public void RecordOperation(LaboratoryOperation operation)
    {
        try{history.Append(operation);}
        catch(Exception error){SetHistoryWarning($"История разработки не сохраняется: {error.Message}");LaboratoryDiagnostics.Log($"laboratory history append failed: {error}");}
        Operations.Add(operation);Changed?.Invoke(this,EventArgs.Empty);
    }
    public void ClearDisplayedOperations()
    {
        Operations.Clear();
        LaboratoryDiagnostics.Log("laboratory journal display cleared; persisted history retained");
        Changed?.Invoke(this,EventArgs.Empty);
    }
    public IReadOnlyList<LaboratoryOperation> LatestRequestOperations()
    {
        var latest=Operations.LastOrDefault();if(latest==null)return Array.Empty<LaboratoryOperation>();
        if(latest.RequestId!=Guid.Empty)return Operations.Where(operation=>operation.RequestId==latest.RequestId).ToArray();
        return latest.CorrelationId==Guid.Empty?new[]{latest}:Operations.Where(operation=>operation.RequestId==Guid.Empty&&operation.CorrelationId==latest.CorrelationId).ToArray();
    }
    void RecoverInterruptedOperations()
    {
        var completed=Operations.Where(x=>x.Status is "Succeeded" or "Failed" or "Interrupted").Select(x=>x.CorrelationId).Where(x=>x!=Guid.Empty).ToHashSet();
        foreach(var request in Operations.Where(x=>x.Status=="Requested"&&x.CorrelationId!=Guid.Empty&&!completed.Contains(x.CorrelationId)).ToArray())
            RecordOperation(new LaboratoryOperation{CorrelationId=request.CorrelationId,RequestId=request.RequestId,Actor="BrainBox",ModelName=request.ModelName,Tool=request.Tool,Status="Interrupted",Target=request.Target,Parameters=request.Parameters,Result="Предыдущий запуск BrainBox завершился до фиксации результата. Фактический итог операции неизвестен.",IsError=true});
    }
    void SetHistoryWarning(string warning){HistoryWarning=warning;LaboratoryDiagnostics.Log(warning);Changed?.Invoke(this,EventArgs.Empty);}
    public IReadOnlyList<string> ListTree()
    {
        var result=new List<string>();var pending=new Stack<string>();pending.Push(RootPath);
        while(pending.Count>0&&result.Count<600)
        {
            var directory=pending.Pop();foreach(var path in Directory.EnumerateFileSystemEntries(directory).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))
            {
                var attributes=File.GetAttributes(path);if((attributes&FileAttributes.ReparsePoint)!=0)continue;var isDirectory=(attributes&FileAttributes.Directory)!=0;
                result.Add(Path.GetRelativePath(RootPath,path)+(isDirectory?Path.DirectorySeparatorChar.ToString():""));if(isDirectory)pending.Push(path);if(result.Count>=600)break;
            }
        }
        return result.OrderBy(path=>path,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public string Read(string relative)=>File.ReadAllText(SafeFilePath(relative));
    public bool FileExists(string relative){try{return File.Exists(SafeFilePath(relative));}catch{return false;}}
    public LaboratoryToolResult Execute(string name,JsonElement arguments)
    {
        try
        {
            var result=name switch
            {
                "list_files"=>new LaboratoryToolResult(JsonSerializer.Serialize(ListTree()),"."),
                "read_file"=>ReadFile(arguments),
                "write_file"=>WriteFile(arguments),
                "replace_text"=>ReplaceText(arguments),
                "replace_file"=>ReplaceFile(arguments),
                "delete_file"=>DeleteFile(arguments),
                "move_file"=>MoveFile(arguments),
                "create_directory"=>CreateDirectory(arguments),
                "find_files"=>FindFiles(arguments),
                "search_text"=>SearchText(arguments),
                "file_info"=>GetFileInfo(arguments),
                "compare_files"=>CompareFiles(arguments),
                "copy_path"=>CopyPath(arguments),
                "move_path"=>MovePath(arguments),
                "delete_directory"=>DeleteDirectory(arguments),
                "read_lines"=>ReadLines(arguments),
                "binary_info"=>BinaryInfo(arguments),
                "apply_patch"=>ApplyPatch(arguments),
                "tool_help"=>ToolHelp(arguments),
                "python_environment"=>PythonEnvironment(arguments),
                _=>new LaboratoryToolResult("ERROR: unsupported tool",".",IsError:true)
            };
            Changed?.Invoke(this,EventArgs.Empty);return result;
        }
        catch(Exception ex){return new($"ERROR: {ex.Message}",TryTarget(arguments),IsError:true);}
    }
    LaboratoryToolResult ReadFile(JsonElement args){var relative=Required(args,"path");var path=SafeFilePath(relative);if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);if(new FileInfo(path).Length>100_000)return new("ERROR: file is too large for the laboratory reader",relative,IsError:true);var text=File.ReadAllText(path);return new(text,relative);}
    LaboratoryToolResult ToolHelp(JsonElement args)
    {
        var executable=Required(args,"executable");var topic=args.TryGetProperty("topic",out var topicValue)&&topicValue.ValueKind==JsonValueKind.String?topicValue.GetString():null;
        var known=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["uv"]=topic is null?["--help"]:[topic,"--help"],
            ["pip"]=topic is null?["--help"]:[topic,"--help"],
            ["python"]=["--help"],["py"]=["--help"],["node"]=["--help"],
            ["npm"]=topic is null?["help"]:["help",topic],["dotnet"]=topic is null?["--help"]:[topic,"--help"],
            ["git"]=topic is null?["--help"]:[topic,"--help"],["curl"]=["--help"],["tar"]=["--help"],
            ["cmd"]=["/?"],["powershell"]=["-NoProfile","-Command","Get-Help "+(topic??"about_PowerShell")+" -ErrorAction SilentlyContinue | Out-String"]
        };
        if(!known.TryGetValue(executable,out var arguments))return new($"Unsupported help target '{executable}'. Use run_process with the program's documented help switch.",executable,IsError:true,Status:"Unsupported");
        return RunHelpProcess(executable,arguments);
    }
    LaboratoryToolResult RunHelpProcess(string executable,string[] arguments)
    {
        try
        {
            var path=Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.Process)??string.Empty;
            var directories=string.Join(';',new[]{Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.Machine),Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.User),path});
            var ext=executable is "uv" or "npm"?new[]{".cmd",".exe"}:new[]{".exe",".cmd"};
            var resolved=directories.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).SelectMany(d=>ext.Select(e=>Path.Combine(d,executable+e))).FirstOrDefault(File.Exists)??executable;
            var info=new ProcessStartInfo(resolved){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var argument in arguments)info.ArgumentList.Add(argument);info.Environment["PATH"]=directories;
            using var process=Process.Start(info)??throw new InvalidOperationException("process did not start");var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();if(!process.WaitForExit(8000)){process.Kill(true);return new("HELP_TIMEOUT: command help exceeded 8 seconds",executable,IsError:true,Status:"TimedOut");}
            var output=(stdout.GetAwaiter().GetResult()+Environment.NewLine+stderr.GetAwaiter().GetResult()).Trim();if(output.Length>8000)output=output[..8000]+"\n[help truncated]";
            return new($"COMMAND: {resolved} {string.Join(' ',arguments)}\nEXIT_CODE: {process.ExitCode}\n{output}",resolved,IsError:false,Status:"Succeeded");
        }
        catch(Exception error){return new($"HELP_LAUNCH_ERROR: {error.GetType().Name}: {error.Message}",executable,IsError:true,Status:"LaunchFailed");}
    }
    LaboratoryToolResult PythonEnvironment(JsonElement args)
    {
        var action=Required(args,"action");var path=args.TryGetProperty("path",out var pathValue)&&pathValue.ValueKind==JsonValueKind.String?pathValue.GetString()??".venv":".venv";var version=args.TryGetProperty("python_version",out var versionValue)&&versionValue.ValueKind==JsonValueKind.String?versionValue.GetString()??"":"";
        var root=Path.GetFullPath(RootPath);var venv=Path.GetFullPath(Path.Combine(root,path));if(!venv.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return new("ERROR: environment path must stay inside the project",venv,IsError:true,Status:"Blocked");
        var python=Path.Combine(venv,"Scripts","python.exe");
        return action switch
        {
            "discover"=>RunHelpProcess("uv",["python","list","--only-installed"]),
            "create"=>RunHelpProcess("uv",version.Length>0?["venv","--python",version,venv]:["venv",venv]),
            "install"=>File.Exists(python)?RunHelpProcess("uv",["pip","install","--python",python,..ReadStringArray(args,"packages")]):new("ERROR: project environment is missing; call action=create first",venv,IsError:true,Status:"NotFound"),
            "check"=>File.Exists(python)?RunHelpProcess(python,["-c","import sys; print(sys.executable); print(sys.version)"]):new("ERROR: project environment not found",venv,IsError:true,Status:"NotFound"),
            "run"=>File.Exists(python)?RunHelpProcess(python,ReadStringArray(args,"arguments")):new("ERROR: project environment not found",venv,IsError:true,Status:"NotFound"),
            _=>new("ERROR: action must be discover, create, install, check or run",action,IsError:true,Status:"InvalidArguments")
        };
    }
    static string[] ReadStringArray(JsonElement args,string name)=>args.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.Array?value.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??string.Empty).ToArray():Array.Empty<string>();
    LaboratoryToolResult WriteFile(JsonElement args)
    {
        var relative=Required(args,"path");var content=Required(args,"content");if(content.Length>250_000)return new("ERROR: content too large",relative,IsError:true);
        var path=SafeFilePath(relative);if(File.Exists(path))return new("ERROR: refusing to overwrite an existing file",relative,IsError:true);
        var parent=Path.GetDirectoryName(path)!;Directory.CreateDirectory(parent);EnsureNoReparsePoints(parent);File.WriteAllText(path,content);return new("OK: file created",relative,null,content);
    }
    LaboratoryToolResult ReplaceText(JsonElement args)
    {
        var relative=Required(args,"path");var oldText=Required(args,"old_text");var newText=Required(args,"new_text");var path=SafeFilePath(relative);
        if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);if(oldText.Length==0)return new("ERROR: old_text is empty",relative,IsError:true);
        var before=File.ReadAllText(path);var count=before.Split(oldText,StringSplitOptions.None).Length-1;
        if(count!=1)return new("ERROR: old_text must occur exactly once",relative,before,before,true);
        var after=before.Replace(oldText,newText,StringComparison.Ordinal);File.WriteAllText(path,after);return new("OK: one fragment replaced",relative,before,after);
    }
    LaboratoryToolResult ReplaceFile(JsonElement args)
    {
        var relative=Required(args,"path");var content=Required(args,"content");if(content.Length>250_000)return new("ERROR: content too large",relative,IsError:true);var path=SafeFilePath(relative);
        if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);var before=File.ReadAllText(path);File.WriteAllText(path,content);return new("OK: file replaced",relative,before,content);
    }
    LaboratoryToolResult DeleteFile(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeFilePath(relative);if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);File.Delete(path);return new("OK: file deleted",relative);
    }
    LaboratoryToolResult MoveFile(JsonElement args)
    {
        var sourceRelative=Required(args,"source_path");var destinationRelative=Required(args,"destination_path");var source=SafeFilePath(sourceRelative);var destination=SafeFilePath(destinationRelative);
        if(!File.Exists(source))return new("ERROR: source file not found",$"{sourceRelative} → {destinationRelative}",IsError:true);if(File.Exists(destination)||Directory.Exists(destination))return new("ERROR: destination already exists",$"{sourceRelative} → {destinationRelative}",IsError:true);
        var parent=Path.GetDirectoryName(destination)!;if(!Directory.Exists(parent))return new("ERROR: destination directory does not exist",$"{sourceRelative} → {destinationRelative}",IsError:true);EnsureNoReparsePoints(parent);File.Move(source,destination);return new("OK: file moved",$"{sourceRelative} → {destinationRelative}");
    }
    LaboratoryToolResult CreateDirectory(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeDirectoryPath(relative);if(File.Exists(path))return new("ERROR: a file exists at this path",relative,IsError:true);Directory.CreateDirectory(path);EnsureNoReparsePoints(path);return new("OK: directory created",relative);
    }
    LaboratoryToolResult FindFiles(JsonElement args)
    {
        var pattern=args.TryGetProperty("pattern",out var p)&&p.ValueKind==JsonValueKind.String?p.GetString()??"*":"*";
        var relative=args.TryGetProperty("path",out var path)&&path.ValueKind==JsonValueKind.String?path.GetString()??".":".";
        var root=SafeDirectoryPath(relative);var needle=pattern.Replace("*","",StringComparison.Ordinal);
        var result=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).Where(x=>Path.GetFileName(x).Contains(needle,StringComparison.OrdinalIgnoreCase)).Take(100).Select(x=>Path.GetRelativePath(RootPath,x)).ToArray();
        return new(JsonSerializer.Serialize(result),relative);
    }
    LaboratoryToolResult SearchText(JsonElement args)
    {
        var query=Required(args,"query");var relative=args.TryGetProperty("path",out var p)&&p.ValueKind==JsonValueKind.String?p.GetString()??".":".";var root=SafeDirectoryPath(relative);var matches=new List<string>();
        foreach(var file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).Take(1000))
        {
            if(!AllowedExtensions.Contains(Path.GetExtension(file)))continue;
            try{foreach(var item in File.ReadLines(file).Select((line,index)=>(line,index+1)).Where(x=>x.line.Contains(query,StringComparison.OrdinalIgnoreCase)).Take(20))matches.Add($"{Path.GetRelativePath(RootPath,file)}:{item.Item2}: {item.line}");}catch{}
            if(matches.Count>=100)break;
        }
        return new(JsonSerializer.Serialize(matches),relative);
    }
    LaboratoryToolResult GetFileInfo(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeFilePath(relative);if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);var info=new FileInfo(path);return new(JsonSerializer.Serialize(new{path=relative,size=info.Length,extension=info.Extension,last_write=info.LastWriteTimeUtc.ToString("O"),is_read_only=info.IsReadOnly}),relative);
    }
    LaboratoryToolResult CompareFiles(JsonElement args)
    {
        var left=Required(args,"left_path");var right=Required(args,"right_path");var a=File.ReadAllLines(SafeFilePath(left));var b=File.ReadAllLines(SafeFilePath(right));var result=new StringBuilder();var max=Math.Max(a.Length,b.Length);
        for(var i=0;i<max;i++){var x=i<a.Length?a[i]:"<missing>";var y=i<b.Length?b[i]:"<missing>";if(!string.Equals(x,y,StringComparison.Ordinal))result.AppendLine($"@@ line {i+1} @@\n- {x}\n+ {y}");if(result.Length>60_000)break;}
        return new(result.Length==0?"Files are identical":result.ToString(),$"{left} ↔ {right}");
    }
    LaboratoryToolResult ReadLines(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeFilePath(relative);var start=OptionalPositive(args,"start_line",1);var count=Math.Min(OptionalPositive(args,"count",100),500);
        var lines=File.ReadLines(path).Skip(start-1).Take(count).Select((line,index)=>$"{start+index}: {line}");return new(string.Join("\n",lines),relative);
    }
    LaboratoryToolResult BinaryInfo(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeProjectPath(relative);var info=new FileInfo(path);if(!info.Exists)return new("ERROR: file not found",relative,IsError:true);
        using var stream=File.OpenRead(path);var header=new byte[Math.Min(32,(int)Math.Min(info.Length,32))];stream.ReadExactly(header);
        return new(JsonSerializer.Serialize(new{size=info.Length,extension=info.Extension,header_hex=Convert.ToHexString(header),last_write_utc=info.LastWriteTimeUtc}),relative);
    }
    LaboratoryToolResult CopyPath(JsonElement args)
    {
        var sourceName=Required(args,"source_path");var targetName=Required(args,"destination_path");var source=SafeProjectPath(sourceName);var target=SafeProjectPath(targetName);
        if(File.Exists(target)||Directory.Exists(target))return new("ERROR: destination exists",targetName,IsError:true);
        if(File.Exists(source)){Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target);return new("OK: file copied",targetName);}
        if(!Directory.Exists(source))return new("ERROR: source not found",sourceName,IsError:true);
        if(target.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return new("ERROR: destination inside source",targetName,IsError:true);
        var pending=new Stack<string>();pending.Push(source);
        while(pending.Count>0)
        {
            var dir=pending.Pop();Directory.CreateDirectory(Path.Combine(target,Path.GetRelativePath(source,dir)));
            foreach(var entry in Directory.EnumerateFileSystemEntries(dir))
            {
                var attributes=File.GetAttributes(entry);if((attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("copying symbolic links or junctions is not supported");
                if((attributes&FileAttributes.Directory)!=0)pending.Push(entry);
                else{var dest=Path.Combine(target,Path.GetRelativePath(source,entry));File.Copy(entry,dest);}
            }
        }
        return new("OK: directory copied",targetName);
    }
    LaboratoryToolResult MovePath(JsonElement args)
    {
        var sourceName=Required(args,"source_path");var targetName=Required(args,"destination_path");var source=SafeProjectPath(sourceName);var target=SafeProjectPath(targetName);
        if(File.Exists(target)||Directory.Exists(target))return new("ERROR: destination exists",targetName,IsError:true);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if(File.Exists(source))File.Move(source,target);else if(Directory.Exists(source))Directory.Move(source,target);else return new("ERROR: source not found",sourceName,IsError:true);
        return new("OK: moved",$"{sourceName} → {targetName}");
    }
    LaboratoryToolResult DeleteDirectory(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeDirectoryPath(relative);if(!Directory.Exists(path))return new("ERROR: directory not found",relative,IsError:true);
        Directory.Delete(path,true);return new("OK: directory deleted",relative);
    }
    LaboratoryToolResult ApplyPatch(JsonElement args)
    {
        var relative=Required(args,"path");var oldText=Required(args,"old_text");var newText=Required(args,"new_text");var path=SafeFilePath(relative);
        if(oldText.Length==0)return new("ERROR: empty patch context",relative,IsError:true);
        var before=File.ReadAllText(path);var occurrences=before.Split(oldText,StringSplitOptions.None).Length-1;
        if(occurrences!=1)return new($"ERROR: patch context occurs {occurrences} times",relative,IsError:true);
        var after=before.Replace(oldText,newText,StringComparison.Ordinal);File.WriteAllText(path,after);return new("OK: patch applied",relative,before,after);
    }
    static int OptionalPositive(JsonElement args,string name,int fallback)=>args.TryGetProperty(name,out var value)&&value.TryGetInt32(out var number)&&number>0?number:fallback;
    string SafeFilePath(string relative)
    {
        var full=SafeProjectPath(relative);if(RestrictToWorkspace&&!AllowedExtensions.Contains(Path.GetExtension(full)))throw new InvalidOperationException("file extension is not allowed");return full;
    }
    string SafeDirectoryPath(string relative)=>SafeProjectPath(relative);
    string SafeProjectPath(string relative)
    {
        if(!RestrictToWorkspace)
        {
            if(string.IsNullOrWhiteSpace(relative))throw new InvalidOperationException("path is required");
            var unrestricted=Path.GetFullPath(Path.IsPathRooted(relative)?relative:Path.Combine(RootPath,relative));
            if(unrestricted.Equals(Path.GetFullPath(RootPath),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("operation on the workspace root is not allowed");
            return unrestricted;
        }
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative))throw new InvalidOperationException("relative path required");
        var root=Path.GetFullPath(RootPath);var full=Path.GetFullPath(Path.Combine(root,relative));var prefix=root+Path.DirectorySeparatorChar;
        if(full.Equals(root,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("operation on the project root is not allowed");
        if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("path outside laboratory project");EnsureNoReparsePoints(full);return full;
    }
    void EnsureNoReparsePoints(string fullPath)
    {
        var root=Path.GetFullPath(RootPath);if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("laboratory root cannot be a symbolic link or junction");
        var relative=Path.GetRelativePath(root,fullPath);var current=root;foreach(var part in relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){current=Path.Combine(current,part);if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("symbolic links and junctions are not allowed");}
    }
    static string Required(JsonElement args,string name)=>args.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":throw new InvalidOperationException($"parameter '{name}' is required");
    public static string DescribeTarget(JsonElement args)
    {
        if(args.TryGetProperty("path",out var value)&&value.ValueKind==JsonValueKind.String)return value.GetString()??".";
        if(args.TryGetProperty("source_path",out var source)&&source.ValueKind==JsonValueKind.String&&args.TryGetProperty("destination_path",out var destination)&&destination.ValueKind==JsonValueKind.String)return $"{source.GetString()} → {destination.GetString()}";return ".";
    }
    static string TryTarget(JsonElement args)=>DescribeTarget(args);
}

public sealed class LaboratoryAgent
{
    public sealed record UsageSummary(int InputTokens,int OutputTokens);
    readonly HybridModelEngine server;readonly LaboratoryWorkspace workspace;
    readonly LaboratoryProcessRunner processRunner;
    static readonly string[] ToolNameList=["list_files","read_file","read_lines","write_file","replace_text","replace_file","apply_patch","delete_file","delete_directory","move_file","move_path","copy_path","create_directory","find_files","search_text","file_info","binary_info","compare_files","run_process","process_status","process_output","process_stdin","stop_process","tool_help","python_environment"];
    public bool Enabled { get; set; }
    public bool FullAccessEnabled { get; set; }
    public string CurrentModelName { get; set; }="Модель";
    public IReadOnlyList<string> AvailableToolNames=>ToolNameList;
    public string ModelName=>AppText.DefaultModelLabel;
    public string ThinkingStatus=>AppText.StatusPlanning;
    public event EventHandler<string>? StatusChanged;
    public Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? ExecutionApprovalAsync { get; set; }
    public LaboratoryWorkspace Workspace=>workspace;
    public void RefreshWorkspaceRoot()=>processRunner.SetRootPath(workspace.RootPath);
    public void StopProcesses()=>processRunner.StopAll();
    public UsageSummary LastUsage { get; private set; } = new(0,0);
    public LaboratoryAgent(HybridModelEngine server,LaboratoryWorkspace workspace){this.server=server;this.workspace=workspace;processRunner=new LaboratoryProcessRunner(workspace.RootPath);}
    public async Task<string> RunAsync(IReadOnlyList<ChatMessage> context,CancellationToken token,LaboratorySupplementQueue? supplements=null)
    {
        LastUsage=new(0,0);
        var tools=Definitions();var messages=new List<object>();
        var systemMessage=context.FirstOrDefault(message=>message.role=="system");
        if(systemMessage!=null)messages.Add(new {systemMessage.role,systemMessage.content});
        foreach(var message in context.Where(message=>message.role!="system").TakeLast(8))messages.Add(new {message.role,message.content});
        var access=workspace.RestrictToWorkspace?"Ограничение папкой ВКЛЮЧЕНО: run_process разрешает только python, py, dotnet, node и .exe внутри проекта; cmd.exe, powershell.exe, uv, pip и другие программы блокируются независимо от полного доступа. Отключить ограничение может только пользователь.":"Ограничение папкой ВЫКЛЮЧЕНО: программы из PATH и абсолютные пути доступны в пределах прав Windows.";
        var safety=$"# Лаборатория BrainBox\nРабочая папка: {workspace.RootPath}. Для реальных действий вызывай инструменты; не выдавай текст за созданный файл. Проверяй зависимости и версии до установки. При несовместимости интерпретатора или пакета рассмотри другую установленную версию, менеджер версий и изолированное окружение вместо повторения той же установки. После устранения препятствия вернись к основной задаче. Проверяй stdout, stderr, код завершения и конечный результат. Для фоновых команд используй process_status и process_output до завершения; STARTED не означает успешную установку. {access} {(FullAccessEnabled?"Полный доступ ВКЛЮЧЁН: подтверждение запуска не требуется, остальные ограничения действуют.":"Полный доступ ВЫКЛЮЧЕН: каждый запуск требует подтверждения пользователя.")}";
        var passport=await LaboratoryEnvironmentPassport.CreateAsync(token);
        safety+="\n\n"+passport.Text;
        LaboratoryDiagnostics.Log($"agent environment passport: {passport.Diagnostic}");
        LaboratoryDiagnostics.Log($"agent access: restrict_to_workspace={workspace.RestrictToWorkspace}, full_access={FullAccessEnabled}, root={workspace.RootPath}, tools={string.Join(',',ToolNameList)}");
        if(messages.FirstOrDefault() is { } first&&first.GetType().GetProperty("role")!=null&&context.FirstOrDefault()?.role=="system")messages[0]=new {role="system",content=safety.Trim()+"\n\n"+context[0].content};else messages.Insert(0,new {role="system",content=safety.Trim()});
        var final=new StringBuilder();var usedTools=false;var forcedRetry=false;var lengthRecoveryUsed=false;var modelName=CurrentModelName;var requestId=Guid.NewGuid();
        var latestUserRequest=context.LastOrDefault(message=>message.role=="user")?.content??string.Empty;
        var taskGuard=new LaboratoryTaskGuard(latestUserRequest);
        var actionMonitor=new LaboratoryActionMonitor();
        var recentTurns=new Queue<(List<object> Messages,List<string> Outcomes)>();var priorOutcomes=new Queue<string>();object? memoryMessage=null;
        LaboratoryDiagnostics.Log($"request started: model={modelName}, max_tokens={server.GetLaboratoryMaxTokens(messages,tools)}, context_messages={messages.Count}, source_context_messages={context.Count}, mutation_required={taskGuard.RequiresMutation}");
        void ApplySupplements()
        {
            if(supplements==null)return;
            foreach(var supplement in supplements.TakeAll())
            {
                messages.Add(new {role="user",content=supplement});
                LaboratoryDiagnostics.Log($"task supplement accepted: chars={supplement.Length}");
            }
        }
        long step=0;
        while(true)
        {
            ApplySupplements();
            token.ThrowIfCancellationRequested();step++;
            StatusChanged?.Invoke(this,ThinkingStatus);
            var clock=Stopwatch.StartNew();
            var toolRequired=!usedTools;
            var turnContext=messages.ToArray();
            var turnMaxTokens=server.GetLaboratoryMaxTokens(turnContext,tools);
            if(turnMaxTokens<256)throw new LaboratoryGenerationLimitException(AppText.Pick("Контекст лаборатории заполнен. Начните новое задание или увеличьте контекст модели.","The development context is full. Start a new task or increase the model context."));
            ToolChatResult response;
            try{response=await server.ToolChatAsync(turnContext,tools,toolRequired,token,turnMaxTokens);}
            catch(ToolArgumentParseException error){LogToolArgumentParseFailure(modelName,step,clock.Elapsed,error);throw;}
            catch(Exception error){LaboratoryDiagnostics.Log($"model turn {step} failed after {clock.Elapsed.TotalSeconds:0.0}s: {error.GetType().Name}: {error.Message}");throw;}
            LaboratoryDiagnostics.Log($"model turn {step}: model={modelName}, max_tokens={turnMaxTokens}, elapsed={clock.Elapsed.TotalSeconds:0.0}s, finish={response.FinishReason??"null"}, prompt_tokens={response.PromptTokens?.ToString()??"null"}, completion_tokens={response.CompletionTokens?.ToString()??"null"}, tool_calls={response.ToolCalls.Count}, content_chars={response.Content.Length}");
            LastUsage=new(LastUsage.InputTokens+(response.PromptTokens??0),LastUsage.OutputTokens+(response.CompletionTokens??0));
            if(supplements?.HasPending==true)
            {
                LaboratoryDiagnostics.Log("model turn result superseded by a user intervention before tool execution");
                continue;
            }
            if(string.Equals(response.FinishReason,"length",StringComparison.OrdinalIgnoreCase))
            {
                if(LaboratoryToolRecovery.ShouldRetry(response.FinishReason,response.ToolCalls.Count,toolRequired,lengthRecoveryUsed))
                {
                    lengthRecoveryUsed=true;
                    LaboratoryDiagnostics.Log($"tool recovery started: model={modelName}, max_tokens={turnMaxTokens}, reason=length, tool_calls=0");
                    var recoveryContext=turnContext.Append(new {role="user",content=LaboratoryToolRecovery.ImmediateToolInstruction}).ToArray();
                    var recoveryMaxTokens=server.GetLaboratoryMaxTokens(recoveryContext,tools);
                    if(recoveryMaxTokens<256)throw new LaboratoryGenerationLimitException(AppText.Pick("Недостаточно места в контексте для повторной попытки вызова инструмента.","Not enough context space for a tool retry."));
                    var recoveryClock=Stopwatch.StartNew();
                    ToolChatResult recovery;
                    try{recovery=await server.ToolChatAsync(recoveryContext,tools,true,token,recoveryMaxTokens);}
                    catch(ToolArgumentParseException error){LogToolArgumentParseFailure(modelName,step,recoveryClock.Elapsed,error,"tool recovery");throw;}
                    catch(Exception error){LaboratoryDiagnostics.Log($"tool recovery failed after {recoveryClock.Elapsed.TotalSeconds:0.0}s: {error.GetType().Name}: {error.Message}");throw;}
                    LaboratoryDiagnostics.Log($"tool recovery result: model={modelName}, max_tokens={recoveryMaxTokens}, elapsed={recoveryClock.Elapsed.TotalSeconds:0.0}s, finish={recovery.FinishReason??"null"}, tool_calls={recovery.ToolCalls.Count}, prompt_tokens={recovery.PromptTokens?.ToString()??"null"}, completion_tokens={recovery.CompletionTokens?.ToString()??"null"}");
                    LastUsage=new(LastUsage.InputTokens+(recovery.PromptTokens??0),LastUsage.OutputTokens+(recovery.CompletionTokens??0));
                    if(string.Equals(recovery.FinishReason,"length",StringComparison.OrdinalIgnoreCase)||recovery.ToolCalls.Count==0)
                        throw new LaboratoryGenerationLimitException(LaboratoryToolRecovery.RetryFailureMessage);
                    response=recovery;
                }
                else
                    throw new LaboratoryGenerationLimitException(response.ToolCalls.Count>0?AppText.Pick("Модель достигла лимита выходных токенов при формировании вызова инструмента. Операция не выполнена, чтобы не использовать неполные аргументы.","The model reached the output token limit while forming a tool call. The operation was skipped to avoid incomplete arguments."):AppText.Pick("Модель достигла лимита выходных токенов до завершения ответа лаборатории.","The model reached the output token limit before completing the laboratory response."));
            }
            if(supplements?.HasPending==true)
            {
                LaboratoryDiagnostics.Log("recovery result superseded by a user intervention before tool execution");
                continue;
            }
            if(response.ToolCalls.Count==0)
            {
                messages.Add(response.Message);
                if(!usedTools&&!forcedRetry){forcedRetry=true;messages.Add(new{role="user",content="Ты находишься в режиме лаборатории. Не выводи код в чат. Выполни запрос реальным вызовом одного или нескольких доступных инструментов, затем сообщи результат."});continue;}
                StatusChanged?.Invoke(this,AppText.StatusIdle);if(!usedTools)return AppText.Pick("[Модель не вызвала инструменты. Файлы проекта не изменены.]","[The model did not call any tools. Project files were not modified.]");
                var decision=taskGuard.EvaluateText(response.Content);
                if(decision==LaboratoryCompletionDecision.RetryForMutation)
                {
                    LaboratoryDiagnostics.Log("agent correction issued: mutation requested, but only read-only tools completed");
                    messages.Add(new{role="user",content="Пока выполнено только чтение; изменение файла ещё не подтверждено. Если изменение действительно требуется, самостоятельно выбери подходящий файловый инструмент и выполни операцию. Если изменение невозможно или уже не требуется, прямо объясни это. Не утверждай, что файл изменён, без успешного результата инструмента."});
                    continue;
                }
                if(decision!=LaboratoryCompletionDecision.Accept)
                {
                    LaboratoryDiagnostics.Log($"agent completed without confirmed mutation: decision={decision}, failed_mutation={taskGuard.FailedMutation}, correction_issued={taskGuard.CorrectionIssued}");
                    return taskGuard.FormatFactualResult(decision,response.Content);
                }
                LaboratoryDiagnostics.Log($"agent completed: reason={(taskGuard.SuccessfulMutation?"successful_mutation":"read_only")}, used_tools={usedTools}");
                if(!string.IsNullOrWhiteSpace(response.Content))final.Append(response.Content);return final.Length==0?"[Работа с файлами завершена.]":final.ToString();
            }
            usedTools=true;
            var completedToolResults=new List<object>();var completedSummary=new List<string>();var memoryOutcomes=new List<string>();var progressWarnings=new List<string>();var interrupted=false;
            foreach(var call in response.ToolCalls)
            {
                var target=LaboratoryWorkspace.DescribeTarget(call.Arguments);var correlationId=Guid.NewGuid();
                LaboratoryDiagnostics.Log($"tool requested: name={call.Name}, target={target}, argument_chars={call.Arguments.GetRawText().Length}");
                workspace.RecordOperation(new LaboratoryOperation{CorrelationId=correlationId,RequestId=requestId,Actor=ModelName,ModelName=modelName,Tool=call.Name,Status="Requested",Target=target,Parameters=call.Arguments.GetRawText(),Result="Запрос"});
                StatusChanged?.Invoke(this,OperationStatus(call.Name));
                if(call.Name=="run_process")processRunner.SetRootPath(workspace.RootPath);
                LaboratoryToolResult result;
                try{result=call.Name switch {"run_process"=>await processRunner.RunAsync(call.Arguments,ExecutionApprovalAsync,token,FullAccessEnabled,workspace.RestrictToWorkspace),"process_status"=>processRunner.Status(call.Arguments),"process_output"=>processRunner.Output(call.Arguments),"process_stdin"=>await processRunner.WriteStdinAsync(call.Arguments,token),"stop_process"=>await processRunner.StopAsync(call.Arguments),_=>workspace.Execute(call.Name,call.Arguments)};}
                catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
                catch(Exception error){result=new LaboratoryToolResult($"ERROR: {error.Message}",target,IsError:true,Status:"Failed");}
                LaboratoryDiagnostics.Log($"tool completed: name={call.Name}, target={result.Target}, error={result.IsError}, result_chars={result.Text.Length}");
                var repetitionWarning=actionMonitor.Observe(call.Name,call.Arguments.GetRawText(),result.Text,result.IsError);
                if(repetitionWarning!=null){LaboratoryDiagnostics.Log($"agent progress warning: {repetitionWarning}");progressWarnings.Add(repetitionWarning);}
                taskGuard.RecordToolResult(call.Name,result.IsError,result.Text);
                workspace.RecordOperation(new LaboratoryOperation{CorrelationId=correlationId,RequestId=requestId,Actor="BrainBox",ModelName=modelName,Tool=call.Name,Status=result.Status??(result.IsError?"Failed":"Succeeded"),Target=result.Target,Parameters=call.Arguments.GetRawText(),Result=result.Text,Before=result.Before,After=result.After,IsError=result.IsError});
                var contextResult=result.Text.Length<=12_000?result.Text:result.Text[..6_000]+"\n[... середина вывода опущена; полная запись в журнале и файлах вывода ...]\n"+result.Text[^6_000..];
                if(result.Text.Length>12_000)LaboratoryDiagnostics.Log($"tool result truncated for model: name={call.Name}, original_chars={result.Text.Length}, sent_chars={contextResult.Length}, correlation={correlationId}");
                completedToolResults.Add(new {role="tool",tool_call_id=call.Id,content=contextResult});
                completedSummary.Add($"{call.Name}: {contextResult}");
                memoryOutcomes.Add($"{call.Name}: {(result.IsError?"ошибка":"успех")}; цель={result.Target}; {(result.IsError?result.Text[^Math.Min(120,result.Text.Length)..].Replace('\n',' '):string.Empty)}");
                token.ThrowIfCancellationRequested();
                StatusChanged?.Invoke(this,ThinkingStatus);
                if(supplements?.HasPending==true){interrupted=true;break;}
            }
            if(interrupted)
            {
                // The assistant tool_calls message is deliberately not retained: it may contain calls never started.
                messages.Add(new {role="user",content="Системная заметка: до вмешательства пользователя завершены операции:\n"+string.Join("\n",completedSummary)+"\nНовые вызовы инструментов из предыдущего ответа не запускались."});
                LaboratoryDiagnostics.Log($"tool turn safely interrupted after {completedToolResults.Count} completed operation(s)");
                continue;
            }
            var turnMessages=new List<object>{response.Message};turnMessages.AddRange(completedToolResults);
            if(progressWarnings.Count>0){turnMessages.Add(new {role="user",content="Диагностика BrainBox: несколько одинаковых результатов без видимого продвижения. Проверь первопричину и пересмотри стратегию, если повтор не является необходимым ожиданием или проверкой. " + string.Join(" ",progressWarnings)});LaboratoryDiagnostics.Log($"agent progress notice sent: count={progressWarnings.Count}");}
            messages.AddRange(turnMessages);recentTurns.Enqueue((turnMessages,memoryOutcomes));
            if(recentTurns.Count>4)
            {
                var old=recentTurns.Dequeue();foreach(var item in old.Messages){var index=messages.FindIndex(message=>ReferenceEquals(message,item));if(index>=0)messages.RemoveAt(index);}
                foreach(var outcome in old.Outcomes.Take(4)){priorOutcomes.Enqueue(outcome.Length>220?outcome[..220]:outcome);while(priorOutcomes.Count>20)priorOutcomes.Dequeue();}
                if(memoryMessage!=null)messages.Remove(memoryMessage);
                memoryMessage=new {role="user",content="Краткая память предыдущих действий; подробные результаты смотри в журнале и файлах вывода:\n"+string.Join("\n",priorOutcomes)};
                messages.Add(memoryMessage);
                LaboratoryDiagnostics.Log($"agent context compacted: kept_turns={recentTurns.Count}, summary_items={priorOutcomes.Count}");
            }
        }
    }
    static void LogToolArgumentParseFailure(string modelName,long step,TimeSpan elapsed,ToolArgumentParseException error,string phase="model turn")
        =>LaboratoryDiagnostics.Log($"{phase} {step} invalid tool arguments: model={modelName}, max_tokens={error.MaxTokens}, elapsed={elapsed.TotalSeconds:0.0}s, finish={error.FinishReason??"null"}, prompt_tokens={error.PromptTokens?.ToString()??"null"}, completion_tokens={error.CompletionTokens?.ToString()??"null"}, tool_calls={error.ToolCallCount}, tool={error.ToolName}, arguments_length={error.ArgumentsLength}, parser={error.ParserErrorType}, line={error.LineNumber?.ToString()??"null"}, byte_position={error.BytePosition?.ToString()??"null"}, safe_fragment={error.SafeArgumentsFragment}");
    static string OperationStatus(string tool)=>tool switch{"list_files"=>AppText.Pick("Разработка: просмотр файлов","Dev: listing files"),"read_file"=>AppText.Pick("Разработка: чтение файла","Dev: reading file"),"write_file"=>AppText.Pick("Разработка: создание файла","Dev: creating file"),"replace_text" or "replace_file"=>AppText.Pick("Разработка: изменение файла","Dev: editing file"),"delete_file"=>AppText.Pick("Разработка: удаление файла","Dev: deleting file"),"move_file"=>AppText.Pick("Разработка: перемещение файла","Dev: moving file"),"create_directory"=>AppText.Pick("Разработка: создание папки","Dev: creating folder"),"run_process"=>AppText.Pick("Разработка: выполнение программы","Dev: running program"),_=>AppText.Pick("Разработка: работа с файлами","Dev: working with files")};
    static IReadOnlyList<object> Definitions()=>new object[]{
        Tool("list_files","Показывает дерево файлов и каталогов проекта. Ничего не изменяет.",new {type="object",properties=new { },additionalProperties=false}),
        Tool("read_file","Читает существующий текстовый файл UTF-8. Ничего не изменяет.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("write_file","Создаёт новый текстовый файл. Не перезаписывает существующий файл; для него используй replace_text или replace_file.",new {type="object",properties=new {path=new {type="string"},content=new {type="string"}},required=new[]{"path","content"},additionalProperties=false}),
        Tool("replace_text","Изменяет существующий файл, заменяя ровно одно точное вхождение old_text на new_text. Подходит для небольшого локального исправления.",new {type="object",properties=new {path=new {type="string"},old_text=new {type="string"},new_text=new {type="string"}},required=new[]{"path","old_text","new_text"},additionalProperties=false}),
        Tool("replace_file","Полностью заменяет содержимое существующего текстового файла. Используй для нескольких связанных или крупных изменений.",new {type="object",properties=new {path=new {type="string"},content=new {type="string"}},required=new[]{"path","content"},additionalProperties=false}),
        Tool("delete_file","Безвозвратно удаляет файл внутри проекта.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("move_file","Перемещает или переименовывает файл. Не перезаписывает назначение; целевой каталог должен существовать.",new {type="object",properties=new {source_path=new {type="string"},destination_path=new {type="string"}},required=new[]{"source_path","destination_path"},additionalProperties=false}),
        Tool("create_directory","Создаёт каталог и отсутствующие родительские каталоги внутри проекта.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("find_files","Ищет файлы по имени или части имени внутри проекта. Ничего не изменяет.",new {type="object",properties=new {pattern=new {type="string"},path=new {type="string"}},required=new[]{"pattern"},additionalProperties=false}),
        Tool("search_text","Ищет текст в исходных файлах проекта и возвращает строки с номерами.",new {type="object",properties=new {query=new {type="string"},path=new {type="string"}},required=new[]{"query"},additionalProperties=false}),
        Tool("file_info","Возвращает размер, расширение и дату изменения файла.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("compare_files","Сравнивает два текстовых файла и возвращает краткий diff.",new {type="object",properties=new {left_path=new {type="string"},right_path=new {type="string"}},required=new[]{"left_path","right_path"},additionalProperties=false}),
        Tool("read_lines","Читает диапазон строк текстового файла.",new {type="object",properties=new {path=new {type="string"},start_line=new {type="integer"},count=new {type="integer"}},required=new[]{"path"},additionalProperties=false}),
        Tool("binary_info","Размер и первые байты бинарного файла, без загрузки содержимого.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("copy_path","Копирует файл или каталог; целевой путь не должен существовать.",new {type="object",properties=new {source_path=new {type="string"},destination_path=new {type="string"}},required=new[]{"source_path","destination_path"},additionalProperties=false}),
        Tool("move_path","Перемещает файл или каталог.",new {type="object",properties=new {source_path=new {type="string"},destination_path=new {type="string"}},required=new[]{"source_path","destination_path"},additionalProperties=false}),
        Tool("delete_directory","Удаляет каталог со всем содержимым. Используй осторожно.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("apply_patch","Заменяет ровно одно вхождение контекста в существующем файле.",new {type="object",properties=new {path=new {type="string"},old_text=new {type="string"},new_text=new {type="string"}},required=new[]{"path","old_text","new_text"},additionalProperties=false}),
        Tool("process_status","Проверяет состояние процесса, запущенного лабораторией.",new {type="object",properties=new {pid=new {type="integer"}},required=new[]{"pid"},additionalProperties=false}),
        Tool("process_output","Читает новую порцию stdout и stderr фонового процесса.",new {type="object",properties=new {pid=new {type="integer"}},required=new[]{"pid"},additionalProperties=false}),
        Tool("process_stdin","Передаёт текст в stdin фонового процесса.",new {type="object",properties=new {pid=new {type="integer"},text=new {type="string"}},required=new[]{"pid","text"},additionalProperties=false}),
        Tool("stop_process","Останавливает запущенный лабораторией процесс.",new {type="object",properties=new {pid=new {type="integer"}},required=new[]{"pid"},additionalProperties=false}),
        Tool("run_process","Запускает команду. Для CMD используй executable=cmd.exe и arguments: /d /s /c и строка команды. Для PowerShell используй executable=powershell.exe и arguments: -NoProfile -Command и строка команды. При отключённом ограничении папкой доступны абсолютные пути и установленные программы. background=true возвращает PID; затем process_status, process_output, process_stdin, stop_process. Без полного доступа запуск подтверждается пользователем.",new {type="object",properties=new {executable=new {type="string"},arguments=new {type="array",items=new {type="string"}},working_directory=new {type="string"},timeout_seconds=new {type="integer"},background=new {type="boolean"},stdin=new {type="string"},environment=new {type="object",additionalProperties=new {type="string"}}},required=new[]{"executable"},additionalProperties=false}),
        Tool("tool_help","Получает встроенную справку для известной программы и команды без выполнения пользовательского задания. Укажи executable и при необходимости topic; если цель неизвестна, используй run_process с официальным ключом справки.",new {type="object",properties=new {executable=new {type="string"},topic=new {type="string"}},required=new[]{"executable"},additionalProperties=false}),
        Tool("python_environment","Управляет Python-окружением проекта через установленный uv. discover: список интерпретаторов; create: создать .venv [python_version]; install: установить packages в это окружение; check: проверить его интерпретатор; run: запустить arguments через его python. Все файлы окружения остаются внутри рабочей папки проекта.",new {type="object",properties=new {action=new {type="string",@enum=new[]{"discover","create","install","check","run"}},path=new {type="string"},python_version=new {type="string"},packages=new {type="array",items=new {type="string"}},arguments=new {type="array",items=new {type="string"}}},required=new[]{"action"},additionalProperties=false})};
    static object Tool(string name,string description,object parameters)=>new {type="function",function=new {name,description,parameters}};
}
