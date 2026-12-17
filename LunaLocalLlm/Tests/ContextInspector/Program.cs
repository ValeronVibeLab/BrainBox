using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

if(Environment.GetEnvironmentVariable("BRAINBOX_REAL_REFLECTIVE")=="1"){await RealReflectiveCheck.Run();return;}

var root=Path.Combine(Path.GetTempPath(),"BrainBox-ContextInspector-"+Guid.NewGuid().ToString("N"));
var workspace=Path.Combine(root,"workspace");Directory.CreateDirectory(workspace);
await GgufPlanningChecks.Run(root);
EvidenceContractChecks.Run();
await EvidenceContractChecks.Integration(root);
await EvidenceChecks.Run(root);
await EvidenceRecoveryChecks.Run(root);
var snapshots=Path.Combine(root,"snapshots");
ContextInspector.TestDirectory=snapshots;ContextInspector.Enabled=true;
var supplements=new LaboratorySupplementQueue();
using var handler=new Script(supplements);
using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"operations")));
try
{
    await agent.RunAsync([new ChatMessage("user","Inspect the workspace and report findings.")],CancellationToken.None,supplements);
    var dirs=Directory.GetDirectories(snapshots,"*",SearchOption.AllDirectories).Where(d=>File.Exists(Path.Combine(d,"request.json"))).ToArray();
    if(dirs.Length!=handler.Bodies.Count)throw new Exception("Request count mismatch");
    foreach(var dir in dirs)
    {
        using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(dir,"request.json")));
        var body=doc.RootElement.GetProperty("data").GetProperty("utf8_body").GetString();
        if(body==null||!handler.Bodies.Contains(body))throw new Exception("Snapshot differs from transmitted bytes");
        if(!File.Exists(Path.Combine(dir,"response.json")))throw new Exception("Missing response");
    }
    if(dirs.Length<6)throw new Exception("Compaction not reached");
    if(!Directory.GetFiles(snapshots,"history.json",SearchOption.AllDirectories).Any(f=>File.ReadAllText(f).Contains("older than four")))throw new Exception("Compaction not recorded");
    if(!handler.Bodies.Any(b=>b.Contains("additional diagnostic instruction")))throw new Exception("Supplement not sent");
    Console.WriteLine($"PASS: {dirs.Length} actual HTTP bodies matched snapshots; tool failure, supplement and compaction exercised. Output: {root}");
    using var fullHandler=new Script(new LaboratorySupplementQueue());
    using var fullHttp=new HttpClient(fullHandler){BaseAddress=new Uri("http://localhost")};
    var fullEngine=new HybridModelEngine();fullEngine.UseDiagnosticClient(fullHttp);
    var fullAgent=new LaboratoryAgent(fullEngine,new LaboratoryWorkspace(Path.Combine(root,"full-workspace"),Path.Combine(root,"full-operations"))){ContextMode=AgentContextMode.FullHistory};
    await fullAgent.RunAsync([new ChatMessage("user","Inspect the workspace and report findings.")],CancellationToken.None);
    var last=fullHandler.Bodies.Last();
    if(last.Contains("Фактические результаты ранее выполненных действий")||!last.Contains("call1")||!last.Contains("call6"))throw new Exception("Full history was compacted");
    Console.WriteLine("PASS: Full History retains earlier calls and results without summary.");
    using var smallHandler=new Script(new LaboratorySupplementQueue()){TokenCount=131072};
    using var smallHttp=new HttpClient(smallHandler){BaseAddress=new Uri("http://localhost")};
    var smallEngine=new HybridModelEngine();smallEngine.UseDiagnosticClient(smallHttp);
    try { await new LaboratoryAgent(smallEngine,new LaboratoryWorkspace(Path.Combine(root,"small-workspace"),Path.Combine(root,"small-operations"))){ContextMode=AgentContextMode.FullHistory}.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);throw new Exception("Context limit not enforced"); }
    catch(LaboratoryGenerationLimitException) { if(smallHandler.Bodies.Count!=0)throw new Exception("Completion sent after context limit"); }
    Console.WriteLine("PASS: Full History pauses before completion when context is exhausted.");
    foreach(bool failFirst in new[]{false,true})
    {
        using var adaptiveHandler=new AdaptiveScript(failFirst);
        using var adaptiveHttp=new HttpClient(adaptiveHandler){BaseAddress=new Uri("http://localhost")};
        var adaptiveEngine=new HybridModelEngine();adaptiveEngine.UseDiagnosticClient(adaptiveHttp);
        var adaptiveAgent=new LaboratoryAgent(adaptiveEngine,new LaboratoryWorkspace(Path.Combine(root,"adaptive-workspace"),Path.Combine(root,"adaptive-operations")))
        {ContextMode=AgentContextMode.AdaptiveMemory,AdaptiveOptions=new(true,2,2048),AdaptiveArchiveRoot=Path.Combine(root,"memory")};
        await adaptiveAgent.RunAsync([new ChatMessage("user","Original task")],CancellationToken.None);
        if(adaptiveHandler.Reviews<1)throw new Exception("No review");
        if(failFirst&&!adaptiveHandler.AfterFailureRetained)throw new Exception("Failed review lost history");
        if(!adaptiveHandler.AfterSuccessCleared)throw new Exception("Accepted review did not clear covered turns");
        if(!adaptiveHandler.AllAgentRequests.All(b=>b.Contains("Original task")))throw new Exception("Task lost");
    }
    Console.WriteLine("PASS: Adaptive Memory success and failure preserve correct boundaries.");
    using var manualHandler=new AdaptiveScript(false);
    using var manualHttp=new HttpClient(manualHandler){BaseAddress=new Uri("http://localhost")};
    var manualEngine=new HybridModelEngine();manualEngine.UseDiagnosticClient(manualHttp);
    var manualAgent=new LaboratoryAgent(manualEngine,new LaboratoryWorkspace(Path.Combine(root,"manual-workspace"),Path.Combine(root,"manual-operations")))
    {ContextMode=AgentContextMode.AdaptiveMemory,AdaptiveOptions=new(true,100,2048),AdaptiveArchiveRoot=Path.Combine(root,"memory")};
    manualHandler.FirstAgentRequest=manualAgent.RequestMemoryReview;
    await manualAgent.RunAsync([new ChatMessage("user","Original task")],CancellationToken.None);
    if(manualHandler.Reviews!=1)throw new Exception("Manual review missing");
    Console.WriteLine("PASS: Manual review at group boundary.");

    var activeStore=new ActiveMemorySession(Path.Combine(root,"active-store"),Guid.NewGuid());
    activeStore.Record("message",new{role="user",content="Подтверждённый факт"});
    activeStore.Record("initial-context",new{messages="SYSTEM SECRET",tools="TOOL DEFINITIONS"});
    activeStore.Record("tool-result",new{Name="read_file",arguments=new{path="Подтверждённый.txt"},result=new{Text="Ошибка проверки"}});
    string Execute(string name,object args)
    {
        using var json=JsonDocument.Parse(JsonSerializer.Serialize(args));
        return activeStore.Execute(name,json.RootElement);
    }
    string first=Execute("memory_write",new{text="Первый факт"});
    string second=Execute("memory_write",new{text="Второй факт"});
    using var firstDoc=JsonDocument.Parse(first);
    using var secondDoc=JsonDocument.Parse(second);
    string firstId=firstDoc.RootElement.GetProperty("id").GetString()!;
    string secondId=secondDoc.RootElement.GetProperty("id").GetString()!;
    if(firstDoc.RootElement.GetProperty("status").GetString()!="created"||secondDoc.RootElement.GetProperty("status").GetString()!="created")throw new Exception("Automatic creation confirmation failed");
    Execute("memory_write",new{id=firstId,text="Исправленный факт"});
    if(!Execute("memory_read",new{id=secondId}).Contains("text")||!activeStore.Notebook().Contains("Второй факт")||!activeStore.Notebook().Contains("Исправленный факт"))throw new Exception("Independent edit failed");
    using var created=JsonDocument.Parse(Execute("memory_write",new{id="project_analysis",text="Анализ проекта"}));
    if(created.RootElement.GetProperty("status").GetString()!="created"||created.RootElement.GetProperty("id").GetString()!="project_analysis")throw new Exception("Named creation failed");
    using var updated=JsonDocument.Parse(Execute("memory_write",new{id="project_analysis",text="Обновлённый анализ"}));
    if(updated.RootElement.GetProperty("status").GetString()!="updated"||updated.RootElement.GetProperty("id").GetString()!="project_analysis"||!activeStore.Notebook().Contains("Обновлённый анализ"))throw new Exception("Named update failed");
    if(!activeStore.Notebook().Contains("Второй факт")||firstId.Length!=32||secondId.Length!=32)throw new Exception("Automatic ids or unrelated records lost");
    using var found=JsonDocument.Parse(Execute("history_search",new{query="Подтверждённый",neighbors=1,limit=1}));
    if(found.RootElement.GetArrayLength()!=1)throw new Exception("Unicode search failed");
    var operation=found.RootElement[0];
    if(operation.EnumerateObject().Count()!=4||operation.GetProperty("tool").GetString()!="read_file"||operation.GetProperty("result").GetString()!="Ошибка проверки")throw new Exception("Invalid operation projection");
    for(int i=0;i<6;i++)activeStore.Record("tool-result",new{Name="list_files",arguments=new{index=i},result=new{Text="result "+i}});
    activeStore.Record("tool-result",new{Name="memory_read",arguments=new{},result=new{Text="private memory"}});
    using var recent=JsonDocument.Parse(Execute("history_search",new{recent=true,limit=5}));
    if(recent.RootElement.GetArrayLength()!=5||recent.RootElement[0].GetProperty("number").GetInt32()!=7||recent.RootElement.GetRawText().Contains("SYSTEM SECRET")||recent.RootElement.GetRawText().Contains("TOOL DEFINITIONS"))throw new Exception("Recent operations projection failed");
    string longCode=string.Concat(Enumerable.Repeat("def пример(): return 'Привет'\n",2000));
    activeStore.Record("tool-result",new{Name="read_file",arguments=new{path="code.py"},result=new{Text=longCode}});
    using var shortened=JsonDocument.Parse(Execute("history_search",new{recent=true,limit=1}));
    var partial=shortened.RootElement[0].GetProperty("result");
    if(partial.GetProperty("complete").GetBoolean()||partial.GetProperty("total_chars").GetInt32()!=longCode.Length)throw new Exception("Truncation not declared");
    using var full=JsonDocument.Parse(Execute("history_search",new{operation=8}));
    if(full.RootElement[0].GetProperty("result").GetString()!=longCode)throw new Exception("Original result lost");
    using var page=JsonDocument.Parse(Execute("history_search",new{operation=8,offset=10,length=20}));
    if(page.RootElement[0].GetProperty("result").GetProperty("text").GetString()!=longCode.Substring(10,20))throw new Exception("Result paging failed");
    if(!File.ReadAllText(Path.Combine(activeStore.DirectoryPath,"history.jsonl")).Contains("Ошибка проверки"))throw new Exception("History lost");
    using var activeHandler=new AdaptiveScript(false);
    using var activeHttp=new HttpClient(activeHandler){BaseAddress=new Uri("http://localhost")};
    var activeEngine=new HybridModelEngine();activeEngine.UseDiagnosticClient(activeHttp);
    var activeAgent=new LaboratoryAgent(activeEngine,new LaboratoryWorkspace(Path.Combine(root,"active-workspace"),Path.Combine(root,"active-operations")))
    {ContextMode=AgentContextMode.ActiveMemory,ActiveArchiveRoot=Path.Combine(root,"active-runs")};
    await activeAgent.RunAsync([new ChatMessage("user","Original task")],CancellationToken.None);
    if(activeHandler.Reviews!=0||activeHandler.AllAgentRequests.Count<4)throw new Exception("Unexpected automatic review");
    var third=activeHandler.AllAgentRequests[2];
    if(third.Contains("call1")||!third.Contains("call2")||!third.Contains("Original task"))throw new Exception("Active context boundary invalid");
    Console.WriteLine("PASS: Active Memory minimal context, history search and independent notebook edits.");

    foreach(bool enabled in new[]{true,false})
    {
        using var reviewHandler=new ReviewScript();
        using var reviewHttp=new HttpClient(reviewHandler){BaseAddress=new Uri("http://localhost")};
        var reviewEngine=new HybridModelEngine();reviewEngine.UseDiagnosticClient(reviewHttp);
        var reviewAgent=new LaboratoryAgent(reviewEngine,new LaboratoryWorkspace(Path.Combine(root,"review-workspace"),Path.Combine(root,"review-operations")))
        {ContextMode=AgentContextMode.ActiveMemory,ActiveReviewOptions=new(enabled,5),ActiveArchiveRoot=Path.Combine(root,"review-runs")};
        await reviewAgent.RunAsync([new ChatMessage("user","Original task")],CancellationToken.None);
        var expected=enabled?new[]{false,false,false,false,false,false,true,true,false}:new[]{false,false,false,false,false,false,false,false,false};
        if(!reviewHandler.Instructions.Take(9).SequenceEqual(expected))throw new Exception("Periodic instruction boundary invalid: "+string.Join(",",reviewHandler.Instructions));
        if(!reviewHandler.NotebookSeen||!reviewHandler.WriteConfirmed)throw new Exception("Created memory missing from next request");
    }
    var tracker=new ActiveReviewTracker(new(true,5));
    for(int i=0;i<5;i++)tracker.WorkCompleted();
    if(!tracker.InstructionSent()||!tracker.InstructionSent()||!tracker.MemoryUpdated()||tracker.Operations!=0||tracker.InstructionSent())throw new Exception("Review reset failed");
    Console.WriteLine("PASS: Active review interval, memory tool exclusion, ignored instruction, successful reset and disabled mode.");

    string searchWorkspace=Path.Combine(root,"search-workspace");Directory.CreateDirectory(searchWorkspace);
    File.WriteAllText(Path.Combine(searchWorkspace,"snake_game.py"),"print('snake')");
    using var searchHandler=new SearchScript();
    using var searchHttp=new HttpClient(searchHandler){BaseAddress=new Uri("http://localhost")};
    var searchEngine=new HybridModelEngine();searchEngine.UseDiagnosticClient(searchHttp);
    var searchAgent=new LaboratoryAgent(searchEngine,new LaboratoryWorkspace(searchWorkspace,Path.Combine(root,"search-operations")))
    {ContextMode=AgentContextMode.ActiveMemory,ActiveArchiveRoot=Path.Combine(root,"search-runs"),ActiveReviewOptions=new(false)};
    await searchAgent.RunAsync([new ChatMessage("user","Inspect snake_game")],CancellationToken.None);
    foreach(var body in searchHandler.SearchBodies)
    {
        using var requestDoc=JsonDocument.Parse(body);
        var lastTool=requestDoc.RootElement.GetProperty("messages").EnumerateArray().Last(m=>m.GetProperty("role").GetString()=="tool");
        using var result=JsonDocument.Parse(lastTool.GetProperty("content").GetString()!);
        if(result.RootElement.ValueKind!=JsonValueKind.Array||result.RootElement.GetArrayLength()==0)throw new Exception("Search output missing");
        foreach(var op in result.RootElement.EnumerateArray())
            if(op.EnumerateObject().Count()!=4||!op.TryGetProperty("number",out _)||!op.TryGetProperty("tool",out _)||!op.TryGetProperty("arguments",out _)||!op.TryGetProperty("result",out _))
                throw new Exception("Unexpected search fields");
        if(!Directory.GetFiles(snapshots,"request.json",SearchOption.AllDirectories).Any(f=>{
            using var snapshot=JsonDocument.Parse(File.ReadAllText(f));
            return snapshot.RootElement.GetProperty("data").GetProperty("utf8_body").GetString()==body;
        }))throw new Exception("Inspector request does not match transmitted body");
    }
    if(searchHandler.SearchBodies.Count!=2)throw new Exception("Both search modes not exercised");
    Console.WriteLine("PASS: Search and recent results verified in transmitted requests and Context Inspector.");

    await ToolEfficiencyChecks.Run(root);
    await ProjectStateChecks.Run(root);
    await StructuredChecks.Run(root);
    await UnicodeSerializationChecks.Run(root);
    await ReflectiveChecks.Run(root);
    await ReflectiveHistoryChecks.Run(root);
    await ModularChecks.Run(root);
    EnvironmentTraversalChecks.Run(root);

    if(Environment.GetEnvironmentVariable("BRAINBOX_FLOW_ROOT") is { } flowRoot)
    {
        string flowWorkspace=Path.Combine(flowRoot,"workspace");Directory.CreateDirectory(flowWorkspace);
        string code=string.Join("\n",Enumerable.Repeat("# Проверка исходного кода\ndef пример():\n    return 'Привет, мир!'\n",300));
        File.WriteAllText(Path.Combine(flowWorkspace,"example.py"),code);
        string capture=Path.Combine(flowRoot,Environment.GetEnvironmentVariable("BRAINBOX_FLOW_PHASE")??"capture");
        Directory.CreateDirectory(capture);
        using var flowHandler=new FlowScript(capture);
        using var flowHttp=new HttpClient(flowHandler){BaseAddress=new Uri("http://localhost")};
        var flowEngine=new HybridModelEngine();flowEngine.UseDiagnosticClient(flowHttp);
        var flowAgent=new LaboratoryAgent(flowEngine,new LaboratoryWorkspace(flowWorkspace,Path.Combine(flowRoot,"operations")))
        {ContextMode=AgentContextMode.ActiveMemory,ActiveArchiveRoot=Path.Combine(flowRoot,"runs"),ActiveReviewOptions=new(false)};
        await flowAgent.RunAsync([new ChatMessage("user","Проверь исходный код проекта.")],CancellationToken.None);
        if(Environment.GetEnvironmentVariable("BRAINBOX_FLOW_PHASE")=="after")
        {
            using var secondRequest=JsonDocument.Parse(File.ReadAllText(Path.Combine(capture,"request-02.json")));
            if(!secondRequest.RootElement.GetProperty("messages").EnumerateArray().Any(m=>m.GetProperty("role").GetString()=="tool"&&m.GetProperty("content").GetString()==code))throw new Exception("Long source was changed");
            using var thirdRequest=JsonDocument.Parse(File.ReadAllText(Path.Combine(capture,"request-03.json")));
            var write=thirdRequest.RootElement.GetProperty("messages").EnumerateArray().Last(m=>m.GetProperty("role").GetString()=="tool");
            using var receipt=JsonDocument.Parse(write.GetProperty("content").GetString()!);
            if(receipt.RootElement.EnumerateObject().Count()!=2)throw new Exception("Write receipt repeats text");
            using var fourthRequest=JsonDocument.Parse(File.ReadAllText(Path.Combine(capture,"request-04.json")));
            if(fourthRequest.RootElement.GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&(c.GetString()??"").StartsWith("Записная книжка (данные):")))throw new Exception("Notebook duplicated beside full read");
            foreach(var file in Directory.GetFiles(capture,"request-*.json"))
            {
                string body=File.ReadAllText(file);
                if(!Directory.GetFiles(snapshots,"request.json",SearchOption.AllDirectories).Any(f=>{
                    using var snap=JsonDocument.Parse(File.ReadAllText(f));
                    return snap.RootElement.GetProperty("data").GetProperty("utf8_body").GetString()==body;
                }))throw new Exception("Flow request differs from Inspector snapshot");
            }
        }
    }

}
finally{ContextInspector.Enabled=false;ContextInspector.TestDirectory=null;}

