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
    public static string LogPath=>Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","laboratory.log");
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
    public string? Outcome { get; set; }
    public int? ExitCode { get; set; }
    public string? ResolvedPath { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? StandardOutputReference { get; set; }
    public string? StandardErrorReference { get; set; }
    public string? ErrorKind { get; set; }
    public bool? StateChanged { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }
    public bool IsError { get; set; }
    public string? DiagnosticStage { get; set; }
    public long AgentStep { get; set; }
    public Guid TurnId { get; set; }
    public int? ToolCallIndex { get; set; }
    public string? ToolCallId { get; set; }
    public int? ContextMessageCount { get; set; }
    public int? ToolDefinitionCount { get; set; }
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public int? MaxTokens { get; set; }
    public int? ToolCallCount { get; set; }
    public string? FinishReason { get; set; }
    public long? DurationMilliseconds { get; set; }
    public long? ExecutionDurationMilliseconds { get; set; }
    public string? MetricAvailability { get; set; }
    public string? ValidationStatus { get; set; }
    public string? PermissionStatus { get; set; }
    public string? FailurePhase { get; set; }
    public string? ExceptionType { get; set; }
    public int? ExceptionHResult { get; set; }
    public string? DiagnosticDetail { get; set; }
    public string? ResultSentToModel { get; set; }
    public bool? ResultTruncatedBeforeModel { get; set; }
    [JsonIgnore] public string Summary=>$"{Time:dd.MM.yyyy HH:mm:ss} | {(Actor=="Модель"?ModelName:Actor)} | {DiagnosticStage??Tool} | {Target} | {Short(Result)}";
    static string Short(string text)=>text.Length<=140?text:text[..140]+"…";
}

