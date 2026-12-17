using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class EvidenceChecks
{
    static JsonElement Json(string value)=>JsonDocument.Parse(value).RootElement.Clone();
    internal static async Task Run(string root)
    {
        var config=EvidenceMemoryPreset.Create();
        if(config.Validate(true).Count!=0||config.Context!=ContextStrategy.FullHistory||config.AnalysisInterval!=5||
           config.InitialAnalysis||!config.PeriodicAnalysis||!config.VerifyEvidence||!config.ContextInspector||
           config.AutomaticCompletion||config.AnalysisAfterError||config.AnalysisOnRepetition||config.AnalysisBeforeCompletion)
            throw new Exception("Invalid evidence preset");
        if(EvidenceMemoryPreset.Create(9).AnalysisInterval!=9)throw new Exception("Interval ignored");
        var memory=new EvidenceMemory("workspace");
        string claim=memory.Execute("memory_write",Json("""{"section":"Facts","id":"invented","field":"value","value":"passed"}"""));
        if(!claim.StartsWith("ERROR:"))throw new Exception("Invented fact accepted");
        memory.Record("run_process",new LaboratoryToolResult("FAILED","pytest"){ExitCode=0,TestSummary=new(TestRunStatus.Failed,2,1,1)});
        var facts=Json(memory.WorkingJson).GetProperty("facts").EnumerateArray().ToArray();
        if(!facts.Any(f=>f.GetProperty("Kind").GetString()=="test_status"&&f.GetProperty("Value").GetString()=="Failed")||
           facts.Any(f=>f.GetProperty("Kind").GetString()=="test_status"&&f.GetProperty("Value").GetString()=="Passed"))
            throw new Exception("Failed tests treated as passed");
        memory.Record("write_file",new LaboratoryToolResult("OK","a"){ResolvedPath="a",StateChanged=true});
        memory.Record("delete_file",new LaboratoryToolResult("OK","a"){ResolvedPath="a",StateChanged=true});
        if(!Json(memory.WorkingJson).GetProperty("facts").EnumerateArray().Any(f=>f.GetProperty("Status").GetString()=="needs_verification"))
            throw new Exception("Conflict not marked");
        memory.Execute("memory_write",Json("""{"section":"hypotheses","id":"h","field":"value","value":"Possible cause"}"""));
        string before=Json(memory.WorkingJson).GetProperty("facts").GetRawText();
        memory.AcceptAnalysis("""{"hypotheses":{},"intentions":{"next":"Inspect"}}""");
        var after=Json(memory.WorkingJson);
        if(after.GetProperty("facts").GetRawText()!=before||after.GetProperty("hypotheses").EnumerateObject().Any()||
           after.GetProperty("intentions").GetProperty("next").GetString()!="Inspect")
            throw new Exception("Analysis changed facts or restored deleted hypotheses");
        bool rejected=false;try{memory.AcceptAnalysis("""{"facts":[],"hypotheses":{},"intentions":{}}""");}catch(FormatException){rejected=true;}
        if(!rejected)throw new Exception("Analysis could alter facts");
        string diskRoot=Path.Combine(root,"evidence-files");Directory.CreateDirectory(diskRoot);
        var workspace=new LaboratoryWorkspace(diskRoot,Path.Combine(root,"evidence-file-ops"));
        var actual=new EvidenceMemory(diskRoot);
        foreach(var (tool,args) in new[]{
            ("write_file","""{"path":"a.txt","content":"Пример"}"""),
            ("move_path","""{"source_path":"a.txt","destination_path":"b.txt"}"""),
            ("delete_file","""{"path":"b.txt"}""")})
        {
            var result=workspace.Execute(tool,Json(args));
            if(result.IsError||result.StateChanged!=true)throw new Exception("File operation failed: "+tool);
            actual.Record(tool,result);
        }
        if(File.Exists(Path.Combine(diskRoot,"a.txt"))||File.Exists(Path.Combine(diskRoot,"b.txt"))||
           !Json(actual.WorkingJson).GetProperty("facts").EnumerateArray().Any(f=>f.GetProperty("Kind").GetString()=="path_state"&&f.GetProperty("Value").GetString()=="deleted"))
            throw new Exception("Filesystem evidence missing");
        using var handler=new EvidenceScript();
        using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
        string ws=Path.Combine(root,"evidence-work");Directory.CreateDirectory(ws);
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"evidence-ops")))
        {ContextMode=AgentContextMode.EvidenceBasedMemory,ReflectiveArchiveRoot=Path.Combine(root,"evidence-archive")};
        await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
        if(handler.Analyses!=1||handler.Work!=6||handler.After==null)throw new Exception("Unexpected evidence request counts");
        using var next=JsonDocument.Parse(handler.After);
        string context=next.RootElement.GetProperty("messages").GetRawText();
        for(int i=1;i<=5;i++)if(!context.Contains("ev"+i))throw new Exception("Missing full history "+i);
        if(!context.Contains("hypotheses")||!context.Contains("workspace_root"))throw new Exception("Missing evidence state");
        Console.WriteLine("PASS: evidence preset, structured proof, failed tests, conflicts, revision isolation, five groups and full history.");
    }
}
sealed class EvidenceScript:HttpMessageHandler
{
    public int Analyses,Work;public string? After;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        string body=await request.Content!.ReadAsStringAsync(token);
        using var doc=JsonDocument.Parse(body);object message;
        if(!doc.RootElement.TryGetProperty("tools",out _))
        {
            Analyses++;
            if(Work!=5)throw new Exception("Analysis outside interval");
            message=new{role="assistant",content="""{"hypotheses":{},"intentions":{"next":"Finish"}}"""};
        }
        else
        {
            Work++;
            if(Analyses>0){After=body;message=new{role="assistant",content="Done"};}
            else message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="ev"+Work,type="function",function=new{name="list_files",arguments="{}"}}}};
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