sealed class Script(LaboratorySupplementQueue supplements):HttpMessageHandler
{
    public List<string> Bodies {get;}=[];
    public int TokenCount {get;init;}=3;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        if(request.RequestUri!.AbsolutePath=="/apply-template")return JsonResponse("{\"prompt\":\"test prompt\"}");
        if(request.RequestUri.AbsolutePath=="/tokenize")return JsonResponse(JsonSerializer.Serialize(new{tokens=new int[TokenCount]}));
        Bodies.Add(await request.Content!.ReadAsStringAsync(token));
        int n=Bodies.Count;
        if(n==2)supplements.Add("additional diagnostic instruction");
        object message=n>=8?new{role="assistant",content="Inspection complete."}:new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="call"+n,type="function",function=new{name=n==3?"read_file":"list_files",arguments=n==3?"{\"path\":\"missing.txt\"}":"{}"}}}};
        var payload=JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason=n>=8?"stop":"tool_calls"}},usage=new{prompt_tokens=100,completion_tokens=20}});
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(payload,Encoding.UTF8,"application/json")};
    }
    static HttpResponseMessage JsonResponse(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
}

sealed class AdaptiveScript(bool failFirst):HttpMessageHandler
{
    public int Reviews {get;private set;}
    public bool AfterFailureRetained {get;private set;}
    public bool AfterSuccessCleared {get;private set;}
    public List<string> AllAgentRequests {get;}=[];
    public Action? FirstAgentRequest {get;set;}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        string path=request.RequestUri!.AbsolutePath;
        if(path=="/apply-template")return Reply("{\"prompt\":\"test\"}");
        if(path=="/tokenize")return Reply("{\"tokens\":[1]}");
        string body=await request.Content!.ReadAsStringAsync(token);
        using var doc=JsonDocument.Parse(body);
        bool review=!doc.RootElement.TryGetProperty("tools",out _);
        object message;
        if(review)
        {
            Reviews++;
            string memory=JsonSerializer.Serialize(new{goal="Original task",confirmedFacts=Array.Empty<string>(),projectState="",significantActions=Array.Empty<string>(),errors=Array.Empty<string>(),failedApproaches=Array.Empty<string>(),unresolvedIssues=Array.Empty<string>(),alternatives=Array.Empty<string>(),nextDirection="",notes=Array.Empty<string>()});
            message=new{role="assistant",content=failFirst&&Reviews==1?"invalid":memory};
        }
        else
        {
            AllAgentRequests.Add(body);
            int n=AllAgentRequests.Count;
            if(n==1)FirstAgentRequest?.Invoke();
            if(failFirst&&Reviews==1&&body.Contains("call1"))AfterFailureRetained=true;
            if(Reviews>=(failFirst?2:1)&&!body.Contains("call1")&&body.Contains("confirmedFacts"))AfterSuccessCleared=true;
            message=n>=7?new{role="assistant",content="Done"}:new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="call"+n,type="function",function=new{name="list_files",arguments="{}"}}}};
        }
        return Reply(JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}}));
    }
    static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
}


