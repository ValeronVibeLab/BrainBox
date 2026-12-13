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
    public string RootPath { get; }
    public string ProjectName=>new DirectoryInfo(RootPath).Name;
    public ObservableCollection<LaboratoryOperation> Operations { get; }=new();
    readonly LaboratoryHistoryStore history;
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
                _=>new LaboratoryToolResult("ERROR: unsupported tool",".",IsError:true)
            };
            Changed?.Invoke(this,EventArgs.Empty);return result;
        }
        catch(Exception ex){return new($"ERROR: {ex.Message}",TryTarget(arguments),IsError:true);}
    }
    LaboratoryToolResult ReadFile(JsonElement args){var relative=Required(args,"path");var path=SafeFilePath(relative);if(!File.Exists(path))return new("ERROR: file not found",relative,IsError:true);if(new FileInfo(path).Length>100_000)return new("ERROR: file is too large for the laboratory reader",relative,IsError:true);var text=File.ReadAllText(path);return new(text,relative);}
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
    string SafeFilePath(string relative)
    {
        var full=SafeProjectPath(relative);if(!AllowedExtensions.Contains(Path.GetExtension(full)))throw new InvalidOperationException("file extension is not allowed");return full;
    }
    string SafeDirectoryPath(string relative)=>SafeProjectPath(relative);
    string SafeProjectPath(string relative)
    {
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
    static readonly string[] ToolNameList=["list_files","read_file","write_file","replace_text","replace_file","delete_file","move_file","create_directory","run_process"];
    public bool Enabled { get; set; }
    public bool FullAccessEnabled { get; set; }
    public string CurrentModelName { get; set; }="Модель";
    public IReadOnlyList<string> AvailableToolNames=>ToolNameList;
    public string ModelName=>AppText.DefaultModelLabel;
    public string ThinkingStatus=>AppText.StatusPlanning;
    public event EventHandler<string>? StatusChanged;
    public Func<LaboratoryExecutionRequest,CancellationToken,Task<bool>>? ExecutionApprovalAsync { get; set; }
    public LaboratoryWorkspace Workspace=>workspace;
    public UsageSummary LastUsage { get; private set; } = new(0,0);
    public LaboratoryAgent(HybridModelEngine server,LaboratoryWorkspace workspace){this.server=server;this.workspace=workspace;processRunner=new LaboratoryProcessRunner(workspace.RootPath);}
    public async Task<string> RunAsync(IReadOnlyList<ChatMessage> context,CancellationToken token,LaboratorySupplementQueue? supplements=null)
    {
        LastUsage=new(0,0);
        var tools=Definitions();var messages=new List<object>();
        var systemMessage=context.FirstOrDefault(message=>message.role=="system");
        if(systemMessage!=null)messages.Add(new {systemMessage.role,systemMessage.content});
        foreach(var message in context.Where(message=>message.role!="system").TakeLast(8))messages.Add(new {message.role,message.content});
        var safety="\n\n# Лаборатория BrainBox\nРаботай только с предоставленными инструментами внутри экспериментального проекта. Для программирования действительно вызывай инструменты, а не просто печатай исходный код в чат. Рабочий порядок: сначала list_files или read_file, затем выбери инструмент изменения: write_file только для нового файла, replace_text для одного точного небольшого фрагмента, replace_file для полной замены существующего файла. После изменения при необходимости вызывай run_process, анализируй stdout, stderr и код завершения. Каждый запуск требует подтверждения пользователя, ограничен временем и может быть отменён. Не утверждай, что действие выполнено или программа проверена, пока не получен успешный результат соответствующего инструмента. Не используй markdown-код вместо вызова инструмента. Интернет и пути вне проекта недоступны.";
        if(messages.FirstOrDefault() is { } first&&first.GetType().GetProperty("role")!=null&&context.FirstOrDefault()?.role=="system")messages[0]=new {role="system",content=safety.Trim()+"\n\n"+context[0].content};else messages.Insert(0,new {role="system",content=safety.Trim()});
        var final=new StringBuilder();var usedTools=false;var forcedRetry=false;var lengthRecoveryUsed=false;var modelName=CurrentModelName;var requestId=Guid.NewGuid();
        var latestUserRequest=context.LastOrDefault(message=>message.role=="user")?.content??string.Empty;
        var taskGuard=new LaboratoryTaskGuard(latestUserRequest);
        var actionMonitor=new LaboratoryActionMonitor();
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
            var completedToolResults=new List<object>();var completedSummary=new List<string>();var interrupted=false;
            foreach(var call in response.ToolCalls)
            {
                var target=LaboratoryWorkspace.DescribeTarget(call.Arguments);var correlationId=Guid.NewGuid();
                LaboratoryDiagnostics.Log($"tool requested: name={call.Name}, target={target}, argument_chars={call.Arguments.GetRawText().Length}");
                workspace.RecordOperation(new LaboratoryOperation{CorrelationId=correlationId,RequestId=requestId,Actor=ModelName,ModelName=modelName,Tool=call.Name,Status="Requested",Target=target,Parameters=call.Arguments.GetRawText(),Result="Запрос"});
                StatusChanged?.Invoke(this,OperationStatus(call.Name));
                var result=call.Name=="run_process"?await processRunner.RunAsync(call.Arguments,ExecutionApprovalAsync,token,FullAccessEnabled):workspace.Execute(call.Name,call.Arguments);
                LaboratoryDiagnostics.Log($"tool completed: name={call.Name}, target={result.Target}, error={result.IsError}, result_chars={result.Text.Length}");
                var repetitionWarning=actionMonitor.Observe(call.Name,call.Arguments.GetRawText(),result.Text,result.IsError);
                if(repetitionWarning!=null)LaboratoryDiagnostics.Log($"agent progress warning: {repetitionWarning}");
                taskGuard.RecordToolResult(call.Name,result.IsError,result.Text);
                workspace.RecordOperation(new LaboratoryOperation{CorrelationId=correlationId,RequestId=requestId,Actor="BrainBox",ModelName=modelName,Tool=call.Name,Status=result.Status??(result.IsError?"Failed":"Succeeded"),Target=result.Target,Parameters=call.Arguments.GetRawText(),Result=result.Text,Before=result.Before,After=result.After,IsError=result.IsError});
                completedToolResults.Add(new {role="tool",tool_call_id=call.Id,content=result.Text});
                completedSummary.Add($"{call.Name}: {result.Text}");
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
            messages.Add(response.Message);
            foreach(var resultMessage in completedToolResults)messages.Add(resultMessage);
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
        Tool("run_process","Запускает программу без cmd/PowerShell, ждёт завершения и возвращает stdout, stderr, exit code, длительность и timeout. Каждый запуск подтверждает пользователь. executable: python/py/dotnet/node либо относительный путь к .exe внутри проекта; arguments — отдельные аргументы, не командная строка; working_directory — относительный каталог проекта; timeout_seconds — 1..60.",new {type="object",properties=new {executable=new {type="string"},arguments=new {type="array",items=new {type="string"}},working_directory=new {type="string"},timeout_seconds=new {type="integer",minimum=1,maximum=60}},required=new[]{"executable","arguments"},additionalProperties=false})};
    static object Tool(string name,string description,object parameters)=>new {type="function",function=new {name,description,parameters}};
}