public sealed class LaboratoryWorkspace
{
    static readonly HashSet<string> AllowedExtensions=new(StringComparer.OrdinalIgnoreCase){".py",".txt",".md",".json",".cs",".xaml",".xml",".yml",".yaml",".js",".ts",".html",".css"};
    static readonly HashSet<string> OverviewServiceDirectories=new(StringComparer.OrdinalIgnoreCase){".git",".hg",".svn","site-packages",".venv","venv","env","node_modules","bin","obj","__pycache__",".pytest_cache",".mypy_cache",".ruff_cache",".tox",".next",".nuxt","build","dist","coverage","target"};
    public string RootPath { get; private set; }
    public string ProjectRootPath { get; private set; }
    public string WorkingDirectory { get; private set; }
    public string? EnvironmentRoot { get; private set; }
    public bool RestrictToWorkspace { get; set; } = true;
    public LaboratoryExecutionContext ExecutionContext(bool fullAccess=false)=>new LaboratoryExecutionContext(RootPath,ProjectRootPath,WorkingDirectory,EnvironmentRoot,RestrictToWorkspace,fullAccess).Normalize();
    public string ProjectName=>new DirectoryInfo(RootPath).Name;
    public ObservableCollection<LaboratoryOperation> Operations { get; }=new();
    LaboratoryHistoryStore history;
    public string? HistoryWarning { get; private set; }
    public event EventHandler? Changed;
    public LaboratoryWorkspace(string? rootPath=null,string? historyBase=null)
    {
        RootPath=rootPath??Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","Laboratory","Projects","Default");
        RootPath=Path.GetFullPath(RootPath);ProjectRootPath=RootPath;WorkingDirectory=ProjectRootPath;
        Directory.CreateDirectory(RootPath);EnsureNoReparsePoints(RootPath);
        var projectFile=Path.Combine(RootPath,"PROJECT.md");
        if(!File.Exists(projectFile))File.WriteAllText(projectFile,"# Экспериментальный проект\n\nРабочая область лаборатории BrainBox.\n");
        history=new LaboratoryHistoryStore(ProjectName,RootPath,historyBase);var loaded=history.Load();foreach(var operation in loaded.Operations)Operations.Add(operation);if(loaded.Warnings.Count>0)SetHistoryWarning(string.Join(" ",loaded.Warnings));RecoverInterruptedOperations();
    }
    public void SetRootPath(string path)
    {
        if(string.IsNullOrWhiteSpace(path))throw new ArgumentException("Рабочая папка не указана.",nameof(path));
        var full=Path.GetFullPath(path);Directory.CreateDirectory(full);
        RootPath=full;EnsureNoReparsePoints(RootPath);ProjectRootPath=RootPath;WorkingDirectory=ProjectRootPath;EnvironmentRoot=null;history=new LaboratoryHistoryStore(ProjectName,RootPath);
        Operations.Clear();HistoryWarning=null;var loaded=history.Load();foreach(var operation in loaded.Operations)Operations.Add(operation);
        if(loaded.Warnings.Count>0)SetHistoryWarning(string.Join(" ",loaded.Warnings));
        RecoverInterruptedOperations();Changed?.Invoke(this,EventArgs.Empty);
    }
    public void RecordOperation(LaboratoryOperation operation)
    {
        LaboratoryOperationDiagnostics.RedactSensitiveFields(operation);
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
    public IReadOnlyList<string> ListTree(string? relativePath=null)
    {
        var folderPath=string.IsNullOrWhiteSpace(relativePath)?".":relativePath;
        var folder=LaboratoryPathResolver.ResolveDirectory(folderPath,RootPath,ExecutionContext(),true);
        var result=new List<string>();var pending=new Stack<string>();pending.Push(folder);
        while(pending.Count>0&&result.Count<600)
        {
            var directory=pending.Pop();foreach(var path in Directory.EnumerateFileSystemEntries(directory).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))
            {
                var attributes=File.GetAttributes(path);if((attributes&FileAttributes.ReparsePoint)!=0)continue;var isDirectory=(attributes&FileAttributes.Directory)!=0;if(isDirectory&&DirectoryExclusion(path) is { } reason)
                {
                    
                    LaboratoryDiagnostics.Log($"filesystem traversal excluded: {path}; reason={reason}");continue;
                }
                result.Add(Path.GetRelativePath(folder,path)+(isDirectory?Path.DirectorySeparatorChar.ToString():""));if(isDirectory)pending.Push(path);if(result.Count>=600)break;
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
                "list_files"=>ListFiles(arguments),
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
                "apply_patch"=>ReplaceText(arguments),
                "tool_help" or "python_environment"=>new LaboratoryToolResult("This tool must run through the laboratory process dispatcher.",name,IsError:true,Status:"Blocked") {ExplicitOutcome=LaboratoryToolOutcome.Blocked},
                _=>new LaboratoryToolResult("ERROR: unsupported tool",".",IsError:true)
            };
            result=NormalizeResult(name,arguments,result);
            if(!result.IsError&&result.ResolvedPath is not null&&name is ("write_file" or "replace_text" or "replace_file" or "apply_patch" or "delete_file" or "move_file" or "create_directory" or "copy_path" or "move_path" or "delete_directory"))
                result=result with{Text=result.Text+"\nPATH: "+result.ResolvedPath};
            Changed?.Invoke(this,EventArgs.Empty);return result;
        }
        catch(DirectoryNotFoundException ex){return new LaboratoryToolResult($"ERROR: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}",TryTarget(arguments),IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound,ErrorKind=ex.GetType().Name,FailurePhase=name,ExceptionType=ex.GetType().FullName,ExceptionHResult=ex.HResult,DiagnosticDetail=ex.ToString()};}
        catch(FileNotFoundException ex){return new LaboratoryToolResult($"ERROR: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}",TryTarget(arguments),IsError:true,Status:"NotFound"){ExplicitOutcome=LaboratoryToolOutcome.NotFound,ErrorKind=ex.GetType().Name,FailurePhase=name,ExceptionType=ex.GetType().FullName,ExceptionHResult=ex.HResult,DiagnosticDetail=ex.ToString()};}
        catch(UnauthorizedAccessException ex){return new LaboratoryToolResult($"ERROR: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}",TryTarget(arguments),IsError:true,Status:"Blocked"){ExplicitOutcome=LaboratoryToolOutcome.Blocked,ErrorKind=ex.GetType().Name,FailurePhase=name,ExceptionType=ex.GetType().FullName,ExceptionHResult=ex.HResult,DiagnosticDetail=ex.ToString()};}
        catch(InvalidOperationException ex){var blocked=ex.Message.Contains("outside",StringComparison.OrdinalIgnoreCase)||ex.Message.Contains("restricted",StringComparison.OrdinalIgnoreCase)||ex.Message.Contains("symbolic",StringComparison.OrdinalIgnoreCase)||ex.Message.Contains("junction",StringComparison.OrdinalIgnoreCase)||ex.Message.Contains("extension",StringComparison.OrdinalIgnoreCase)||ex.Message.Contains("not allowed",StringComparison.OrdinalIgnoreCase);return new LaboratoryToolResult($"ERROR: {ex.Message}",TryTarget(arguments),IsError:true,Status:blocked?"Blocked":"InvalidArguments"){ExplicitOutcome=blocked?LaboratoryToolOutcome.Blocked:LaboratoryToolOutcome.InvalidArguments,ErrorKind=ex.GetType().Name,FailurePhase=name,ExceptionType=ex.GetType().FullName,ExceptionHResult=ex.HResult,DiagnosticDetail=ex.ToString()};}
        catch(Exception ex){return new LaboratoryToolResult($"ERROR: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}",TryTarget(arguments),IsError:true,Status:"Failed"){ExplicitOutcome=LaboratoryToolOutcome.Failed,ErrorKind=ex.GetType().Name,FailurePhase=name,ExceptionType=ex.GetType().FullName,ExceptionHResult=ex.HResult,DiagnosticDetail=ex.ToString()};}
    }
    static int NumberOption(JsonElement args,string key,int fallback,int min,int max)
        =>args.TryGetProperty(key,out var v)&&v.TryGetInt32(out int n)?Math.Clamp(n,min,max):fallback;
    static bool NameMatches(string name,string pattern)
        =>pattern.Contains('*')||pattern.Contains('?')
          ?System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern,name,true)
          :name.Contains(pattern,StringComparison.OrdinalIgnoreCase);
    ProjectExplorer Explorer(string root)=>new(root,DirectoryExclusion,RootPath);
    LaboratoryToolResult ListFiles(JsonElement args)
    {
        string path=OptionalString(args,"path")??".";if(string.IsNullOrWhiteSpace(path))path=".";
        var root=LaboratoryPathResolver.ResolveDirectory(path,RootPath,ExecutionContext(),true);
        int depth=NumberOption(args,"depth",DirectoryExclusion(root) is null?2:1,1,8);
        int offset=NumberOption(args,"offset",0,0,100000),limit=NumberOption(args,"limit",200,1,500);
        string? pattern=OptionalString(args,"pattern"),extension=OptionalString(args,"extension");
        var explorer=Explorer(root);
        var entries=explorer.Entries(depth).Where(e=>
            (string.IsNullOrEmpty(pattern)||NameMatches(Path.GetFileName(e.FullPath),pattern))&&
            (string.IsNullOrEmpty(extension)||(!e.Directory&&Path.GetExtension(e.FullPath).Equals(extension.StartsWith('.')?extension:"."+extension,StringComparison.OrdinalIgnoreCase))))
            .Select(e=>Path.GetRelativePath(RootPath,e.FullPath)+(e.Directory?Path.DirectorySeparatorChar.ToString():""));
        return new(JsonSerializer.Serialize(explorer.Page(entries,offset,limit),ToolResultDelivery.TextJson),path);
    }
    public async Task<LaboratoryToolResult> ExecuteAsync(string name,JsonElement arguments,LaboratoryProcessRunner runner,Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? approval,CancellationToken token,bool fullAccess=false)
    {
        if(name is not ("tool_help" or "python_environment"))return Execute(name,arguments);
        var context=ExecutionContext(fullAccess);(string Executable,string[] Arguments,string WorkingDirectory,int TimeoutSeconds,string? EnvironmentPath,LaboratoryToolResult? Error) command;
        try{command=BuildUtilityCommand(name,arguments,context);}
        catch(Exception error){return new LaboratoryToolResult($"ERROR: {error.Message}",TryTarget(arguments),IsError:true,Status:"InvalidArguments"){ExplicitOutcome=LaboratoryToolOutcome.InvalidArguments};}
        if(command.Error is not null)return command.Error with{ResolvedPath=command.Error.ResolvedPath??command.EnvironmentPath,WorkingDirectory=command.WorkingDirectory};
        if(name=="python_environment")
        {
            try{var projectInput=OptionalString(arguments,"project_path");ProjectRootPath=LaboratoryPathResolver.ResolveDirectory(string.IsNullOrWhiteSpace(projectInput)?".":projectInput,context.WorkspaceRoot,context,true);WorkingDirectory=command.WorkingDirectory;EnvironmentRoot=command.EnvironmentPath;context=ExecutionContext(fullAccess);}
            catch(Exception error){return new LaboratoryToolResult($"ERROR: {error.Message}",OptionalString(arguments,"project_path")??".",IsError:true,Status:"Blocked"){ExplicitOutcome=LaboratoryToolOutcome.Blocked};}
        }
        using var request=JsonDocument.Parse(JsonSerializer.Serialize(new{executable=command.Executable,arguments=command.Arguments,working_directory=command.WorkingDirectory,timeout_seconds=command.TimeoutSeconds}));
        var checkingExisting=name=="python_environment"&&OptionalString(arguments,"action")=="create"&&command.EnvironmentPath is not null&&File.Exists(Path.Combine(command.EnvironmentPath,"Scripts","python.exe"));
        var result=await runner.RunAsync(request.RootElement,approval,token,fullAccess,context.RestrictToWorkspace,context,
            name=="python_environment"&&Path.IsPathRooted(command.Executable)?command.Executable:null).ConfigureAwait(false);
        if(checkingExisting&&!result.IsError&&result.ExitCode==0)
        {
            var actual=result.StandardOutput?.Trim();
            var requested=OptionalString(arguments,"python_version");
            if(string.IsNullOrWhiteSpace(actual)||!Version.TryParse(actual,out var actualVersion))
                return result with{Text="ERROR: could not determine the existing environment's Python version. No files changed.",IsError=true,Status="Failed",ExplicitOutcome=LaboratoryToolOutcome.Failed,StateChanged=false,FailurePhase="version_check"};
            var matches=string.IsNullOrWhiteSpace(requested)||PythonVersionMatches(actualVersion,requested);
            var detail=$"ENVIRONMENT: {command.EnvironmentPath}\nREQUESTED_VERSION: {requested??"(any)"}\nACTUAL_VERSION: {actual}";
            return result with{Text=matches?$"Project virtual environment already exists; no files changed.\n{detail}":$"ERROR: existing environment uses a different Python version. No files changed. Choose a different environment_path or explicitly remove the old environment yourself.\n{detail}",Target=command.EnvironmentPath!,ResolvedPath=command.EnvironmentPath,WorkingDirectory=command.WorkingDirectory,IsError=!matches,Status=matches?"AlreadyExists":"VersionMismatch",ExplicitOutcome=matches?LaboratoryToolOutcome.AlreadyExists:LaboratoryToolOutcome.Failed,PythonVersion=actualVersion.ToString(),PythonInterpreter=Path.Combine(command.EnvironmentPath!,"Scripts","python.exe"),StateChanged=false,ErrorKind=matches?null:"python_version_mismatch",FailurePhase=matches?null:"version_check"};
        }
        var output=name=="tool_help"?FormatToolHelpResult(command.Executable,result):
            $"PROJECT: {ProjectRootPath}\nENVIRONMENT: {command.EnvironmentPath}\nINTERPRETER: {Path.Combine(command.EnvironmentPath??"", "Scripts", "python.exe")}\n"+result.Text;
        if(name=="python_environment"&&OptionalString(arguments,"action")=="discover"&&Directory.Exists(ProjectRootPath))
            output=DiscoverEnvironments(ProjectRootPath)+"\n"+output;
        var outcome=result.Outcome;bool? changed=result.StateChanged;
        if(!result.IsError&&result.ExitCode==0)
        {
            if(name=="tool_help"||OptionalString(arguments,"action") is "discover" or "check") {outcome=LaboratoryToolOutcome.SuccessUnchanged;changed=false;}
            else if(OptionalString(arguments,"action")=="create")
            {
                var python=command.EnvironmentPath is null?null:Path.Combine(command.EnvironmentPath,"Scripts","python.exe");
                if(python is null||!File.Exists(python))return new LaboratoryToolResult("ERROR: uv exited successfully but the expected project interpreter was not created.",command.EnvironmentPath??result.Target,IsError:true,Status:"Failed"){ExitCode=result.ExitCode,ResolvedPath=python,WorkingDirectory=command.WorkingDirectory,ExplicitOutcome=LaboratoryToolOutcome.Failed};
                outcome=LaboratoryToolOutcome.SuccessChanged;changed=true;
            }
            else if(OptionalString(arguments,"action")=="install") {outcome=LaboratoryToolOutcome.Success;changed=null;}
        }
        string? actualPythonVersion=null,actualPythonInterpreter=null;
        Dictionary<string,string>? actualPackages=null;
        if(name=="python_environment"&&OptionalString(arguments,"action")=="create"&&changed==true&&command.EnvironmentPath!=null)
            actualPythonInterpreter=Path.Combine(command.EnvironmentPath,"Scripts","python.exe");
        if(name=="python_environment"&&OptionalString(arguments,"action")=="check"&&!result.IsError&&result.ExitCode==0&&result.StandardOutput!=null)
        {
            actualPackages=new(StringComparer.OrdinalIgnoreCase);
            foreach(var line in result.StandardOutput.Split('\n').Select(x=>x.TrimEnd('\r')))
            {
                if(line.StartsWith("EXECUTABLE=",StringComparison.Ordinal))actualPythonInterpreter=line[11..];
                else if(line.StartsWith("VERSION=",StringComparison.Ordinal))
                {
                    var first=line[8..].Split(' ')[0];
                    if(Version.TryParse(first,out var parsed))actualPythonVersion=parsed.ToString();
                }
                else if(line.StartsWith("PACKAGE=",StringComparison.Ordinal))
                {
                    var entry=line[8..];int separator=entry.IndexOf("==",StringComparison.Ordinal);
                    if(separator>0)actualPackages[entry[..separator]]=entry[(separator+2)..];
                }
            }
        }
        return result with{Text=output,Target=command.EnvironmentPath??result.Target,ResolvedPath=command.EnvironmentPath??result.ResolvedPath,WorkingDirectory=command.WorkingDirectory,ExplicitOutcome=outcome,StateChanged=changed,PythonVersion=actualPythonVersion,PythonInterpreter=actualPythonInterpreter,PythonPackages=actualPackages};
    }
    static string DiscoverEnvironments(string project)
    {
        var lines=new List<string>();
        IEnumerable<string> Children(string path)
        {
            try{return Directory.GetDirectories(path).Where(p=>(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0).Take(300).ToArray();}
            catch(IOException){return Array.Empty<string>();}
            catch(UnauthorizedAccessException){return Array.Empty<string>();}
        }
        var children=Children(project).ToArray();
        foreach(var candidate in children.Concat(children.Where(p=>!Path.GetFileName(p).StartsWith(".")&&Path.GetFileName(p) is not ("node_modules" or "venv" or "bin" or "obj" or "build" or "dist")).SelectMany(Children)).Distinct())
        {
            var cfg=Path.Combine(candidate,"pyvenv.cfg");
            if(!File.Exists(cfg))continue;
            try
            {
                var version=File.ReadLines(cfg).Take(30).FirstOrDefault(l=>l.TrimStart().StartsWith("version",StringComparison.OrdinalIgnoreCase))?.Split('=',2).Last().Trim()??"unknown";
                var interpreter=Path.Combine(candidate,"Scripts","python.exe");
                lines.Add($"ENV_FOUND: {candidate}; declared_version={version}; interpreter={interpreter}; interpreter_exists={File.Exists(interpreter)}; use action=check to verify actual version");
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return lines.Count==0?"No virtual environments found in the project or its immediate children.":string.Join("\n",lines);
    }
    (string Executable,string[] Arguments,string WorkingDirectory,int TimeoutSeconds,string? EnvironmentPath,LaboratoryToolResult? Error) BuildUtilityCommand(string name,JsonElement args,LaboratoryExecutionContext context)
    {
        if(name=="tool_help")
        {
            var helpExecutable=Required(args,"executable");var topic=OptionalString(args,"topic");
            var known=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["uv"]=topic is null?["--help"]:[topic,"--help"],["pip"]=topic is null?["--help"]:[topic,"--help"],
                ["python"]=["--help"],["py"]=["--help"],["node"]=["--help"],
                ["npm"]=topic is null?["help"]:["help",topic],["dotnet"]=topic is null?["--help"]:[topic,"--help"],
                ["git"]=topic is null?["--help"]:[topic,"--help"],["curl"]=["--help"],["tar"]=["--help"],
                ["cmd"]=["/?"],["powershell"]=["-NoProfile","-Command","Get-Help "+(topic??"about_PowerShell")+" -ErrorAction SilentlyContinue | Out-String"]
            };
            if(!known.TryGetValue(helpExecutable,out var helpArgs)&&!known.TryGetValue(Path.GetFileNameWithoutExtension(helpExecutable),out helpArgs))return ("",[],context.WorkingDirectory,8,null,new LaboratoryToolResult($"Unsupported help target '{helpExecutable}'. Use run_process with the program's documented help switch.",helpExecutable,IsError:true,Status:"Blocked"){ExplicitOutcome=LaboratoryToolOutcome.Blocked});
            return (helpExecutable,helpArgs,context.WorkingDirectory,8,null,null);
        }
        var action=Required(args,"action");var projectInput=OptionalString(args,"project_path");if(string.IsNullOrWhiteSpace(projectInput))projectInput=".";
        string project;string environment;string cwd;
        try
        {
            project=LaboratoryPathResolver.ResolveDirectory(projectInput,context.WorkspaceRoot,context,true);
            var environmentInput=OptionalString(args,"environment_path");if(string.IsNullOrWhiteSpace(environmentInput))environmentInput=OptionalString(args,"path");if(string.IsNullOrWhiteSpace(environmentInput))environmentInput=Path.Combine(project,".venv");
            environment=LaboratoryPathResolver.Resolve(environmentInput,project,context.WorkspaceRoot,context.RestrictToWorkspace);
            var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
            if(context.RestrictToWorkspace&&!LaboratoryPathResolver.IsWithin(environment,project,comparison))throw new InvalidOperationException("environment_path must stay inside the project root");
            var requestedCwd=OptionalString(args,"working_directory");cwd=LaboratoryPathResolver.ResolveDirectory(string.IsNullOrWhiteSpace(requestedCwd)?project:requestedCwd,project,context,true);
        }
        catch(Exception error){return ("",[],context.WorkingDirectory,1,null,new LaboratoryToolResult($"ERROR: {error.Message}",projectInput,IsError:true,Status:"Blocked"));}
        var python=Path.Combine(environment,"Scripts","python.exe");var version=OptionalString(args,"python_version");var timeout=OptionalPositive(args,"timeout_seconds",600);
        string executable;string[] commandArgs;
        switch(action)
        {
            case "discover":executable="uv";commandArgs=["python","list","--only-installed"];break;
            case "create":
                if(File.Exists(python))return (python,["-c","import sys; print('.'.join(map(str, sys.version_info[:3])))"],cwd,timeout,environment,null);
                executable="uv";commandArgs=string.IsNullOrWhiteSpace(version)?["venv",environment]:["venv","--python",version,environment];break;
            case "install":
                if(!File.Exists(python))return ("",[],cwd,timeout,environment,new LaboratoryToolResult("ERROR: project environment is missing; call action=create first",environment,IsError:true,Status:"NotFound"));
                var packages=ReadStringArray(args,"packages");if(packages.Length==0)return ("",[],cwd,timeout,environment,new LaboratoryToolResult("ERROR: packages must contain at least one package",environment,IsError:true,Status:"InvalidArguments"));
                executable="uv";commandArgs=["pip","install","--python",python,..packages];break;
            case "check":
                if(!File.Exists(python))return ("",[],cwd,timeout,environment,new LaboratoryToolResult("ERROR: project environment not found",environment,IsError:true,Status:"NotFound"));
                executable=python;commandArgs=["-c","import os,sys,importlib.metadata as m\nprint('EXECUTABLE='+sys.executable)\nprint('VERSION='+sys.version)\nprint('CWD='+os.getcwd())\nfor name in sys.argv[1:]:\n try: print('PACKAGE='+name+'=='+m.version(name))\n except m.PackageNotFoundError: print('PACKAGE='+name+' (not installed)')",..ReadStringArray(args,"packages")];break;
            case "run":
                if(!File.Exists(python))return ("",[],cwd,timeout,environment,new LaboratoryToolResult("ERROR: project environment not found",environment,IsError:true,Status:"NotFound"));
                executable=python;commandArgs=ReadStringArray(args,"arguments");if(commandArgs.Length==0)return ("",[],cwd,timeout,environment,new LaboratoryToolResult("ERROR: arguments must contain a Python script or command",environment,IsError:true,Status:"InvalidArguments"));break;
            default:return ("",[],cwd,timeout,environment,new LaboratoryToolResult("ERROR: action must be discover, create, install, check or run",action,IsError:true,Status:"InvalidArguments"));
        }
        return (executable,commandArgs,cwd,timeout,environment,null);
    }
    static bool PythonVersionMatches(Version actual,string requested)
    {
        var parts=requested.Trim().Split('.');
        if(parts.Length is <1 or >3||parts.Any(p=>!int.TryParse(p,out _)))return false;
        var values=new[]{actual.Major,actual.Minor,actual.Build};
        return parts.Select((p,i)=>int.Parse(p)==values[i]).All(match=>match);
    }
    static string FormatToolHelpResult(string executable,LaboratoryToolResult result)
        =>$"HELP_FOR: {executable}\n"+result.Text;
    LaboratoryToolResult NormalizeResult(string name,JsonElement args,LaboratoryToolResult result)
    {
        var resolved=ResolveTarget(args);
        if(result.IsError)
        {
            var status=result.Status??(result.Text.Contains("not found",StringComparison.OrdinalIgnoreCase)?"NotFound":result.Text.Contains("exists",StringComparison.OrdinalIgnoreCase)?"AlreadyExists":result.Text.Contains("outside",StringComparison.OrdinalIgnoreCase)||result.Text.Contains("blocked",StringComparison.OrdinalIgnoreCase)||result.Text.Contains("too large",StringComparison.OrdinalIgnoreCase)?"Blocked":result.Text.Contains("must ",StringComparison.OrdinalIgnoreCase)||result.Text.Contains("required",StringComparison.OrdinalIgnoreCase)?"InvalidArguments":"Failed");
            var outcome=result.ExplicitOutcome??(Enum.TryParse<LaboratoryToolOutcome>(status,true,out var parsed)?parsed:LaboratoryToolOutcome.Failed);
            return result with{Status=status,ExplicitOutcome=outcome,ErrorKind=result.ErrorKind??status.ToLowerInvariant(),ResolvedPath=result.ResolvedPath??resolved,WorkingDirectory=result.WorkingDirectory??WorkingDirectory};
        }
        if(result.ExplicitOutcome.HasValue)return result with{ResolvedPath=result.ResolvedPath??resolved,WorkingDirectory=result.WorkingDirectory??WorkingDirectory};
        var mutation=name is "write_file" or "replace_text" or "replace_file" or "apply_patch" or "delete_file" or "move_file" or "create_directory" or "copy_path" or "move_path" or "delete_directory";
        if(result.Status=="AlreadyExists")return result with{ExplicitOutcome=LaboratoryToolOutcome.AlreadyExists,StateChanged=false,ResolvedPath=result.ResolvedPath??resolved,WorkingDirectory=result.WorkingDirectory??WorkingDirectory};
        if(result.Status=="Unchanged")return result with{ExplicitOutcome=LaboratoryToolOutcome.SuccessUnchanged,StateChanged=false,ResolvedPath=result.ResolvedPath??resolved,WorkingDirectory=result.WorkingDirectory??WorkingDirectory};
        if(!mutation)return result with{ExplicitOutcome=LaboratoryToolOutcome.SuccessUnchanged,StateChanged=false,ResolvedPath=resolved,WorkingDirectory=WorkingDirectory};
        var changed=result.Before is not null&&result.After is not null?result.Before!=result.After:result.Text.StartsWith("OK:",StringComparison.OrdinalIgnoreCase);
        return result with{Status=changed?"Succeeded":"Unchanged",ExplicitOutcome=changed?LaboratoryToolOutcome.SuccessChanged:LaboratoryToolOutcome.SuccessUnchanged,StateChanged=changed,ResolvedPath=resolved,WorkingDirectory=WorkingDirectory};
    }
    string? ResolveTarget(JsonElement args)
    {
        var path=OptionalString(args,"destination_path")??OptionalString(args,"path")??OptionalString(args,"left_path");
        if(path is null)return null;try{return SafeProjectPath(path);}catch{return null;}
    }
    static string? OptionalString(JsonElement args,string name)=>args.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    LaboratoryToolResult ReadFile(JsonElement args){var relative=Required(args,"path");var path=SafeFilePath(relative);if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);return new(SourceTextEdit.Read(path).Text,relative);}
    static string[] ReadStringArray(JsonElement args,string name)=>args.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.Array?value.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??string.Empty).ToArray():Array.Empty<string>();
    LaboratoryToolResult WriteFile(JsonElement args)
    {
        var relative=Required(args,"path");var content=Required(args,"content");if(content.Length>250_000)return new LaboratoryToolResult("ERROR: content too large (limit: 250000 characters).",relative,IsError:true,Status:"Blocked"){ErrorKind="content_limit",FailurePhase="precondition"};
        var path=SafeFilePath(relative);if(File.Exists(path))return new LaboratoryToolResult("ERROR: refusing to overwrite an existing file; use replace_text or replace_file.",relative,IsError:true,Status:"AlreadyExists"){ExplicitOutcome=LaboratoryToolOutcome.AlreadyExists,ErrorKind="target_exists",FailurePhase="precondition",ResolvedPath=path};
        var phase="create_parent";
        try{var parent=Path.GetDirectoryName(path)!;Directory.CreateDirectory(parent);phase="validate_parent";EnsureNoReparsePoints(parent);phase="write_file";File.WriteAllText(path,content);return new LaboratoryToolResult("OK: file created",relative,null,content){ResolvedPath=path};}
        catch(Exception error){return new LaboratoryToolResult($"ERROR: write_file failed during {phase}: {error.GetType().Name} (0x{error.HResult:X8}): {error.Message}",relative,IsError:true,Status:"Failed"){ErrorKind=error.GetType().Name,FailurePhase=phase,ExceptionType=error.GetType().FullName,ExceptionHResult=error.HResult,DiagnosticDetail=error.ToString(),ResolvedPath=path};}
    }
    LaboratoryToolResult ReplaceText(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeFilePath(relative);
        if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);
        var file=SourceTextEdit.Read(path);var before=file.Text;var newText=Required(args,"new_text");
        int start,length;
        if(args.TryGetProperty("start_line",out _)||args.TryGetProperty("end_line",out _)||args.TryGetProperty("expected_text",out _))
        {
            if(args.TryGetProperty("old_text",out _))return new("ERROR: choose old_text or line range, not both",relative,IsError:true);
            if(!args.TryGetProperty("start_line",out var a)||!a.TryGetInt32(out int first)||!args.TryGetProperty("end_line",out var b)||!b.TryGetInt32(out int last)||!args.TryGetProperty("expected_text",out _))
                return new("ERROR: start_line, end_line and expected_text are required for range edits",relative,IsError:true);
            var expected=Required(args,"expected_text");var lines=SourceTextEdit.Lines(before);
            if(first<1||last<first||last>lines.Count)return new($"ERROR: invalid line range {first}-{last}; file has {lines.Count} lines",relative,IsError:true);
            start=lines[first-1].Start;int contentEnd=lines[last-1].ContentEnd,end=lines[last-1].End;
            var full=before[start..end];var core=before[start..contentEnd];
            bool matchesFull=full==expected,matchesCore=core==expected;
            if(!matchesFull&&!matchesCore)
            {
                var preview=core.Length>1600?core[..1600]+" [clipped]":core;
                return new($"ERROR: expected_text does not match lines {first}-{last}; file unchanged. Actual range:\n{preview}",relative,IsError:true);
            }
            // Deleting whole lines removes their terminators. Otherwise preserve the final terminator
            // when expected_text did not include it.
            length=(newText.Length==0||matchesFull)?end-start:contentEnd-start;
        }
        else
        {
            var oldText=Required(args,"old_text");
            if(oldText.Length==0)return new("ERROR: old_text is empty",relative,IsError:true);
            var matches=SourceTextEdit.Matches(before,oldText);
            if(matches.Count!=1)
            {
                var detail=matches.Count==0?SourceTextEdit.Closest(before,oldText):$"Match lines: {string.Join(", ",matches.Lines)}{(matches.Count>matches.Lines.Count?" (first 30)":"")}.";
                return new($"ERROR: {(matches.Count==0?"no exact match":"multiple exact matches")}; count={matches.Count}; file unchanged.\n{detail}",relative,IsError:true);
            }
            start=matches.First;length=oldText.Length;
        }
        var after=before.Remove(start,length).Insert(start,newText);
        if(before==after)return new("Replacement matched; file content is unchanged.",relative,before,after,Status:"Unchanged");
        file.Write(path,after);return new("OK: one fragment replaced",relative,before,after);
    }
    LaboratoryToolResult ReplaceFile(JsonElement args)
    {
        var relative=Required(args,"path");var content=Required(args,"content");if(content.Length>250_000)return new("ERROR: content too large",relative,IsError:true);var path=SafeFilePath(relative);
        if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);var file=SourceTextEdit.Read(path);var before=file.Text;if(before==content)return new("File already has the requested content; no changes made.",relative,before,content,Status:"Unchanged");file.Write(path,content);return new("OK: file replaced",relative,before,content);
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
        var relative=Required(args,"path");var path=SafeDirectoryPath(relative);if(File.Exists(path))return new("ERROR: a file exists at this path",relative,IsError:true);if(Directory.Exists(path))return new LaboratoryToolResult("Directory already exists; no changes made.",relative,Status:"AlreadyExists"){ExplicitOutcome=LaboratoryToolOutcome.AlreadyExists,StateChanged=false,ResolvedPath=path};Directory.CreateDirectory(path);EnsureNoReparsePoints(path);return new LaboratoryToolResult("OK: directory created",relative,Status:"Succeeded"){ExplicitOutcome=LaboratoryToolOutcome.SuccessChanged,StateChanged=true,ResolvedPath=path};
    }
    LaboratoryToolResult FindFiles(JsonElement args)
    {
        string pattern=OptionalString(args,"pattern")??"*",relative=OptionalString(args,"path")??".";
        var root=LaboratoryPathResolver.ResolveDirectory(relative,RootPath,ExecutionContext(),true);
        var explorer=Explorer(root);
        int depth=NumberOption(args,"depth",DirectoryExclusion(root) is null?8:1,1,8);
        var files=explorer.Entries(depth).Where(e=>!e.Directory&&NameMatches(Path.GetFileName(e.FullPath),pattern))
            .Select(e=>Path.GetRelativePath(RootPath,e.FullPath));
        return new(JsonSerializer.Serialize(explorer.Page(files,NumberOption(args,"offset",0,0,100000),NumberOption(args,"limit",100,1,500)),ToolResultDelivery.TextJson),relative);
    }
    LaboratoryToolResult SearchText(JsonElement args)
    {
        string query=Required(args,"query"),relative=OptionalString(args,"path")??".";
        var root=LaboratoryPathResolver.ResolveDirectory(relative,RootPath,ExecutionContext(),true);
        var explorer=Explorer(root);
        int depth=NumberOption(args,"depth",DirectoryExclusion(root) is null?8:1,1,8);
        IEnumerable<string> Matches()
        {
            foreach(var entry in explorer.Entries(depth))
            {
                if(entry.Directory||!AllowedExtensions.Contains(Path.GetExtension(entry.FullPath)))continue;
                using var reader=new StreamReader(entry.FullPath);
                string? line;int number=0;
                while((line=reader.ReadLine())!=null)
                {
                    number++;
                    if(line.Contains(query,StringComparison.OrdinalIgnoreCase))
                        yield return $"{Path.GetRelativePath(RootPath,entry.FullPath)}:{number}: {line}";
                }
            }
        }
        return new(JsonSerializer.Serialize(explorer.Page(Matches(),NumberOption(args,"offset",0,0,100000),NumberOption(args,"limit",50,1,500)),ToolResultDelivery.TextJson),relative);
    }
    LaboratoryToolResult GetFileInfo(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeFilePath(relative);if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);var info=new FileInfo(path);return new(ModelContextJson.Serialize(new{path=relative,size=info.Length,extension=info.Extension,last_write=info.LastWriteTimeUtc.ToString("O"),is_read_only=info.IsReadOnly}),relative);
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
        var text=SourceTextEdit.Read(path).Text;var spans=SourceTextEdit.Lines(text);
        var lines=spans.Skip(start-1).Take(count).Select((line,index)=>$"{start+index}: {text[line.Start..line.ContentEnd]}");return new(string.Join("\n",lines),relative);
    }
    LaboratoryToolResult BinaryInfo(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeProjectPath(relative);var info=new FileInfo(path);if(!info.Exists)return new("ERROR: file not found",relative,IsError:true);
        using var stream=File.OpenRead(path);var header=new byte[Math.Min(32,(int)Math.Min(info.Length,32))];stream.ReadExactly(header);
        return new(ModelContextJson.Serialize(new{size=info.Length,extension=info.Extension,header_hex=Convert.ToHexString(header),last_write_utc=info.LastWriteTimeUtc}),relative);
    }
    LaboratoryToolResult CopyPath(JsonElement args)
    {
        var sourceName=Required(args,"source_path");var targetName=Required(args,"destination_path");var source=SafeProjectPath(sourceName);var target=SafeProjectPath(targetName);
        if(File.Exists(target)||Directory.Exists(target))return new("ERROR: destination exists",targetName,IsError:true);
        if(File.Exists(source)){Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target);return new LaboratoryToolResult("OK: file copied",targetName){ResolvedPath=target,SourcePath=source,DestinationPath=target};}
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
        return new LaboratoryToolResult("OK: directory copied",targetName){ResolvedPath=target,SourcePath=source,DestinationPath=target};
    }
    LaboratoryToolResult MovePath(JsonElement args)
    {
        var sourceName=Required(args,"source_path");var targetName=Required(args,"destination_path");var source=SafeProjectPath(sourceName);var target=SafeProjectPath(targetName);
        if(!File.Exists(source)&&!Directory.Exists(source))return new("ERROR: source not found",sourceName,IsError:true,Status:"NotFound");
        if(File.Exists(target)||Directory.Exists(target))return new("ERROR: destination exists",targetName,IsError:true);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if(File.Exists(source))File.Move(source,target);else Directory.Move(source,target);
        return new LaboratoryToolResult("OK: moved",$"{sourceName} → {targetName}"){ResolvedPath=target,SourcePath=source,DestinationPath=target};
    }
    LaboratoryToolResult DeleteDirectory(JsonElement args)
    {
        var relative=Required(args,"path");var path=SafeDirectoryPath(relative);if(!Directory.Exists(path))return new("ERROR: directory not found",relative,IsError:true);
        EnsureNoReparseTree(path);
        Directory.Delete(path,true);return new("OK: directory deleted",relative);
    }
    internal static string? DirectoryExclusion(string path)
    {
        string name=Path.GetFileName(path);
        if(File.Exists(Path.Combine(path,"pyvenv.cfg"))||name.Equals(".venv",StringComparison.OrdinalIgnoreCase)||name.Equals("venv",StringComparison.OrdinalIgnoreCase)||
            System.Text.RegularExpressions.Regex.IsMatch(name,@"^\.?venv[0-9._-]+$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))return "python environment";
        return OverviewServiceDirectories.Contains(name)?"service directory":null;
    }
    static IEnumerable<string> EnumerateFilesWithoutReparsePoints(string root,int maximumEntries)
    {
        var pending=new Stack<string>();pending.Push(root);var inspected=0;
        while(pending.Count>0&&inspected<maximumEntries)
        {
            var directory=pending.Pop();IEnumerable<string> entries;try{entries=Directory.EnumerateFileSystemEntries(directory).ToArray();}catch{continue;}
            foreach(var entry in entries)
            {
                if(++inspected>maximumEntries)yield break;
                FileAttributes attributes;try{attributes=File.GetAttributes(entry);}catch{continue;}
                if((attributes&FileAttributes.ReparsePoint)!=0)continue;
                if((attributes&FileAttributes.Directory)!=0)
                {
                    if(DirectoryExclusion(entry) is { } reason){LaboratoryDiagnostics.Log($"filesystem traversal excluded: {entry}; reason={reason}");continue;}
                    pending.Push(entry);
                }
                else yield return entry;
            }
        }
    }
    static void EnsureNoReparseTree(string root)
    {
        var pending=new Stack<string>();pending.Push(root);
        while(pending.Count>0)
        {
            var directory=pending.Pop();foreach(var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes=File.GetAttributes(entry);if((attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("recursive delete is blocked because the directory contains a symbolic link or junction");
                if((attributes&FileAttributes.Directory)!=0)pending.Push(entry);
            }
        }
    }
    static int OptionalPositive(JsonElement args,string name,int fallback)=>args.TryGetProperty(name,out var value)&&value.TryGetInt32(out var number)&&number>0?number:fallback;
    string SafeFilePath(string relative)
    {
        var full=SafeProjectPath(relative);if(RestrictToWorkspace&&!AllowedExtensions.Contains(Path.GetExtension(full)))throw new InvalidOperationException("file extension is not allowed");return full;
    }
    string SafeDirectoryPath(string relative)=>SafeProjectPath(relative);
    string SafeProjectPath(string relative)
    {
        return LaboratoryPathResolver.Resolve(relative,RootPath,RootPath,RestrictToWorkspace);
    }
    void EnsureNoReparsePoints(string fullPath)
    {
        _=LaboratoryPathResolver.Resolve(fullPath,RootPath,RootPath,RestrictToWorkspace,allowWorkspaceRoot:true);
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
    public sealed record UsageSummary(int? InputTokens,int? OutputTokens,double GenerationSeconds,int ModelResponses)
    {
        public UsageSummary Add(int? inputTokens,int? outputTokens,double generationSeconds)
            =>new(ModelResponses==0?inputTokens:InputTokens is { } priorInput&&inputTokens is { } currentInput?priorInput+currentInput:null,ModelResponses==0?outputTokens:OutputTokens is { } priorOutput&&outputTokens is { } currentOutput?priorOutput+currentOutput:null,GenerationSeconds+generationSeconds,ModelResponses+1);
    }
    readonly HybridModelEngine server;readonly LaboratoryWorkspace workspace;
    readonly LaboratoryProcessRunner processRunner;
    static readonly string[] ToolNameList=["list_files","read_file","read_lines","write_file","replace_text","replace_file","delete_file","delete_directory","move_path","copy_path","create_directory","find_files","search_text","file_info","binary_info","compare_files","run_process","process_status","process_output","process_stdin","stop_process","tool_help","python_environment"];
    public bool Enabled { get; set; }
    public AdaptiveMemoryOptions AdaptiveOptions {get;set;}=new();
    public ActiveReviewOptions ActiveReviewOptions {get;set;}=new();
    internal string? ActiveArchiveRoot {get;set;}
    internal string? AdaptiveArchiveRoot {get;set;}
    internal string? ProjectArchiveRoot {get;set;}
    internal string? StructuredArchiveRoot {get;set;}
    internal string? ReflectiveArchiveRoot {get;set;}
    public int EvidenceAnalysisInterval {get;set;}=5;
    public int ReflectiveInterval {get;set;}=5;
    public MemoryModuleOptions MemoryModules {get;set;}=new();
    public string? LastMemoryFilePath {get;private set;}
    public string? LastMemoryRevisionsPath {get;private set;}
    int reviewRequested;
    public void RequestMemoryReview()=>Interlocked.Exchange(ref reviewRequested,1);
    public AgentExecutionOptions ExecutionOptions {get;set;}=new();
    public event Action<long,string>? IntermediateText;
    public AgentContextMode ContextMode { get; set; }=AgentContextMode.Compacted;
    public bool FullAccessEnabled { get; set; }
    public string CurrentModelName { get; set; }="Модель";
    public IReadOnlyList<string> AvailableToolNames=>ContextMode switch{AgentContextMode.ActiveMemory=>ToolNameList.Concat(new[]{"history_search","memory_read","memory_write"}).ToArray(),AgentContextMode.ProjectStateMemory=>ToolNameList.Concat(new[]{"history_search","project_state_read","project_state_write"}).ToArray(),AgentContextMode.EvidenceBasedMemory=>ToolNameList.Concat(new[]{"history_search","memory_read","memory_write"}).ToArray(),AgentContextMode.ReflectiveAgent=>ToolNameList.Concat(MemoryModules.HistorySearch?new[]{"history_search"}:Array.Empty<string>()).Concat(MemoryModules.WorkingMemory?new[]{"memory_read","memory_write"}:Array.Empty<string>()).ToArray(),AgentContextMode.StructuredStateMemory=>ToolNameList.Concat(new[]{"history_search","memory_read","memory_write"}).ToArray(),_=>ToolNameList};
    public string ModelName=>AppText.DefaultModelLabel;
    public string ThinkingStatus=>AppText.StatusPlanning;
    public event EventHandler<string>? StatusChanged;
    public Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? ExecutionApprovalAsync { get; set; }
    public LaboratoryWorkspace Workspace=>workspace;
    public void RefreshWorkspaceRoot()=>processRunner.SetRootPath(workspace.RootPath);
    public void StopProcesses()=>processRunner.StopAll();
    public UsageSummary LastUsage { get; private set; } = new(null,null,0,0);
    public LaboratoryAgent(HybridModelEngine server,LaboratoryWorkspace workspace){this.server=server;this.workspace=workspace;processRunner=new LaboratoryProcessRunner(workspace.RootPath);}
    public async Task<string> RunAsync(IReadOnlyList<ChatMessage> context,CancellationToken token,LaboratorySupplementQueue? supplements=null,IReadOnlyList<ChatMessage>? sourceHistory=null)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        if(ExecutionOptions.MaxSeconds>0)deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(ExecutionOptions.MaxSeconds,1,86400)));
        try{return await RunCoreAsync(context,deadline.Token,supplements,sourceHistory);}
        catch(OperationCanceledException) when(deadline.IsCancellationRequested&&!token.IsCancellationRequested)
        {LaboratoryDiagnostics.Log("agent stopped: task time limit");return "[Достигнут лимит времени задачи.]";}
    }
    async Task<string> RunCoreAsync(IReadOnlyList<ChatMessage> context,CancellationToken token,LaboratorySupplementQueue? supplements,IReadOnlyList<ChatMessage>? sourceHistory)
    {
        LastUsage=new(null,null,0,0);
        var modules=System.Text.Json.JsonSerializer.Deserialize<MemoryModuleOptions>(System.Text.Json.JsonSerializer.Serialize(MemoryModules))??new();
        bool evidenceMode=ContextMode==AgentContextMode.EvidenceBasedMemory;
        if(evidenceMode)modules=EvidenceMemoryPreset.Create(EvidenceAnalysisInterval);
        var problems=modules.Validate(evidenceMode);if(problems.Count>0)throw new InvalidOperationException(string.Join(" ",problems));
        var tools=(evidenceMode?AgentContextMode.ReflectiveAgent:ContextMode) switch{AgentContextMode.ReflectiveAgent=>Definitions().Concat(modules.HistorySearch?ActiveMemorySession.Definitions().Where(d=>JsonSerializer.SerializeToElement(d).GetProperty("function").GetProperty("name").GetString()=="history_search").Select(ProjectStateMemory.HistoryDefinition):Array.Empty<object>()).Concat(modules.WorkingMemory?(evidenceMode?EvidenceMemory.MemoryTools():ReflectivePlan.MemoryTools()):Array.Empty<object>()).ToArray(),AgentContextMode.ActiveMemory=>Definitions().Concat(ActiveMemorySession.Definitions()).ToArray(),AgentContextMode.ProjectStateMemory=>Definitions().Concat(ActiveMemorySession.Definitions().Where(d=>JsonSerializer.SerializeToElement(d).GetProperty("function").GetProperty("name").GetString()=="history_search").Select(ProjectStateMemory.HistoryDefinition)).Concat(ProjectStateMemory.Definitions()).ToArray(),AgentContextMode.StructuredStateMemory=>Definitions().Concat(ActiveMemorySession.Definitions().Where(d=>JsonSerializer.SerializeToElement(d).GetProperty("function").GetProperty("name").GetString()=="history_search").Select(ProjectStateMemory.HistoryDefinition)).Concat(StructuredStateMemory.Definitions()).ToArray(),_=>Definitions()};var argumentSchemas=LaboratoryToolArgumentValidator.CreateSchemas(tools.Concat(LegacyDefinitions()).ToArray(),allowLegacyPythonPath:true);var messages=new List<object>();
        var systemMessage=context.FirstOrDefault(message=>message.role=="system");
        if(systemMessage!=null)messages.Add(new {systemMessage.role,systemMessage.content});
        var contextMode=evidenceMode?AgentContextMode.ReflectiveAgent:ContextMode;
        var initialMessages=(contextMode!=AgentContextMode.Compacted&&sourceHistory!=null?sourceHistory:context).Where(message=>message.role is not ("system" or "activity"));
        foreach(var message in contextMode!=AgentContextMode.Compacted?initialMessages:initialMessages.TakeLast(8))messages.Add(new {message.role,message.content});
        var access=workspace.RestrictToWorkspace?"Ограничение рабочей папкой ВКЛЮЧЕНО: файловые операции и cwd должны оставаться внутри workspace; разрешены команды python, py, dotnet, node и uv, а также относительный путь к .exe внутри workspace. Абсолютные пути файлов и cwd допустимы только внутри workspace; абсолютный путь к executable и внешние программы, включая cmd.exe и powershell.exe, блокируются. Reparse points всегда запрещены.":"Ограничение рабочей папкой ВЫКЛЮЧЕНО: файловые операции, cwd и программы могут указывать на доступные Windows пути за пределами workspace. Reparse points по-прежнему запрещены.";
        var safety=$"# Лаборатория BrainBox\nWorkspace root: {workspace.RootPath}. Относительные пути файлов считаются от workspace root. Для изменения файлов используй инструменты и проверяй их фактические результаты, ошибки и exit code. {access} {(FullAccessEnabled?"Полный доступ включён: подтверждение запуска не требуется.":"Полный доступ выключен: запуск процессов требует подтверждения.")}";
        var passport=await LaboratoryEnvironmentPassport.CreateAsync(token);
        safety+="\n\n"+passport.Text;
        LaboratoryDiagnostics.Log($"agent environment passport: {passport.Diagnostic}");
        LaboratoryDiagnostics.Log($"agent access: restrict_to_workspace={workspace.RestrictToWorkspace}, full_access={FullAccessEnabled}, root={workspace.RootPath}, tools={string.Join(',',ToolNameList)}");
        if(messages.FirstOrDefault() is { } first&&first.GetType().GetProperty("role")!=null&&context.FirstOrDefault()?.role=="system")messages[0]=new {role="system",content=safety.Trim()+"\n\n"+systemMessage!.content};else messages.Insert(0,new {role="system",content=safety.Trim()});
        var final=new StringBuilder();var usedTools=false;var lengthRecoveryUsed=false;var modelName=CurrentModelName;var requestId=Guid.NewGuid();
        var inspect=contextMode==AgentContextMode.ReflectiveAgent?modules.ContextInspector:ContextInspector.Enabled;var inspectionSession=Guid.NewGuid();var lineage=new ContextLineage();
        if(inspect&&contextMode==AgentContextMode.Compacted)
        {
            var retained=context.Where(m=>m.role!="system").TakeLast(8).ToHashSet();
            foreach(var m in context.Where(m=>m.role!="system"&&!retained.Contains(m)))
                lineage.Removed(m,"initial history selection: only last 8 non-system messages");
            if(context.Count(m=>m.role=="system")>1)
                foreach(var m in context.Where(m=>m.role=="system").Skip(1))lineage.Removed(m,"initial history selection: first system message only");
        }
        void Trace(string stage,long agentStep,Guid turnId,string tool,string status,string target="",string parameters="",string result="",Guid correlationId=default,int? callIndex=null,string? callId=null,int? promptTokens=null,int? completionTokens=null,int? maxTokens=null,int? toolCallCount=null,string? finishReason=null,long? durationMilliseconds=null,string? metricAvailability=null,string? validationStatus=null,string? permissionStatus=null,string? failurePhase=null,string? exceptionType=null,int? exceptionHResult=null,string? diagnosticDetail=null,string? resultSentToModel=null,bool? resultTruncated=null,int? contextMessageCount=null,int? toolDefinitionCount=null,int? exitCode=null,string? resolvedPath=null,string? workingDirectory=null,string? outcome=null,bool? stateChanged=null,string? stdoutRef=null,string? stderrRef=null,bool isError=false)
        {
            workspace.RecordOperation(new LaboratoryOperation{RequestId=requestId,CorrelationId=correlationId,Actor="BrainBox",ModelName=modelName,Tool=tool,Status=status,Target=target,Parameters=parameters,Result=result,DiagnosticStage=stage,AgentStep=agentStep,TurnId=turnId,ToolCallIndex=callIndex,ToolCallId=callId,PromptTokens=promptTokens,CompletionTokens=completionTokens,MaxTokens=maxTokens,ToolCallCount=toolCallCount,FinishReason=finishReason,DurationMilliseconds=durationMilliseconds,MetricAvailability=metricAvailability,ValidationStatus=validationStatus,PermissionStatus=permissionStatus,FailurePhase=failurePhase,ExceptionType=exceptionType,ExceptionHResult=exceptionHResult,DiagnosticDetail=diagnosticDetail,ResultSentToModel=resultSentToModel,ResultTruncatedBeforeModel=resultTruncated,ContextMessageCount=contextMessageCount,ToolDefinitionCount=toolDefinitionCount,ExitCode=exitCode,ResolvedPath=resolvedPath,WorkingDirectory=workingDirectory,Outcome=outcome,StateChanged=stateChanged,StandardOutputReference=stdoutRef,StandardErrorReference=stderrRef,IsError=isError});
        }
        var latestUserRequest=context.LastOrDefault(message=>message.role=="user")?.content??string.Empty;
        var taskGuard=new LaboratoryTaskGuard(latestUserRequest);
        var actionMonitor=new LaboratoryActionMonitor();
        var recentTurns=new Queue<(List<object> Messages,List<string> Outcomes)>();var priorOutcomes=new Queue<string>();object? memoryMessage=null;
        LaboratoryDiagnostics.Log($"request started: model={modelName}, max_tokens={server.GetLaboratoryMaxTokens(messages,tools)}, context_messages={messages.Count}, source_context_messages={context.Count}, mutation_required={taskGuard.RequiresMutation}");
        Trace("agent_request",0,Guid.Empty,"laboratory_request","Accepted",target:"user request",parameters:JsonSerializer.Serialize(new{message_count=context.Count,user_message_chars=latestUserRequest.Length,tool_definitions=tools.Count,access_restricted=workspace.RestrictToWorkspace,full_access=FullAccessEnabled}),result:"Request accepted. Message content is intentionally not copied into diagnostic metadata.",metricAvailability:"token usage is reported per model response; input token count is not yet available.",contextMessageCount:messages.Count,toolDefinitionCount:tools.Count);
        ActiveMemorySession? active=contextMode is AgentContextMode.ActiveMemory or AgentContextMode.ProjectStateMemory or AgentContextMode.StructuredStateMemory or AgentContextMode.ReflectiveAgent?new ActiveMemorySession(
            contextMode==AgentContextMode.ReflectiveAgent?ReflectiveArchiveRoot??Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","Laboratory","ReflectiveAgent"):contextMode==AgentContextMode.StructuredStateMemory?StructuredArchiveRoot??Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","Laboratory","StructuredStateMemory"):contextMode==AgentContextMode.ProjectStateMemory?ProjectArchiveRoot??Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","Laboratory","ProjectStateMemory"):ActiveArchiveRoot??Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","Laboratory","ActiveMemory"),requestId,contextMode!=AgentContextMode.ReflectiveAgent||modules.HistoryArchive):null;
        ProjectStateMemory? project=contextMode==AgentContextMode.ProjectStateMemory?new(Path.Combine(active!.DirectoryPath,"state")):null;
        StructuredStateMemory? structured=contextMode==AgentContextMode.StructuredStateMemory?new(Path.Combine(active!.DirectoryPath,"state"),Definitions()):null;
        List<object> structuredWorking=[];List<object> structuredMemory=[];
        var resultArchive=new Dictionary<Guid,LaboratoryToolResult>();
        var reviewTracker=new ActiveReviewTracker(ActiveReviewOptions.Normalize());
        int reviewEvent=0;
        void ReviewTrace(string kind,object detail)
        {
            if(active==null)return;
            LaboratoryDiagnostics.Log($"active review {kind}: operations={reviewTracker.Operations}, pending={reviewTracker.Pending}");
            if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"review-{++reviewEvent:D5}.json"),
                new{kind,operations=reviewTracker.Operations,pending=reviewTracker.Pending,detail});
        }
        var reflective=contextMode==AgentContextMode.ReflectiveAgent;
        var reflection=new ReflectivePlan{Modules=modules};
        EvidenceMemory? evidenceMemory=evidenceMode?new EvidenceMemory(workspace.RootPath):null;
        if(evidenceMode)reflection.Pending=false;
        string WorkingText()=>evidenceMemory?.WorkingJson??reflection.Plan;
        string WorkingMessage()=>"Рабочая память:\n"+WorkingText()+
            (evidenceMode&&reflection.Version>0?"\nРезультаты анализа уже сохранены в hypotheses и intentions. Не записывай их повторно. Используй memory_write только для содержательных изменений или удаления.":"");
        void SaveEvidence(string phase)
        {
            if(evidenceMemory==null||active==null)return;
            var state=evidenceMemory.Snapshot();
            active.Record("evidence-state",new{phase,state});
            if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"evidence-{Guid.NewGuid():N}.json"),new{phase,state,changes=phase=="analysis-accepted"?evidenceMemory.LastReviewedChanges:evidenceMemory.Changes()});
        }
        void SaveReflectiveMemory()
        {
            if(!reflective||!modules.WorkingMemory||active==null||(reflection.Document==null&&evidenceMemory==null))return;
            try
            {
                active.SaveMemoryDocument(WorkingText());
                LastMemoryFilePath=active.MemoryFilePath;
                LastMemoryRevisionsPath=active.MemoryRevisionsPath;
            }
            catch(Exception error){LaboratoryDiagnostics.Log($"reflective memory save failed: {error}");}
        }
        var activeBase=new List<object>();
        if(active!=null)
        {
            foreach(var item in sourceHistory??context)active.Record("source-message",item);
            active.Record("built-context",new{context});
            active.Record("initial-context",new{messages,tools});
            var original=messages.OfType<object>().Where(m=>{var role=JsonSerializer.SerializeToElement(m).GetProperty("role").GetString();return role=="user"||evidenceMode&&role=="assistant";}).ToArray();
            activeBase.Add(messages[0]);
            activeBase.AddRange(original);
            if(project!=null||structured!=null||reflective)
            {
                activeBase.Clear();activeBase.Add(messages[0]);
                foreach(var item in original){activeBase.Add(item);project?.RecordMessage(item);structured?.RecordMessage(item);if(reflective)reflection.RecordMessage(item);}
            }
            activeBase[0]=new {role="system",content=((JsonElement)JsonSerializer.SerializeToElement(messages[0])).GetProperty("content").GetString()+"\n\n"+(evidenceMode?"Факты регистрирует BrainBox по результатам операций. memory_read читает разделы Facts, Hypotheses, Intentions. Для memory_write укажи section=hypotheses или intentions, id, field=value и строковый value; пустой value удаляет запись. Подтверждённые факты доступны только для чтения. Не выдавай гипотезы за факты.":reflective?reflection.WorkPrompt():project!=null?ProjectStateMemory.Instruction:structured!=null?StructuredStateMemory.Instruction:ActiveMemorySession.Instruction)};
            messages.Clear();messages.AddRange(activeBase);
            if(!reflective)messages.Add(structured!=null?new {role="user",content="MEMORY INDEX и TASK (данные):\n"+ModelContextJson.Serialize(new{index=structured.Index(),task=structured.Task()})}:project!=null?new {role="user",content="Состояние проекта и задачи (данные):\n"+ProjectStateMemory.Serialize(project.Context())}:new {role="user",content="Записная книжка (данные):\n"+active.Notebook()});
        }
        if(evidenceMode)messages.Add(new{role="user",content=WorkingMessage()});
        var options=AdaptiveOptions.Normalize();
        AdaptiveMemoryState? adaptive=contextMode==AgentContextMode.AdaptiveMemory?new():null;
        AdaptiveMemoryArchive? archive=adaptive==null?null:new AdaptiveMemoryArchive(
            AdaptiveArchiveRoot??Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","Laboratory","AdaptiveMemory"),requestId);
        var protectedMessages=new List<object>(messages);
        if(archive!=null)archive.Record("initial",new{messages,tools,options});
        Interlocked.Exchange(ref reviewRequested,0);
        void AddTransient(object message){messages.Add(message);adaptive?.AddMessage(message);}
        void ApplySupplements()
        {
            if(supplements==null)return;
            foreach(var supplement in supplements.TakeAll())
            {
                var addition=new {role="user",content=supplement};
                messages.Add(addition);
                if(active!=null){activeBase.Add(addition);project?.RecordMessage(addition);structured?.RecordMessage(addition);if(reflective)reflection.RecordMessage(addition);active.Record("user-supplement",addition);}
                if(adaptive!=null){protectedMessages.Add(addition);archive!.Record("user-supplement",addition);}
                LaboratoryDiagnostics.Log($"task supplement accepted: chars={supplement.Length}");
            }
        }
        long step=0;int workIterations=0;
        while(true)
        {
            ApplySupplements();
            token.ThrowIfCancellationRequested();
            if(ExecutionOptions.MaxIterations>0&&workIterations>=ExecutionOptions.MaxIterations)
            {LaboratoryDiagnostics.Log("agent stopped: iteration limit");return "[Достигнут лимит рабочих итераций. Задача может быть выполнена частично.]";}
            if(reflective&&reflection.Pending&&(reflection.Version>0||modules.InitialAnalysis||evidenceMode))
            {
                var analysisMessages=new List<object>{new{role="system",content=evidenceMemory!=null?EvidenceMemory.AnalysisInstruction:reflection.AnalysisPrompt()},new{role="user",content=evidenceMemory!=null?ReflectivePlan.Encode(new{task=activeBase.Skip(1),state=JsonSerializer.Deserialize<JsonElement>(evidenceMemory.WorkingJson),changes=evidenceMemory.ChangedIds(),recent_operations=EvidenceMemory.AnalysisOperations(reflection.CycleHistory)}):ReflectivePlan.Encode(new{task=activeBase.Skip(1),previous_plan=reflection.Plan,cycle=reflection.Cycle,cycle_history=reflection.CycleHistory,completion_candidate=reflection.Candidate,evidence_index=reflection.Evidence()})}};
                var analysisClock=Stopwatch.StartNew();
                StatusChanged?.Invoke(this,"Анализ результата и обновление плана");
                active!.Record("reflection-start",new{reflection.Version,analysisMessages});
                int budget=await server.GetFullHistoryBudgetAsync(analysisMessages,Array.Empty<object>(),token);
                if(budget<256)throw new LaboratoryGenerationLimitException("Недостаточно контекста для анализа результата.");
                var snapshotAnalysis=inspect?new ContextSnapshot(inspectionSession,requestId,Guid.NewGuid(),step,new{messages=analysisMessages},new{phase="analysis",reflection.Version}):null;
                bool complete=false;
                try
                {
                    var previous=reflection.Plan;
                    ToolChatResult analysis;
                    string? evidenceFailure=null;
                    var attemptMessages=new List<object>(analysisMessages);
                    for(int attempt=0;;attempt++)
                    {
                        int available=attempt==0?budget:await server.GetFullHistoryBudgetAsync(attemptMessages,Array.Empty<object>(),token);
                        if(available<256)throw new LaboratoryGenerationLimitException("Недостаточно контекста для исправления плана.");
                        var attemptSnapshot=attempt==0?snapshotAnalysis:inspect?new ContextSnapshot(inspectionSession,requestId,Guid.NewGuid(),step,new{messages=attemptMessages},new{phase="analysis-retry",attempt}):null;
                        var attemptClock=Stopwatch.StartNew();
                        analysis=await server.ToolChatAsync(attemptMessages,Array.Empty<object>(),false,token,available,attemptSnapshot);
                        LastUsage=LastUsage.Add(analysis.PromptTokens,analysis.CompletionTokens,attemptClock.Elapsed.TotalSeconds);
                        active.Record("analysis-response",new{attempt,analysis.Content,analysis.FinishReason,analysis.PromptTokens,analysis.CompletionTokens,elapsedMs=attemptClock.ElapsedMilliseconds});
                        try
                        {
                            if(analysis.ToolCalls.Count!=0||string.IsNullOrWhiteSpace(analysis.Content)||analysis.FinishReason=="length")throw new FormatException(evidenceMode?(analysis.FinishReason=="length"?"Response was truncated. Return a shorter JSON object.":analysis.ToolCalls.Count!=0?"Tool calls are not allowed. Return a JSON object only.":"Empty response. Return a JSON object."):"Incomplete reflective plan.");
                            if(evidenceMemory!=null){evidenceMemory.AcceptAnalysis(analysis.Content);reflection.AcceptEvidence(evidenceMemory.WorkingJson);SaveEvidence("analysis-accepted");}
                            else reflection.Accept(analysis.Content);
                            SaveReflectiveMemory();
                            break;
                        }
                        catch(FormatException error) when(attempt<(evidenceMode?1:4))
                        {
                            active.Record("plan-validation-failed",new{attempt,error=error.Message});
                            if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"validation-{reflection.Version+1:D5}-{attempt}.json"),new{attempt,error=error.Message});
                            attemptMessages.Add(new{role="assistant",content=analysis.Content});
                            attemptMessages.Add(new{role="user",content=evidenceMode
                                ?"Ответ отклонён: "+error.Message+" Верни только JSON-объект с объектами hypotheses и intentions, содержащими строковые значения. Удали лишний текст и Markdown."
                                :"Редакция памяти отклонена валидатором: "+error.Message+" Верни исправленный JSON с включёнными разделами согласно инструкции анализа."});
                        }
                        catch(FormatException error) when(evidenceMode)
                        {
                            evidenceFailure=error.Message;
                            active.Record("plan-validation-failed",new{attempt,error=error.Message});
                            break;
                        }
                    }
                    if(evidenceFailure!=null)
                    {
                        active.Record("reflection-failed",new{reason=evidenceFailure,attempts=2,continue_work=true});
                        if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"analysis-failed-{Guid.NewGuid():N}.json"),
                            new{phase="analysis-failed",reason=evidenceFailure,attempts=2,continued=true,state=evidenceMemory!.Snapshot(),changes=evidenceMemory.Changes()});
                        // Schedule the next attempt after another interval. Keep the cycle history and unreviewed changes.
                        reflection.Iterations=0;reflection.Pending=false;
                        continue;
                    }
                    complete=reflection.Complete||reflection.Blocked;
                    active.Record("reflection-cycle",new{reflection.Cycle,history=reflection.CycleHistory,candidate=reflection.Candidate});
                    active.Record("plan-version",new{reflection.Version,previous,plan=reflection.Plan,changes=ReflectivePlan.Changes(previous,reflection.Plan),criteria_complete=reflection.Complete,criteria_blocked=reflection.Blocked,analysis.PromptTokens,analysis.CompletionTokens,elapsedMs=analysisClock.ElapsedMilliseconds});
                    if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"plan-{reflection.Version:D5}.json"),new{phase="analysis-completed",reason=reflection.Complete?"all criteria verified":reflection.Blocked?"remaining criteria blocked":"continue working",previous,plan=reflection.Plan,changes=ReflectivePlan.Changes(previous,reflection.Plan),reflection.Version,plan_chars=reflection.Plan.Length,work_operations=reflection.WorkOperations,analysis_count=reflection.Version,analysis.PromptTokens,analysis.CompletionTokens,elapsedMs=analysisClock.ElapsedMilliseconds});
                }
                catch(Exception error){active.Record("reflection-failed",new{error=error.GetType().Name,reflection.Plan});throw;}
                messages.Clear();messages.AddRange(activeBase);
                if(modules.WorkingMemory&&(reflection.Version>0||evidenceMode))messages.Add(new{role="user",content=WorkingMessage()});
                if(modules.Context==ContextStrategy.FullHistory)messages.AddRange(reflection.AllHistory);
                reflection.CycleHistory.Clear();reflection.Iterations=0;reflection.Cycle++;reflection.Pending=false;
                if(reflection.Candidate!=null&&!modules.AutomaticCompletion)
                {
                    active.Record("reflection-finished",new{reflection.Version,reason="candidate accepted after analysis"});
                    return reflection.Candidate;
                }
                if(complete)
                {
                    var finalMessages=new List<object>(messages){new{role="user",content="Сформируй итоговый ответ пользователю по плану. " +(reflection.Blocked?"Явно укажи заблокированные критерии и ограничения.":"Сообщи подтверждённые результаты.")}};
                    int finalBudget=await server.GetFullHistoryBudgetAsync(finalMessages,Array.Empty<object>(),token);
                    if(finalBudget<256)throw new LaboratoryGenerationLimitException("Недостаточно контекста для итогового ответа.");
                    var finalClock=Stopwatch.StartNew();
                    var finalSnapshot=inspect?new ContextSnapshot(inspectionSession,requestId,Guid.NewGuid(),step,new{messages=finalMessages},new{phase="final",reason=reflection.Blocked?"blocked":"verified"}):null;
                    active.Record("reflection-finished",new{reflection.Version,reflection.Complete,reflection.Blocked});
                    var answer=await server.ToolChatAsync(finalMessages,Array.Empty<object>(),false,token,finalBudget,finalSnapshot);
                    LastUsage=LastUsage.Add(answer.PromptTokens,answer.CompletionTokens,finalClock.Elapsed.TotalSeconds);
                    active.Record("final-response",new{answer.Content,answer.PromptTokens,answer.CompletionTokens,elapsedMs=finalClock.ElapsedMilliseconds});
                    return answer.Content;
                }
                reflection.Candidate=null;

            }
            if(adaptive!=null)
            {
                bool manual=Interlocked.Exchange(ref reviewRequested,0)!=0;
                bool lowBudget=(await server.GetFullHistoryBudgetAsync(messages,tools,token))<512;
                if(adaptive.Due(options.Period,manual||lowBudget))
                {
                    adaptive.MarkAttempt();
                    var reviewMessages=new List<object>{
                        new {role="system",content=AdaptiveMemoryState.ReviewInstruction(options.Budget)},
                        new {role="user",content=ModelContextJson.Serialize(new{task=latestUserRequest,protectedContext=protectedMessages,previousMemory=adaptive.Memory,newMessages=adaptive.Pending})}
                    };
                    var reviewClock=Stopwatch.StartNew();
                    try
                    {
                        archive!.Record("review-request",new{messages=reviewMessages,manual,lowBudget});
                        int available=await server.GetFullHistoryBudgetAsync(reviewMessages,Array.Empty<object>(),token);
                        if(available<256)throw new InvalidOperationException("Insufficient context for memory review.");
                        var reviewSnapshot=inspect?new ContextSnapshot(inspectionSession,requestId,Guid.NewGuid(),step,new{kind="memory_review",messages=reviewMessages,previous=adaptive.Memory},new{context_mode=contextMode.ToString(),budget=options.Budget}):null;
                        var review=await server.ToolChatAsync(reviewMessages,Array.Empty<object>(),false,token,Math.Min(options.Budget,available),reviewSnapshot);
                        LastUsage=LastUsage.Add(review.PromptTokens,review.CompletionTokens,reviewClock.Elapsed.TotalSeconds);
                        archive.Record("review-response",new{review.Content,review.FinishReason,review.PromptTokens,review.CompletionTokens,elapsedMs=reviewClock.ElapsedMilliseconds});
                        if(supplements?.HasPending==true)throw new InvalidOperationException("Review superseded by user input.");
                        if(review.ToolCalls.Count!=0||string.Equals(review.FinishReason,"length",StringComparison.OrdinalIgnoreCase))throw new FormatException("Incomplete memory.");
                        AdaptiveMemoryState.Validate(review.Content);
                        if((review.CompletionTokens??((review.Content.Length+3)/4))>options.Budget)throw new FormatException("Memory exceeds estimated token budget.");
                        int beforeChars=System.Text.Json.JsonSerializer.Serialize(messages).Length;
                        archive.SaveRevision(adaptive.Memory,review.Content);
                        adaptive.Accept(review.Content);
                        if(inspect)foreach(var old in messages.Where(m=>!protectedMessages.Any(p=>ReferenceEquals(p,m))))lineage.Removed(old,"adaptive memory revision");
                        messages.Clear();messages.AddRange(protectedMessages);
                        messages.Add(new {role="user",content="Рабочая память (данные):\n"+adaptive.Memory});
                        int afterChars=System.Text.Json.JsonSerializer.Serialize(messages).Length;
                        try{archive.Record("review-accepted",new{messages,beforeChars,afterChars,characterReduction=beforeChars==0?0:1d-(double)afterChars/beforeChars});}catch(Exception error){LaboratoryDiagnostics.Log($"adaptive memory diagnostic write failed: {error.Message}");}
                    }
                    catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
                    catch(Exception error)
                    {
                        LaboratoryDiagnostics.Log($"adaptive memory review failed: {error.Message}");
                        try{archive!.Record("review-failed",new{error=error.Message});}catch{}
                        if(lowBudget)throw new LaboratoryGenerationLimitException("Недостаточно контекста для пересмотра памяти.");
                    }
                }
            }
            step++;
            StatusChanged?.Invoke(this,ThinkingStatus);
            var clock=Stopwatch.StartNew();
            var toolExpected=!usedTools;
            var outgoing=new List<object>(messages);
            if(contextMode==AgentContextMode.ActiveMemory&&reviewTracker.InstructionSent())
            {
                outgoing.Add(new {role="user",content=ActiveReviewTracker.Instruction});
                ReviewTrace("instruction-sent",new{instruction=ActiveReviewTracker.Instruction});
            }
            var turnContext=outgoing.ToArray();var turnId=Guid.NewGuid();
            if(active!=null)active.Record("agent-request",new{messages=turnContext,tools});
            if(structured!=null&&inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"structured-{step:D5}.json"),structured.Diagnostic());
            if(project!=null&&inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"project-{step:D5}.json"),project.Diagnostic());
            if(archive!=null)archive.Record("agent-request",new{messages=turnContext,tools});
            var turnMaxTokens=contextMode!=AgentContextMode.Compacted
                ?await server.GetFullHistoryBudgetAsync(turnContext,tools,token)
                :server.GetLaboratoryMaxTokens(turnContext,tools);
            if(turnMaxTokens<256)throw new LaboratoryGenerationLimitException(AppText.Pick("Выполнение приостановлено: контекст лаборатории заполнен. Увеличьте контекст модели или начните новое задание.","Execution paused: the development context is full. Increase the model context or start a new task."));
            ToolChatResult response;
            var modelRequestParameters=JsonSerializer.Serialize(new{max_tokens=turnMaxTokens,context_message_count=turnContext.Length,tool_definition_count=tools.Count,tool_choice="auto",prompt_content="not retained",prompt_token_count="server usage unavailable until response"});
            var contextComposition=new {system_json_chars=JsonSerializer.Serialize(turnContext.Where(m=>JsonSerializer.SerializeToElement(m).GetProperty("role").GetString()=="system")).Length,tool_schema_json_chars=JsonSerializer.Serialize(tools).Length,tool_result_json_chars=JsonSerializer.Serialize(turnContext.Where(m=>JsonSerializer.SerializeToElement(m).GetProperty("role").GetString()=="tool")).Length,other_messages_json_chars=JsonSerializer.Serialize(turnContext.Where(m=>JsonSerializer.SerializeToElement(m).GetProperty("role").GetString() is not ("system" or "tool"))).Length,precision="JSON characters, not tokens; server applies chat template and special tokens"};
            Trace("context_composition",step,turnId,"laboratory_agent","Measured",parameters:JsonSerializer.Serialize(contextComposition),result:"Component sizes are serialized character counts; exact per-component model tokens unavailable.");
            Trace("model_request",step,turnId,"llama-server","Sent",target:"chat completion",parameters:modelRequestParameters,result:"Request dispatched; prompts and credentials are not stored.",maxTokens:turnMaxTokens,contextMessageCount:turnContext.Length,toolDefinitionCount:tools.Count,metricAvailability:"prompt tokens unavailable until server response");
            var snapshot=inspect?new ContextSnapshot(inspectionSession,requestId,turnId,step,lineage.Capture(turnContext),new{context_mode=contextMode.ToString(),active_modules=reflective?modules:null,cycle=reflective?reflection.Cycle:0,iterations=reflective?reflection.Iterations:0,source_history=sourceHistory??context,built_context=context,source_history_json_chars=JsonSerializer.Serialize(sourceHistory??context).Length,agent_history_json_chars=JsonSerializer.Serialize(turnContext).Length,system_json_chars=contextComposition.system_json_chars,system_instruction_chars=safety.Length,user_system_chars=systemMessage?.content.Length??0,environment_passport_chars=passport.Text.Length,tool_schema_json_chars=contextComposition.tool_schema_json_chars,tool_result_json_chars=contextComposition.tool_result_json_chars,other_messages_json_chars=contextComposition.other_messages_json_chars,precision="serialized characters, not tokens; source to built context uses existing history preference and model budget"}):null;
            try{response=await server.ToolChatAsync(turnContext,tools,false,token,turnMaxTokens,snapshot);}
            catch(ToolArgumentParseException error){LogToolArgumentParseFailure(modelName,step,clock.Elapsed,error);Trace("model_response",step,turnId,"llama-server","InvalidToolArguments",target:error.ToolName,result:error.Message,maxTokens:error.MaxTokens,promptTokens:error.PromptTokens,completionTokens:error.CompletionTokens,toolCallCount:error.ToolCallCount,finishReason:error.FinishReason,durationMilliseconds:(long)clock.Elapsed.TotalMilliseconds,metricAvailability:"usage fields from server; unavailable values are null",exceptionType:error.GetType().FullName,diagnosticDetail:error.ToString(),isError:true);throw;}
            catch(Exception error){LaboratoryDiagnostics.Log($"model turn {step} failed after {clock.Elapsed.TotalSeconds:0.0}s: {error.GetType().Name}: {error.Message}");Trace("model_response",step,turnId,"llama-server",token.IsCancellationRequested?"Cancelled":"Failed",target:"chat completion",result:$"{error.GetType().Name}: {error.Message}",maxTokens:turnMaxTokens,durationMilliseconds:(long)clock.Elapsed.TotalMilliseconds,metricAvailability:"token usage unavailable because no response was received",exceptionType:error.GetType().FullName,exceptionHResult:error.HResult,diagnosticDetail:error.ToString(),isError:true);throw;}
            LaboratoryDiagnostics.Log($"model turn {step}: model={modelName}, max_tokens={turnMaxTokens}, elapsed={clock.Elapsed.TotalSeconds:0.0}s, finish={response.FinishReason??"null"}, prompt_tokens={response.PromptTokens?.ToString()??"null"}, completion_tokens={response.CompletionTokens?.ToString()??"null"}, tool_calls={response.ToolCalls.Count}, content_chars={response.Content.Length}");
            Trace("model_response",step,turnId,"llama-server","Received",target:"chat completion",parameters:JsonSerializer.Serialize(response.ToolCalls.Select(call=>new{call.Id,call.Name})),result:response.Content,maxTokens:turnMaxTokens,promptTokens:response.PromptTokens,completionTokens:response.CompletionTokens,toolCallCount:response.ToolCalls.Count,finishReason:response.FinishReason,durationMilliseconds:(long)clock.Elapsed.TotalMilliseconds,metricAvailability:response.PromptTokens is null||response.CompletionTokens is null?"partial: server did not report all usage values":"exact server-reported usage",contextMessageCount:turnContext.Length,toolDefinitionCount:tools.Count);
            if(inspect&&(response.Message.TryGetProperty("reasoning_content",out _)||response.Message.TryGetProperty("reasoning",out _)))
            {
                response.Message.TryGetProperty("reasoning_content",out var reasoningContent);
                response.Message.TryGetProperty("reasoning",out var reasoning);
                ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"reasoning-{step:D5}.json"),new{reasoning_content=reasoningContent.ValueKind==JsonValueKind.Undefined?null:(object)reasoningContent,reasoning=reasoning.ValueKind==JsonValueKind.Undefined?null:(object)reasoning});
            }
            if(archive!=null)archive.Record("agent-response",new{response.Message,response.FinishReason,response.PromptTokens,response.CompletionTokens});
            if(contextMode==AgentContextMode.ActiveMemory&&reviewTracker.AwaitingResponse)
                ReviewTrace("model-reaction",new{response.Content,toolCalls=response.ToolCalls.Select(c=>new{c.Name,arguments=c.Arguments})});
            if(active!=null)active.Record("agent-response",new{response.Message,response.FinishReason,response.PromptTokens,response.CompletionTokens,elapsedMs=clock.ElapsedMilliseconds});
            if(project!=null)project.RecordMessage(ActiveMemorySession.ReadableAssistantMessage(response.Message));
            structured?.RecordMessage(ActiveMemorySession.ReadableAssistantMessage(response.Message));
            LastUsage=LastUsage.Add(response.PromptTokens,response.CompletionTokens,clock.Elapsed.TotalSeconds);
                if(supplements?.HasPending==true)
            {
                LaboratoryDiagnostics.Log("model turn result superseded by a user intervention before tool execution");
                    Trace("agent_decision",step,turnId,"laboratory_agent","SupersededByUser",target:"model response",result:"Response discarded before tool execution due to user intervention.",maxTokens:turnMaxTokens,promptTokens:response.PromptTokens,completionTokens:response.CompletionTokens,finishReason:response.FinishReason,toolCallCount:response.ToolCalls.Count);
                continue;
            }
            if(string.Equals(response.FinishReason,"length",StringComparison.OrdinalIgnoreCase))
            {
                if(LaboratoryToolRecovery.ShouldRetry(response.FinishReason,response.ToolCalls.Count,toolExpected,lengthRecoveryUsed))
                {
                    lengthRecoveryUsed=true;
                    LaboratoryDiagnostics.Log($"tool recovery started: model={modelName}, max_tokens={turnMaxTokens}, reason=length, tool_calls=0");
                    var recoveryContext=turnContext.Append(new {role="user",content=LaboratoryToolRecovery.ImmediateToolInstruction}).ToArray();var recoveryTurnId=Guid.NewGuid();
                    var recoveryMaxTokens=contextMode!=AgentContextMode.Compacted?await server.GetFullHistoryBudgetAsync(recoveryContext,tools,token):server.GetLaboratoryMaxTokens(recoveryContext,tools);
                    if(recoveryMaxTokens<256)throw new LaboratoryGenerationLimitException(AppText.Pick("Недостаточно места в контексте для повторной попытки вызова инструмента.","Not enough context space for a tool retry."));
                    var recoveryClock=Stopwatch.StartNew();
                    ToolChatResult recovery;
                    Trace("model_recovery_request",step,recoveryTurnId,"llama-server","Sent",target:"tool recovery",parameters:JsonSerializer.Serialize(new{max_tokens=recoveryMaxTokens,context_message_count=recoveryContext.Length,tool_definition_count=tools.Count,tool_choice="auto",prompt_content="not retained"}),result:"Correction instruction appended; prompt contents and credentials are not stored.",maxTokens:recoveryMaxTokens,contextMessageCount:recoveryContext.Length,toolDefinitionCount:tools.Count,metricAvailability:"prompt tokens unavailable until server response");
                    var recoverySnapshot=inspect?new ContextSnapshot(inspectionSession,requestId,recoveryTurnId,step,new{messages=recoveryContext},new{context_mode=contextMode.ToString(),reason="existing length recovery; instruction appended"}):null;
                    try{recovery=await server.ToolChatAsync(recoveryContext,tools,false,token,recoveryMaxTokens,recoverySnapshot);}
                    catch(ToolArgumentParseException error){LogToolArgumentParseFailure(modelName,step,recoveryClock.Elapsed,error,"tool recovery");Trace("model_recovery_response",step,recoveryTurnId,"llama-server","InvalidToolArguments",target:error.ToolName,result:error.Message,maxTokens:error.MaxTokens,promptTokens:error.PromptTokens,completionTokens:error.CompletionTokens,toolCallCount:error.ToolCallCount,finishReason:error.FinishReason,durationMilliseconds:(long)recoveryClock.Elapsed.TotalMilliseconds,exceptionType:error.GetType().FullName,diagnosticDetail:error.ToString(),isError:true);throw;}
                    catch(Exception error){LaboratoryDiagnostics.Log($"tool recovery failed after {recoveryClock.Elapsed.TotalSeconds:0.0}s: {error.GetType().Name}: {error.Message}");Trace("model_recovery_response",step,recoveryTurnId,"llama-server",token.IsCancellationRequested?"Cancelled":"Failed",target:"tool recovery",result:$"{error.GetType().Name}: {error.Message}",maxTokens:recoveryMaxTokens,durationMilliseconds:(long)recoveryClock.Elapsed.TotalMilliseconds,metricAvailability:"token usage unavailable because no response was received",exceptionType:error.GetType().FullName,exceptionHResult:error.HResult,diagnosticDetail:error.ToString(),isError:true);throw;}
                    LaboratoryDiagnostics.Log($"tool recovery result: model={modelName}, max_tokens={recoveryMaxTokens}, elapsed={recoveryClock.Elapsed.TotalSeconds:0.0}s, finish={recovery.FinishReason??"null"}, tool_calls={recovery.ToolCalls.Count}, prompt_tokens={recovery.PromptTokens?.ToString()??"null"}, completion_tokens={recovery.CompletionTokens?.ToString()??"null"}");
                    Trace("model_recovery_response",step,recoveryTurnId,"llama-server","Received",target:"tool recovery",parameters:JsonSerializer.Serialize(recovery.ToolCalls.Select(call=>new{call.Id,call.Name})),result:recovery.Content,maxTokens:recoveryMaxTokens,promptTokens:recovery.PromptTokens,completionTokens:recovery.CompletionTokens,toolCallCount:recovery.ToolCalls.Count,finishReason:recovery.FinishReason,durationMilliseconds:(long)recoveryClock.Elapsed.TotalMilliseconds,metricAvailability:recovery.PromptTokens is null||recovery.CompletionTokens is null?"partial: server did not report all usage values":"exact server-reported usage",contextMessageCount:recoveryContext.Length,toolDefinitionCount:tools.Count);
                    LastUsage=LastUsage.Add(recovery.PromptTokens,recovery.CompletionTokens,recoveryClock.Elapsed.TotalSeconds);
                    if(string.Equals(recovery.FinishReason,"length",StringComparison.OrdinalIgnoreCase))
                        throw new LaboratoryGenerationLimitException(LaboratoryToolRecovery.RetryFailureMessage);
                    response=recovery;turnId=recoveryTurnId;
                }
                else
                    throw new LaboratoryGenerationLimitException(response.ToolCalls.Count>0?AppText.Pick("Модель достигла лимита выходных токенов при формировании вызова инструмента. Операция не выполнена, чтобы не использовать неполные аргументы.","The model reached the output token limit while forming a tool call. The operation was skipped to avoid incomplete arguments."):AppText.Pick("Модель достигла лимита выходных токенов до завершения ответа лаборатории.","The model reached the output token limit before completing the laboratory response."));
            }
            if(supplements?.HasPending==true)
            {
                LaboratoryDiagnostics.Log("recovery result superseded by a user intervention before tool execution");
                continue;
            }
            if(response.ToolCalls.Count>0&&!string.IsNullOrWhiteSpace(response.Content))
            {
                workspace.RecordOperation(new LaboratoryOperation{RequestId=requestId,TurnId=turnId,AgentStep=step,Actor="BrainBox",ModelName=modelName,Tool="model_text",Status="Intermediate",DiagnosticStage="model_intermediate_text",Result=response.Content});
                IntermediateText?.Invoke(step,response.Content);
            }
            if(response.ToolCalls.Count==0)
            {
                if(active!=null&&reviewTracker.AwaitingResponse)ReviewTrace("instruction-ignored",new{reason="text response without memory update"});
                Trace("model_decision",step,turnId,"laboratory_agent","TextResponse",target:"no tool calls",result:response.Content,toolCallCount:0,finishReason:response.FinishReason,promptTokens:response.PromptTokens,completionTokens:response.CompletionTokens);
                AddTransient(response.Message);
                if(reflective&&modules.AnalysisBeforeCompletion)
                {
                    reflection.Candidate=response.Content;reflection.Pending=true;

                    continue;
                }
                var decision=taskGuard.EvaluateText(response.Content);
                if(decision==LaboratoryCompletionDecision.RetryForMutation)
                {
                    LaboratoryDiagnostics.Log($"agent correction issued: requested mutation is not confirmed; tools_used={usedTools}");
                    Trace("agent_decision",step,turnId,"laboratory_agent","CorrectionRequested",target:"mutation not confirmed",result:"One corrective instruction appended; no file change was inferred from text.");
                    messages.Add(new{role="user",content="Запрошенное изменение пока не подтверждено результатом инструмента. Если изменение действительно требуется, самостоятельно выбери подходящий инструмент и выполни операцию. Если оно невозможно или не требуется, прямо объясни почему. Не утверждай, что файл изменён, без успешного результата инструмента."});
                    continue;
                }
                StatusChanged?.Invoke(this,AppText.StatusIdle);
                if(decision!=LaboratoryCompletionDecision.Accept)
                {
                    LaboratoryDiagnostics.Log($"agent completed without confirmed mutation: decision={decision}, failed_mutation={taskGuard.FailedMutation}, correction_issued={taskGuard.CorrectionIssued}");
                    Trace("agent_completion",step,turnId,"laboratory_agent",decision.ToString(),target:"task completion",result:taskGuard.FormatFactualResult(decision,response.Content));
                    return taskGuard.FormatFactualResult(decision,response.Content);
                }
                if(!usedTools){var answer=string.IsNullOrWhiteSpace(response.Content)?"[Ответ завершён; инструменты не потребовались.]":response.Content;Trace("agent_completion",step,turnId,"laboratory_agent","CompletedTextOnly",target:"task completion",result:answer);return answer;}
                LaboratoryDiagnostics.Log($"agent completed: reason={(taskGuard.SuccessfulMutation?"successful_mutation":"read_only")}, used_tools={usedTools}");
                if(!string.IsNullOrWhiteSpace(response.Content))final.Append(response.Content);var completedAnswer=final.Length==0?"[Работа с файлами завершена.]":final.ToString();Trace("agent_completion",step,turnId,"laboratory_agent","Completed",target:"task completion",result:completedAnswer);return completedAnswer;
            }
            Trace("model_decision",step,turnId,"laboratory_agent","ToolCallsSelected",target:"tool execution",parameters:JsonSerializer.Serialize(response.ToolCalls.Select((call,index)=>new{index,call.Id,call.Name})),toolCallCount:response.ToolCalls.Count,finishReason:response.FinishReason);
            usedTools=true;
            var completedToolResults=new List<object>();var completedSummary=new List<string>();var memoryOutcomes=new List<string>();var progressWarnings=new List<string>();var interrupted=false;var groupFailed=false;
            var callIndex=0;int remainingResultCharacters=ToolResultDelivery.GroupCharacters;
            bool notebookInLastGroup=false;
            foreach(var call in response.ToolCalls)
            {
                var thisCallIndex=callIndex++;var target=LaboratoryWorkspace.DescribeTarget(call.Arguments);var correlationId=Guid.NewGuid();var toolClock=Stopwatch.StartNew();
                LaboratoryDiagnostics.Log($"tool requested: name={call.Name}, target={target}, argument_chars={call.Arguments.GetRawText().Length}");
                workspace.RecordOperation(new LaboratoryOperation{CorrelationId=correlationId,RequestId=requestId,Actor=ModelName,ModelName=modelName,Tool=call.Name,Status="Requested",Target=target,Parameters=call.Arguments.GetRawText(),Result="Запрос",DiagnosticStage="tool_call_received",AgentStep=step,TurnId=turnId,ToolCallIndex=thisCallIndex,ToolCallId=call.Id,ToolCallCount=response.ToolCalls.Count});
                StatusChanged?.Invoke(this,OperationStatus(call.Name));
                processRunner.SetRootPath(workspace.RootPath);
                LaboratoryToolResult result;
                bool notebookChanged=false;
                var argumentError=LaboratoryToolArgumentValidator.Validate(call.Name,call.Arguments,argumentSchemas);
                if(evidenceMode&&call.Name=="memory_write")
                {
                    argumentError??=EvidenceMemory.ValidateWrite(call.Arguments);
                    if(argumentError!=null)argumentError+=". "+EvidenceMemory.WriteHelp;
                }
                var validationPassed=argumentError is null;
                var needsProcessPermission=call.Name is "run_process" or "tool_help" or "python_environment";
                var observedPermissionStatus=!validationPassed?"NotCheckedValidationRejected":!needsProcessPermission?"NotRequired":FullAccessEnabled?"BypassedFullAccess":"ApprovalNotReached";
                Trace("tool_validation",step,turnId,call.Name,validationPassed?"Passed":"Rejected",target,call.Arguments.GetRawText(),validationPassed?"Arguments match the registered schema.":$"ERROR: invalid arguments: {argumentError}",correlationId,thisCallIndex,call.Id,validationStatus:validationPassed?"Passed":"Rejected",durationMilliseconds:(long)toolClock.Elapsed.TotalMilliseconds,isError:!validationPassed);
                if(!validationPassed)result=new LaboratoryToolResult($"ERROR: invalid arguments: {argumentError}",target,IsError:true,Status:"InvalidArguments"){ExplicitOutcome=LaboratoryToolOutcome.InvalidArguments,ErrorKind="invalid_arguments",FailurePhase="schema_validation"};
                else try
                {
                    void TraceExecutionDispatch(){Trace("tool_execution_dispatch",step,turnId,call.Name,"Dispatched",target,correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id);}
                    if(needsProcessPermission&&FullAccessEnabled){Trace("tool_permission",step,turnId,call.Name,"BypassedFullAccess",target,correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id,permissionStatus:"FullAccess bypassed user confirmation; workspace restriction remains independently enforced.");TraceExecutionDispatch();}
                    else if(!needsProcessPermission){Trace("tool_permission",step,turnId,call.Name,"NotRequired",target,correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id,permissionStatus:$"No separate confirmation for this tool; restrict_to_workspace={workspace.RestrictToWorkspace}.");TraceExecutionDispatch();}
                    async Task<bool> TracedApproval(LaboratoryExecutionRequest processRequest,CancellationToken approvalToken)
                    {
                        observedPermissionStatus="Prompted";Trace("tool_permission",step,turnId,call.Name,"Prompted",processRequest.DisplayCommand,JsonSerializer.Serialize(new{processRequest.Executable,arguments=processRequest.Arguments,processRequest.WorkingDirectory,processRequest.TimeoutSeconds}),"Waiting for user decision.",correlationId,thisCallIndex,call.Id,permissionStatus:"User confirmation requested.");
                        if(ExecutionApprovalAsync is null){observedPermissionStatus="DeniedNoApprovalHandler";Trace("tool_permission",step,turnId,call.Name,"DeniedNoHandler",processRequest.DisplayCommand,correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id,permissionStatus:"No approval handler was available.",isError:true);return false;}
                        try{var allowed=await ExecutionApprovalAsync(processRequest,approvalToken).ConfigureAwait(false);observedPermissionStatus=allowed?"ApprovedByUser":"DeniedByUser";Trace("tool_permission",step,turnId,call.Name,allowed?"Approved":"Denied",processRequest.DisplayCommand,correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id,permissionStatus:allowed?"User approved process execution.":"User denied process execution.",isError:!allowed);if(allowed)TraceExecutionDispatch();return allowed;}
                        catch(Exception error){observedPermissionStatus="PermissionCallbackFailed";Trace("tool_permission",step,turnId,call.Name,"DecisionFailed",processRequest.DisplayCommand,correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id,permissionStatus:"Approval callback did not return a decision.",exceptionType:error.GetType().FullName,exceptionHResult:error.HResult,diagnosticDetail:error.ToString(),isError:true);throw;}
                    }
                    if(reflective&&modules.WorkingMemory&&call.Name is "memory_read" or "memory_write")
                    {
                        string text=evidenceMemory!=null?evidenceMemory.Execute(call.Name,call.Arguments):call.Name=="memory_read"?reflection.MemoryRead(call.Arguments):reflection.MemoryWrite(call.Arguments);
                        bool unchanged=evidenceMemory!=null&&call.Name=="memory_write"&&text.Contains("\"status\":\"SuccessUnchanged\"");
                        if(call.Name=="memory_write"&&!text.StartsWith("ERROR:",StringComparison.Ordinal)&&!unchanged){SaveReflectiveMemory();SaveEvidence("model-write");}else if(evidenceMemory!=null&&text.StartsWith("ERROR:",StringComparison.Ordinal))SaveEvidence("rejected");
                        result=new LaboratoryToolResult(text,target,IsError:text.StartsWith("ERROR:",StringComparison.Ordinal));
                        if(unchanged)result=result with{ExplicitOutcome=LaboratoryToolOutcome.SuccessUnchanged,StateChanged=false};
                        active!.Record("memory-tool",new{call.Name,arguments=call.Arguments,result=text,version=reflection.Version});
                        if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"memory-{correlationId:N}.json"),new{call.Name,arguments=call.Arguments,result=text,version=reflection.Version,state=reflection.Document});
                    }
                    else if(structured!=null&&StructuredStateMemory.Handles(call.Name))
                    {
                        string text=structured.Execute(call.Name,call.Arguments);
                        result=new LaboratoryToolResult(text,target,IsError:text.StartsWith("ERROR:",StringComparison.Ordinal));
                        active!.Record("structured-tool",new{call.Name,arguments=call.Arguments,result=text});
                        if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"structured-tool-{correlationId:N}.json"),new{call.Name,arguments=call.Arguments,result=text,state=structured.Diagnostic()});
                    }
                    else if(project!=null&&ProjectStateMemory.Handles(call.Name))
                    {
                        string text=project.Execute(call.Name,call.Arguments);
                        result=new LaboratoryToolResult(text,target,IsError:text.StartsWith("ERROR:",StringComparison.Ordinal));
                        active!.Record("project-tool",new{call.Name,arguments=call.Arguments,result=text});
                        if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"project-tool-{correlationId:N}.json"),new{call.Name,arguments=call.Arguments,result=text,state=project.Diagnostic()});
                    }
                    else if((project!=null||structured!=null||reflective&&modules.HistorySearch)&&call.Name=="history_search"&&call.Arguments.TryGetProperty("scope",out var scope)&&scope.GetString()=="messages")
                    {
                        string text=project!=null?project.ReadMessages(call.Arguments):reflective?((call.Arguments.TryGetProperty("scope",out var rs)&&rs.GetString()=="messages")?reflection.ReadMessages(call.Arguments):active!.Execute(call.Name,call.Arguments)):structured!.ReadMessages(call.Arguments);
                        result=new LaboratoryToolResult(text,target);
                        if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"project-history-{correlationId:N}.json"),new{arguments=call.Arguments,result=text});
                    }
                    else if(call.Name=="read_lines"&&call.Arguments.TryGetProperty("result_id",out var resultId))
                    {
                        if(!Guid.TryParse(resultId.GetString(),out var id)||!resultArchive.TryGetValue(id,out var original))
                            result=new LaboratoryToolResult("ERROR: неизвестный result_id в текущем задании.",target,IsError:true);
                        else
                        {
                            string source=original.Text;
                            string? stream=call.Arguments.TryGetProperty("stream",out var streamArg)?streamArg.GetString():null;
                            if(stream is "stdout" or "stderr")
                            {
                                string? file=stream=="stdout"?original.StandardOutputReference:original.StandardErrorReference;
                                source=file!=null&&File.Exists(file)?File.ReadAllText(file):(stream=="stdout"?original.StandardOutput:original.StandardError)??"";
                            }
                            int offset=call.Arguments.TryGetProperty("offset_chars",out var o)&&o.TryGetInt32(out var ov)?ov:0;
                            int size=call.Arguments.TryGetProperty("max_chars",out var m)&&m.TryGetInt32(out var mv)?mv:5000;
                            string page=ToolResultDelivery.Page(source,id,offset,Math.Min(size,5000));
                            result=new LaboratoryToolResult(page,target,IsError:page.StartsWith("ERROR:",StringComparison.Ordinal));
                        }
                    }
                    else if(active!=null&&ActiveMemorySession.Handles(call.Name))
                    {
                        string beforeNotebook=active.Notebook();
                        string text=active.Execute(call.Name,call.Arguments);
                        notebookChanged=beforeNotebook!=active.Notebook();
                        if(!text.StartsWith("ERROR:",StringComparison.Ordinal))
                        {
                            if(call.Name=="memory_read"&&!call.Arguments.TryGetProperty("id",out _))notebookInLastGroup=true;
                            if(call.Name=="memory_write")notebookInLastGroup=false;
                        }
                        result=new LaboratoryToolResult(text,target,IsError:text.StartsWith("ERROR:",StringComparison.Ordinal));
                        active.Record("memory-tool",new{call.Name,arguments=call.Arguments,result=result.Text,notebook=active.Notebook()});
                        if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"memory-{correlationId:N}.json"),new{call.Name,arguments=call.Arguments,result=result.Text,notebook=active.Notebook()});
                    }
                    else result=call.Name switch {"run_process"=>await processRunner.RunAsync(call.Arguments,TracedApproval,token,FullAccessEnabled,workspace.RestrictToWorkspace,workspace.ExecutionContext(FullAccessEnabled)),"process_status"=>processRunner.Status(call.Arguments),"process_output"=>processRunner.Output(call.Arguments),"process_stdin"=>await processRunner.WriteStdinAsync(call.Arguments,token),"stop_process"=>await processRunner.StopAsync(call.Arguments),_=>await workspace.ExecuteAsync(call.Name,call.Arguments,processRunner,TracedApproval,token,FullAccessEnabled)};
                }
                catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
                catch(Exception error){var invalid=error.Message.Contains("required",StringComparison.OrdinalIgnoreCase)||error.Message.Contains("must be",StringComparison.OrdinalIgnoreCase);result=new LaboratoryToolResult($"ERROR: {error.GetType().Name} (0x{error.HResult:X8}): {error.Message}",target,IsError:true,Status:invalid?"InvalidArguments":"Failed"){ExplicitOutcome=invalid?LaboratoryToolOutcome.InvalidArguments:LaboratoryToolOutcome.Failed,ErrorKind=error.GetType().Name,FailurePhase="tool_dispatch",ExceptionType=error.GetType().FullName,ExceptionHResult=error.HResult,DiagnosticDetail=error.ToString()};}
                if(evidenceMemory!=null&&call.Name is not ("history_search" or "memory_read" or "memory_write"))
                {
                    evidenceMemory.Record(call.Name,result);
                    SaveReflectiveMemory();SaveEvidence("operation");
                }
                LaboratoryDiagnostics.Log($"tool completed: name={call.Name}, target={result.Target}, outcome={result.Outcome}, error_kind={result.ErrorKind??"n/a"}, state_changed={result.StateChanged?.ToString()??"unknown"}, exit_code={result.ExitCode?.ToString()??"n/a"}, resolved_path={result.ResolvedPath??"n/a"}, cwd={result.WorkingDirectory??"n/a"}, stdout_ref={result.StandardOutputReference??"n/a"}, stderr_ref={result.StandardErrorReference??"n/a"}, error={result.IsError}, result_chars={result.Text.Length}");
                if(reflective&&call.Name is not ("history_search" or "memory_read" or "memory_write")&&result.IsError)groupFailed=true;
                var repetitionWarning=actionMonitor.Observe(call.Name,call.Arguments.GetRawText(),result.Text,result.IsError||result.TestSummary?.Status==TestRunStatus.Failed);
                if(repetitionWarning!=null){LaboratoryDiagnostics.Log($"agent progress warning: {repetitionWarning}");progressWarnings.Add(repetitionWarning);}
                if(reflective&&call.Name is "list_files" or "find_files" or "search_text")
                    LaboratoryDiagnostics.Log($"reflective file result: tool={call.Name}, chars={result.Text.Length}, lines={result.Text.Count(c=>c=='\n')+1}, cycle={reflection.Cycle}, iterations={reflection.Iterations}");
                taskGuard.RecordToolResult(call.Name,result.IsError,result.Text,result.Outcome,result.StateChanged,result.TestSummary);
                if(active!=null)active.Record("tool-result",new{call.Id,call.Name,arguments=call.Arguments,result});
                var denied=result.Outcome==LaboratoryToolOutcome.Denied;if(archive!=null)archive.Record("raw-tool-result",new{correlationId,call.Id,call.Name,result});
                resultArchive[correlationId]=result;
                var modelText=ToolModelPresentation.Format(call.Name,result);
                var delivery=ToolResultDelivery.Prepare(modelText,correlationId,remainingResultCharacters);
                string? contextResult=denied?null:delivery.Partial
                    ?$"[tool={call.Name}; outcome={result.Outcome}; exit_code={result.ExitCode?.ToString()??"n/a"}; target={result.Target}; "+
                     $"path={result.ResolvedPath??"n/a"}; cwd={result.WorkingDirectory??"n/a"}; state_changed={result.StateChanged?.ToString()??"unknown"}"+
                     (result.StandardOutputReference!=null?$"; read_lines stream=stdout/stderr with result_id={correlationId:D}":"")+"]\n"+delivery.Text
                    :delivery.Text;
                if(!delivery.Partial&&modelText!=result.Text&&contextResult!=null)
                    contextResult=$"[result_id={correlationId:D}; оригинал доступен через read_lines.]\n"+contextResult;
                if(delivery.Partial&&modelText!=result.Text&&contextResult!=null)
                {
                    int newline=delivery.Text.IndexOf('\n');
                    if(newline>=0)contextResult=$"[Неполный компактный результат; оригинал: read_lines result_id={correlationId:D}, offset_chars=0. Ниже фрагмент компактного представления.]\n"+delivery.Text[(newline+1)..];
                }
                var evidence=LaboratoryActionMonitor.FailureEvidence(result.StandardError??"",result.IsError,result.ExitCode);
                if(result.TestSummary is { Status: not TestRunStatus.Unknown and not TestRunStatus.NotApplicable } tests&&contextResult!=null&&modelText==result.Text)
                    contextResult=$"[Tests: {tests.Status}; total={tests.Total?.ToString()??"unknown"}; passed={tests.Passed?.ToString()??"unknown"}; failed={tests.Failed?.ToString()??"unknown"}"+(result.ExitCode==0&&tests.Status==TestRunStatus.Failed?"; WARNING: exit code 0 contradicts failed tests":"")+"]\n"+contextResult;
                if(evidence is not null)contextResult="[Process diagnostic: "+evidence+"]\n"+contextResult;
                if(active!=null&&repetitionWarning!=null&&contextResult!=null)contextResult="[Progress warning: "+repetitionWarning+"]\n"+contextResult;
                remainingResultCharacters=Math.Max(0,remainingResultCharacters-Math.Min(modelText.Length,Math.Min(remainingResultCharacters,ToolResultDelivery.ResultCharacters)));
                if(delivery.Partial) LaboratoryDiagnostics.Log($"tool result limited: name={call.Name}, original_chars={result.Text.Length}, sent_chars={delivery.Text.Length}, result_id={correlationId}");
                if(inspect)ContextInspector.Save(Path.Combine(ContextInspector.DirectoryPath,inspectionSession.ToString("N"),requestId.ToString("N"),$"delivery-{correlationId:N}.json"),new{tool=call.Name,result_id=correlationId,original_chars=result.Text.Length,delivered_chars=contextResult?.Length,partial=delivery.Partial,reason=delivery.Partial?"result or group character budget":null,group_remaining=remainingResultCharacters});
                if(project!=null)project.RecordMessage(new{role="tool",tool_call_id=call.Id,content=call.Name=="history_search"&&call.Arguments.TryGetProperty("scope",out var historyScope)&&historyScope.GetString()=="messages"?"Страница истории прочитана. Полный ответ сохранён в history.jsonl.":contextResult});
                if(reflective&&call.Name is not ("history_search" or "memory_read" or "memory_write"))reflection.RecordMessage(new{role="tool",tool_call_id=call.Id,content=contextResult});
                if(structured!=null)structured.RecordMessage(new{role="tool",tool_call_id=call.Id,content=call.Name=="history_search"&&call.Arguments.TryGetProperty("scope",out var structuredScope)&&structuredScope.GetString()=="messages"?"Страница истории прочитана. Полный ответ сохранён в history.jsonl.":contextResult});
                if(active!=null)
                {
                    if(contextMode==AgentContextMode.ActiveMemory&&ActiveMemorySession.Handles(call.Name))
                    {
                        ReviewTrace("memory-tool",new{call.Name,arguments=call.Arguments,result=result.Text,notebook=active.Notebook()});
                        if(call.Name=="memory_write"&&!result.IsError&&notebookChanged&&reviewTracker.MemoryUpdated())
                            ReviewTrace("review-completed",new{notebook=active.Notebook(),counterReset=true});
                    }
                    else if(contextMode==AgentContextMode.ActiveMemory&&ActiveReviewOptions.Enabled&&validationPassed&&result.Outcome!=LaboratoryToolOutcome.Denied)
                    {
                        bool wasPending=reviewTracker.Pending;
                        reviewTracker.WorkCompleted();
                        if(!wasPending&&reviewTracker.Pending)ReviewTrace("interval-reached",new{interval=ActiveReviewOptions.Interval});
                        else ReviewTrace("work-completed",new{call.Name});
                    }
                }
                workspace.RecordOperation(new LaboratoryOperation{CorrelationId=correlationId,RequestId=requestId,Actor="BrainBox",ModelName=modelName,Tool=call.Name,Status=result.Status??(result.IsError?"Failed":"Succeeded"),Outcome=result.Outcome.ToString(),ErrorKind=result.ErrorKind??(result.IsError?result.Outcome.ToString().ToLowerInvariant():null),ExitCode=result.ExitCode,ResolvedPath=result.ResolvedPath,WorkingDirectory=result.WorkingDirectory,StandardOutputReference=result.StandardOutputReference,StandardErrorReference=result.StandardErrorReference,StateChanged=result.StateChanged,Target=result.Target,Parameters=call.Arguments.GetRawText(),Result=result.Text,Before=result.Before,After=result.After,IsError=result.IsError,DiagnosticStage="tool_execution_result",AgentStep=step,TurnId=turnId,ToolCallIndex=thisCallIndex,ToolCallId=call.Id,ToolCallCount=response.ToolCalls.Count,DurationMilliseconds=(long)toolClock.Elapsed.TotalMilliseconds,MetricAvailability=result.ExecutionDurationMilliseconds is null?"total tool elapsed measured; isolated process execution duration unavailable":"total tool elapsed and child process execution duration measured",PermissionStatus=result.PermissionDecision??observedPermissionStatus,ExecutionDurationMilliseconds=result.ExecutionDurationMilliseconds,FailurePhase=result.FailurePhase,ExceptionType=result.ExceptionType,ExceptionHResult=result.ExceptionHResult,DiagnosticDetail=result.DiagnosticDetail,ResultSentToModel=contextResult,ResultTruncatedBeforeModel=delivery.Partial});
                if(result.Outcome==LaboratoryToolOutcome.Denied)
                {
                    LaboratoryDiagnostics.Log($"agent request stopped after user denied execution: tool={call.Name}, request_id={requestId}");
                    Trace("agent_decision",step,turnId,"laboratory_agent","StoppedAfterPermissionDenied",target:call.Name,result:"Denied result was not sent as a tool message; task cycle stopped.",correlationId:correlationId,callIndex:thisCallIndex,callId:call.Id,permissionStatus:result.PermissionDecision??"Denied");
                    StatusChanged?.Invoke(this,AppText.StatusIdle);
                    return taskGuard.FormatFactualResult(LaboratoryCompletionDecision.ExecutionDenied,string.Empty);
                }
                if(reflective&&call.Name is not ("history_search" or "memory_read" or "memory_write")&&contextResult!=null)
                {
                    int operationId=reflection.RecordOperation(!result.IsError&&result.Outcome!=LaboratoryToolOutcome.Denied);
                    contextResult=$"[operation_{operationId}]\n"+contextResult;
                    active!.Record("operation-evidence",new{operationId,call.Name,success=!result.IsError,result.Outcome});
                }
                completedToolResults.Add(new {role="tool",tool_call_id=call.Id,content=contextResult});
                completedSummary.Add($"{call.Name}: {contextResult}");
                memoryOutcomes.Add($"{call.Name}: {result.Outcome}; цель={result.Target}; путь={result.ResolvedPath??"n/a"}; cwd={result.WorkingDirectory??"n/a"}; exit={result.ExitCode?.ToString()??"n/a"}; {(result.IsError||call.Name is "python_environment" or "run_process"?result.Text[..Math.Min(180,result.Text.Length)].Replace('\n',' '):string.Empty)}");
                token.ThrowIfCancellationRequested();
                StatusChanged?.Invoke(this,ThinkingStatus);
                if(supplements?.HasPending==true){interrupted=true;break;}
            }
            if(contextMode==AgentContextMode.ActiveMemory&&reviewTracker.AwaitingResponse)
                ReviewTrace("instruction-ignored",new{reason="no successful memory_write in response"});
            if(interrupted)
            {
                // The assistant tool_calls message is deliberately not retained: it may contain calls never started.
                var interruption=new {role="user",content="Системная заметка: до вмешательства пользователя завершены операции:\n"+string.Join("\n",completedSummary)+"\nНовые вызовы инструментов из предыдущего ответа не запускались."};
                messages.Add(interruption);adaptive?.AddMessage(interruption);
                if(active!=null)
                {
                    active.Record("interruption",interruption);
                    messages.Clear();messages.AddRange(activeBase);
                    if(reflective){reflection.LastGroup=new List<object>{interruption};reflection.Pending=modules.AnalysisAfterError||modules.PeriodicAnalysis;}
                    if(reflective)if(modules.WorkingMemory&&(reflection.Version>0||evidenceMode))messages.Add(new{role="user",content=WorkingMessage()});
                    else if(structured!=null){messages.Add(new {role="user",content="MEMORY INDEX и TASK (данные):\n"+ModelContextJson.Serialize(new{index=structured.Index(),task=structured.Task()})});messages.AddRange(structuredWorking);messages.AddRange(structuredMemory);}
                    else if(project!=null)messages.Add(new {role="user",content="Состояние проекта и задачи (данные):\n"+ProjectStateMemory.Serialize(project.Context())});
                    else messages.Add(new {role="user",content="Записная книжка (данные):\n"+active.Notebook()});
                    messages.Add(interruption);
                }
                LaboratoryDiagnostics.Log($"tool turn safely interrupted after {completedToolResults.Count} completed operation(s)");
                continue;
            }
            if(response.ToolCalls.Any(c=>c.Name is not ("history_search" or "memory_read" or "memory_write" or "project_state_read" or "project_state_write")))workIterations++;
            if(ExecutionOptions.MaxRepeats>=4&&actionMonitor.UnproductiveRepeats>=ExecutionOptions.MaxRepeats)
            {
                LaboratoryDiagnostics.Log($"agent stopped: repeated actions without progress ({actionMonitor.UnproductiveRepeats})");
                return $"[Задача остановлена после {actionMonitor.UnproductiveRepeats} повторений без прогресса. Проверьте причину в журнале.]";
            }
            var turnMessages=new List<object>{active!=null?ActiveMemorySession.ReadableAssistantMessage(response.Message):response.Message};turnMessages.AddRange(completedToolResults);
            if(progressWarnings.Count>0&&active==null){turnMessages.Add(new {role="user",content="Диагностика BrainBox: несколько одинаковых результатов без видимого продвижения. Проверь первопричину и пересмотри стратегию, если повтор не является необходимым ожиданием или проверкой. " + string.Join(" ",progressWarnings)});LaboratoryDiagnostics.Log($"agent progress notice sent: count={progressWarnings.Count}");}
            messages.AddRange(turnMessages);
            if(active!=null)
            {
                active.Record("completed-group",new{messages=turnMessages});
                messages.Clear();messages.AddRange(activeBase);
                if(reflective)
                    {
                        reflection.LastGroup=new List<object>(turnMessages);
                        reflection.CycleHistory.AddRange(turnMessages);reflection.AllHistory.AddRange(turnMessages);reflection.Groups.Add(new List<object>(turnMessages));
                        if(response.ToolCalls.Any(c=>c.Name is not ("history_search" or "memory_read" or "memory_write"))){reflection.Iterations++;reflection.WorkOperations++;}
                        reflection.Pending=(modules.PeriodicAnalysis&&reflection.Iterations>=Math.Clamp(modules.AnalysisInterval,1,100))||(modules.AnalysisAfterError&&groupFailed)||(modules.AnalysisOnRepetition&&progressWarnings.Count>0);
                        reflection.RecordMessage(ActiveMemorySession.ReadableAssistantMessage(response.Message));
                        active.Record("reflection-work",new{messages=turnMessages});
                    }
                    else if(structured!=null)
                    {
                        if(response.ToolCalls.All(c=>c.Name is "memory_read" or "memory_write" or "history_search"))structuredMemory.AddRange(turnMessages);
                        else {structuredWorking=new List<object>(turnMessages);structuredMemory.Clear();}
                        messages.Add(new {role="user",content="MEMORY INDEX и TASK (данные):\n"+ModelContextJson.Serialize(new{index=structured.Index(),task=structured.Task()})});
                        messages.AddRange(structuredWorking);messages.AddRange(structuredMemory);
                    }
                    else if(project!=null)messages.Add(new {role="user",content="Состояние проекта и задачи (данные):\n"+ProjectStateMemory.Serialize(project.Context())});
                else if(!reflective&&!notebookInLastGroup)messages.Add(new {role="user",content="Записная книжка (данные):\n"+active.Notebook()});
                if(reflective)
                {
                    if(modules.WorkingMemory&&(reflection.Version>0||evidenceMode))messages.Add(new{role="user",content=WorkingMessage()});
                    messages.AddRange(modules.Context switch{ContextStrategy.FullHistory=>reflection.AllHistory,ContextStrategy.CurrentCycle=>reflection.CycleHistory,ContextStrategy.RecentIterations=>reflection.RecentHistory(modules.RecentIterations),_=>reflection.LastGroup});
                }
                else if(structured==null)messages.AddRange(turnMessages.Take(response.ToolCalls.Count+1));
                continue;
            }
            if(adaptive!=null){adaptive.CompleteGroup(turnMessages);archive!.Record("completed-group",new{messages=turnMessages});continue;}
            if(contextMode==AgentContextMode.Compacted)recentTurns.Enqueue((turnMessages,memoryOutcomes));
            if(contextMode==AgentContextMode.Compacted&&recentTurns.Count>4)
            {
                var old=recentTurns.Dequeue();foreach(var item in old.Messages){var index=messages.FindIndex(message=>ReferenceEquals(message,item));if(index>=0){if(inspect)lineage.Removed(item,"agent turn older than four retained turns");messages.RemoveAt(index);}}
                foreach(var outcome in old.Outcomes){priorOutcomes.Enqueue(outcome.Length>500?outcome[..500]:outcome);while(priorOutcomes.Count>40)priorOutcomes.Dequeue();}
                if(memoryMessage!=null){if(inspect)lineage.Removed(memoryMessage,"replaced by refreshed factual summary");messages.Remove(memoryMessage);}
                memoryMessage=new {role="user",content="Фактические результаты ранее выполненных действий (не повторяй успешные изменения без причины):\n"+string.Join("\n",priorOutcomes)};
                messages.Add(memoryMessage);
                LaboratoryDiagnostics.Log($"agent context compacted: kept_turns={recentTurns.Count}, summary_items={priorOutcomes.Count}");
            }
        }
    }
    static void LogToolArgumentParseFailure(string modelName,long step,TimeSpan elapsed,ToolArgumentParseException error,string phase="model turn")
        =>LaboratoryDiagnostics.Log($"{phase} {step} invalid tool arguments: model={modelName}, max_tokens={error.MaxTokens}, elapsed={elapsed.TotalSeconds:0.0}s, finish={error.FinishReason??"null"}, prompt_tokens={error.PromptTokens?.ToString()??"null"}, completion_tokens={error.CompletionTokens?.ToString()??"null"}, tool_calls={error.ToolCallCount}, tool={error.ToolName}, arguments_length={error.ArgumentsLength}, parser={error.ParserErrorType}, line={error.LineNumber?.ToString()??"null"}, byte_position={error.BytePosition?.ToString()??"null"}, safe_fragment={error.SafeArgumentsFragment}");
    static string OperationStatus(string tool)=>tool switch{"list_files"=>AppText.Pick("Разработка: просмотр файлов","Dev: listing files"),"read_file"=>AppText.Pick("Разработка: чтение файла","Dev: reading file"),"write_file"=>AppText.Pick("Разработка: создание файла","Dev: creating file"),"replace_text" or "replace_file"=>AppText.Pick("Разработка: изменение файла","Dev: editing file"),"delete_file"=>AppText.Pick("Разработка: удаление файла","Dev: deleting file"),"move_file"=>AppText.Pick("Разработка: перемещение файла","Dev: moving file"),"create_directory"=>AppText.Pick("Разработка: создание папки","Dev: creating folder"),"run_process"=>AppText.Pick("Разработка: выполнение программы","Dev: running program"),_=>AppText.Pick("Разработка: работа с файлами","Dev: working with files")};
    static bool IsLegacyTool(object definition)
        =>JsonSerializer.SerializeToElement(definition).GetProperty("function").GetProperty("name").GetString() is "apply_patch" or "move_file";
    internal static IReadOnlyList<object> Definitions()=>RegisteredDefinitions().Where(d=>!IsLegacyTool(d)).ToArray();
    internal static IReadOnlyList<object> LegacyDefinitions()=>RegisteredDefinitions().Where(IsLegacyTool).ToArray();
    static IReadOnlyList<object> RegisteredDefinitions()=>new object[]{
        Tool("list_files","Обзор каталога. Пути items относительно workspace_root, даже при заданном path. Служебные каталоги показываются без обхода. depth 1–8, offset и limit для страниц.",new {type="object",properties=new {path=new {type="string"},depth=new {type="integer"},offset=new {type="integer"},limit=new {type="integer"},pattern=new {type="string"},extension=new {type="string"}},additionalProperties=false}),
        Tool("read_file","Читает существующий текстовый файл. Относительный path считается от workspace root; абсолютный путь допустим внутри него при включённом ограничении рабочей папкой.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("write_file","Создаёт новый текстовый файл и отсутствующие родительские каталоги. Не перезаписывает существующий файл; для него используй replace_text или replace_file. При включённом ограничении путь должен оставаться внутри workspace.",new {type="object",properties=new {path=new {type="string"},content=new {type="string"}},required=new[]{"path","content"},additionalProperties=false}),
        Tool("replace_text","Точная замена одного old_text или строк start_line..end_line включительно с точным expected_text. Укажи только один способ. Строки с 1; expected_text может включать последний перевод строки. Пустой new_text удаляет диапазон. При отказе вернёт диагностику.",new {type="object",properties=new {path=new {type="string"},old_text=new {type="string"},start_line=new {type="integer"},end_line=new {type="integer"},expected_text=new {type="string"},new_text=new {type="string"}},required=new[]{"path","new_text"},additionalProperties=false}),
        Tool("replace_file","Полностью заменяет содержимое существующего текстового файла. Идентичное содержимое не переписывает и сообщает об отсутствии изменений.",new {type="object",properties=new {path=new {type="string"},content=new {type="string"}},required=new[]{"path","content"},additionalProperties=false}),
        Tool("delete_file","Удаляет существующий файл по правилам текущего ограничения рабочей папкой.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("move_file","Перемещает или переименовывает файл. Не перезаписывает назначение; целевой каталог должен существовать.",new {type="object",properties=new {source_path=new {type="string"},destination_path=new {type="string"}},required=new[]{"source_path","destination_path"},additionalProperties=false}),
        Tool("create_directory","Создаёт каталог и отсутствующие родительские каталоги. Если каталог уже есть, возвращает AlreadyExists без изменения состояния.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("find_files","Поиск имён по подстроке или glob. Служебные каталоги пропускаются. offset и limit задают страницу.",new {type="object",properties=new {pattern=new {type="string"},path=new {type="string"},depth=new {type="integer"},offset=new {type="integer"},limit=new {type="integer"}},required=new[]{"pattern"},additionalProperties=false}),
        Tool("search_text","Поиск текста в исходниках. offset и limit задают страницу совпадений.",new {type="object",properties=new {query=new {type="string"},path=new {type="string"},depth=new {type="integer"},offset=new {type="integer"},limit=new {type="integer"}},required=new[]{"query"},additionalProperties=false}),
        Tool("file_info","Возвращает размер, расширение и дату изменения файла.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("compare_files","Сравнивает два текстовых файла и возвращает краткий diff.",new {type="object",properties=new {left_path=new {type="string"},right_path=new {type="string"}},required=new[]{"left_path","right_path"},additionalProperties=false}),
        Tool("read_lines","Читает строки файла по path, нумерация с 1, пробелы сохраняются. Или читает сохранённый результат инструмента по result_id. offset_chars задаёт смещение в символах, max_chars ограничивает объём. С result_id параметр stream выбирает stdout или stderr процесса; без stream читается общий результат.",new {type="object",properties=new {path=new {type="string"},start_line=new {type="integer"},count=new {type="integer"},result_id=new {type="string"},offset_chars=new {type="integer"},max_chars=new {type="integer"},stream=new {type="string",@enum=new[]{"stdout","stderr"}}},additionalProperties=false}),
        Tool("binary_info","Возвращает размер и первые байты бинарного файла, не загружая всё содержимое.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("copy_path","Копирует файл или каталог; целевой путь не должен существовать. Символические ссылки и junctions не копируются.",new {type="object",properties=new {source_path=new {type="string"},destination_path=new {type="string"}},required=new[]{"source_path","destination_path"},additionalProperties=false}),
        Tool("move_path","Перемещает файл или каталог. Автоматически создаёт отсутствующие родительские каталоги назначения. Не перезаписывает существующее назначение.",new {type="object",properties=new {source_path=new {type="string"},destination_path=new {type="string"}},required=new[]{"source_path","destination_path"},additionalProperties=false}),
        Tool("delete_directory","Удаляет каталог со всем содержимым, если в дереве нет символических ссылок/junctions. Используй осторожно.",new {type="object",properties=new {path=new {type="string"}},required=new[]{"path"},additionalProperties=false}),
        Tool("apply_patch","Совместимый с прежними запросами псевдоним точечной замены; для новых вызовов предпочитай replace_text. Заменяет ровно одно вхождение контекста.",new {type="object",properties=new {path=new {type="string"},old_text=new {type="string"},new_text=new {type="string"}},required=new[]{"path","old_text","new_text"},additionalProperties=false}),
        Tool("process_status","Проверяет состояние процесса, запущенного лабораторией.",new {type="object",properties=new {pid=new {type="integer"}},required=new[]{"pid"},additionalProperties=false}),
        Tool("process_output","Получает новые порции stdout и stderr фонового процесса по pid. После чтения позиция каждого потока продвигается; следующий вызов вернёт следующие данные.",new {type="object",properties=new {pid=new {type="integer"}},required=new[]{"pid"},additionalProperties=false}),
        Tool("process_stdin","Передаёт текст в stdin фонового процесса.",new {type="object",properties=new {pid=new {type="integer"},text=new {type="string"}},required=new[]{"pid","text"},additionalProperties=false}),
        Tool("stop_process","Останавливает запущенный лабораторией процесс.",new {type="object",properties=new {pid=new {type="integer"}},required=new[]{"pid"},additionalProperties=false}),
        Tool("run_process","Запускает команду. working_directory задаёт cwd (относительный путь от workspace root или допустимый абсолютный путь; предыдущие команды и python_environment не меняют базу). Для CMD/PowerShell используй executable и отдельные элементы arguments. При включённом ограничении доступны доверенные интерпретаторы и .exe проекта; иначе доступны установленные программы и абсолютные пути. background=true возвращает PID; затем process_status, process_output, process_stdin, stop_process. Без полного доступа запуск подтверждается пользователем.",new {type="object",properties=new {executable=new {type="string"},arguments=new {type="array",items=new {type="string"}},working_directory=new {type="string"},output_encoding=new {type="string",@enum=new[]{"utf-8","windows-1251","cp866"}},timeout_seconds=new {type="integer"},background=new {type="boolean"},stdin=new {type="string"},environment=new {type="object",additionalProperties=new {type="string"}}},required=new[]{"executable"},additionalProperties=false}),
        Tool("tool_help","Запускает справку известной программы через тот же контролируемый процессный маршрут, что и run_process. Укажи executable и при необходимости topic. Рабочая директория по умолчанию — workspace root; команда может потребовать подтверждение и доступность в текущем режиме доступа.",new {type="object",properties=new {executable=new {type="string"},topic=new {type="string"}},required=new[]{"executable"},additionalProperties=false}),
        Tool("python_environment","Управляет Python через uv. project_path относительно workspace root, по умолчанию '.'. environment_path относительно корня проекта, по умолчанию '.venv'. working_directory относительно корня проекта, по умолчанию корень проекта. run запускает интерпретатор напрямую, активация не нужна. check показывает версию и пути.",new {type="object",properties=new {action=new {type="string",@enum=new[]{"discover","create","install","check","run"}},project_path=new {type="string"},environment_path=new {type="string"},working_directory=new {type="string"},timeout_seconds=new {type="integer"},python_version=new {type="string"},packages=new {type="array",items=new {type="string"}},arguments=new {type="array",items=new {type="string"}}},required=new[]{"action"},additionalProperties=false})};
    static object Tool(string name,string description,object parameters)=>new {type="function",function=new {name,description,parameters}};
}