sealed class ReviewScript:HttpMessageHandler
{
    public List<bool> Instructions {get;}=[];
    public bool NotebookSeen {get;private set;}
    public bool WriteConfirmed {get;private set;}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        string path=request.RequestUri!.AbsolutePath;
        if(path=="/apply-template")return Reply("{\"prompt\":\"test\"}");
        if(path=="/tokenize")return Reply("{\"tokens\":[1]}");
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        bool instruction=doc.RootElement.GetProperty("messages").EnumerateArray().Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&(c.GetString()??"").Contains("Перед продолжением основной задачи проанализируй"));
        Instructions.Add(instruction);
        int n=Instructions.Count;
        if(n==9)
        {
            var messages=doc.RootElement.GetProperty("messages").EnumerateArray().ToArray();
            NotebookSeen=messages.Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&(c.GetString()??"").Contains("project_analysis")&&(c.GetString()??"").Contains("fact"));
            var tool=messages.Last(m=>m.GetProperty("role").GetString()=="tool");
            using var confirmation=JsonDocument.Parse(tool.GetProperty("content").GetString()!);
            WriteConfirmed=confirmation.RootElement.GetProperty("status").GetString()=="created"&&confirmation.RootElement.GetProperty("id").GetString()=="project_analysis";
        }
        object message;
        if(n>=10)message=new{role="assistant",content="Done"};
        else
        {
            string name=n==2?"memory_read":n==8?"memory_write":"list_files";
            string arguments=n==8?"{\"id\":\"project_analysis\",\"text\":\"fact\"}":"{}";
            message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="review-call"+n,type="function",function=new{name,arguments}}}};
        }
        return Reply(JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}}));
    }
    static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
}

sealed class SearchScript:HttpMessageHandler
{
    int step;
    public List<string> SearchBodies {get;}=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        string path=request.RequestUri!.AbsolutePath;
        if(path=="/apply-template")return Reply("{\"prompt\":\"test\"}");
        if(path=="/tokenize")return Reply("{\"tokens\":[1]}");
        string body=await request.Content!.ReadAsStringAsync(token);
        step++;
        if(step is 3 or 4)SearchBodies.Add(body);
        object message=step>=4?new{role="assistant",content="Done"}:new{role="assistant",content=(string?)null,tool_calls=new[]{new{
            id="search-call"+step,type="function",function=new{name=step==1?"list_files":"history_search",arguments=step==1?"{}":step==2?"{\"query\":\"snake_game\",\"limit\":10}":"{\"recent\":true,\"limit\":5}"}
        }}};
        return Reply(JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}}));
    }
    static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
}

sealed class FlowScript(string capture):HttpMessageHandler
{
    int step;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        string path=request.RequestUri!.AbsolutePath;
        if(path=="/apply-template")return Reply("{\"prompt\":\"test\"}");
        if(path=="/tokenize")return Reply("{\"tokens\":[1]}");
        string body=await request.Content!.ReadAsStringAsync(token);
        File.WriteAllText(Path.Combine(capture,$"request-{++step:D2}.json"),body,new UTF8Encoding(false));
        object message;
        if(step>=6)message=new{role="assistant",content="Готово"};
        else
        {
            string name=step switch{1=>"read_file",2=>"memory_write",3=>"memory_read",4=>"history_search",_=>"history_search"};
            string arguments=step switch{
                1=>"{\"path\":\"example.py\"}",
                2=>JsonSerializer.Serialize(new{id="project_analysis",text="Проверен русский исходный код. Решение подтверждено."},new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}),
                3=>"{}",4=>"{\"query\":\"пример\",\"limit\":5}",_=>"{\"recent\":true,\"limit\":5}"};
            message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="flow"+step,type="function",function=new{name,arguments}}}};
        }
        return Reply(JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}}));
    }
    static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
}
