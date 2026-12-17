using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class ModularChecks
{
    public static async Task Run(string root)
    {
        var preferences=new AppPreferences();
        if(preferences.StartupContextMode!="ReflectiveAgent"||!preferences.StartupContextInspector)throw new Exception("New profile must use modular mode with inspection");
        var defaults=new MemoryModuleOptions();
        if(defaults.Context!=ContextStrategy.FullHistory||defaults.PeriodicAnalysis||defaults.AnalysisBeforeCompletion||defaults.TaskProgress||defaults.CompletionCriteria||defaults.VerifyEvidence||defaults.AutomaticCompletion||!defaults.InitialAnalysis||!defaults.HistoryArchive||!defaults.HistorySearch||!defaults.WorkingMemory||!defaults.StructuredMemory||!defaults.ContextInspector||!defaults.Sections["Project"]||!defaults.Sections["Tools"]||defaults.Sections.Count(x=>x.Value)!=2||defaults.Validate().Count>0)
            throw new Exception("Modular factory defaults differ from the selected experiment profile");
        var options=new MemoryModuleOptions();
        options.Sections["Project"]=true;options.Sections["Environment"]=true;options.StateTracking=true;
        if(options.Validate().Count>0)throw new Exception("Default module options invalid");
        var memory=new ReflectivePlan{Modules=options};
        memory.Accept(JsonSerializer.Serialize(new{knowledge=new[]{new{id="k",description="Known"}},progress=new[]{new{id="p",description="Inspect",status="Pending"}},completion_criteria=new[]{new{id="c",description="Inspect",status="Pending"}},next_action="Inspect"}));
        string Write(object args){using var json=JsonDocument.Parse(JsonSerializer.Serialize(args));return memory.MemoryWrite(json.RootElement);}
        string Read(object args){using var json=JsonDocument.Parse(JsonSerializer.Serialize(args));return memory.MemoryRead(json.RootElement);}
        if(!Write(new{section="Project",id="project_analysis",text="Проект проверен"}).Contains("created"))throw new Exception("Memory creation failed");
        if(!Write(new{section="Project",id="project_analysis",text="Проект обновлён"}).Contains("updated"))throw new Exception("Memory update failed");
        if(!Write(new{section="Project",text="Вторая запись"}).Contains("created"))throw new Exception("Automatic id failed");
        if(!Read(new{section="Project"}).Contains("Проект обновлён")||!Read(new{section="Project"}).Contains("Вторая запись"))throw new Exception("Independent memory update failed");
        Write(new{section="Environment",id="runtime",text="Runtime",field="current",value="v1"});
        Write(new{section="Environment",id="runtime",field="current",value="v2"});
        if(!Read(new{section="Environment",id="runtime"}).Contains("revisions"))throw new Exception("State revisions missing");
        var restored=JsonSerializer.Deserialize<MemoryModuleOptions>(JsonSerializer.Serialize(options))??throw new Exception("Module settings serialization failed");
        if(!restored.StateTracking||!restored.Sections.GetValueOrDefault("Project"))throw new Exception("Module settings did not persist");
        foreach(var strategy in Enum.GetValues<ContextStrategy>())
        {
            using var handler=new ModularScript();using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(client);
            string ws=Path.Combine(root,"modular-"+strategy);Directory.CreateDirectory(ws);
            var config=new MemoryModuleOptions{Context=strategy,RecentIterations=2,WorkingMemory=false,StructuredMemory=false,InitialAnalysis=false,PeriodicAnalysis=false,AnalysisBeforeCompletion=false,TaskProgress=false,CompletionCriteria=false,VerifyEvidence=false,AutomaticCompletion=false,HistorySearch=false};
            foreach(var section in config.Sections.Keys.ToArray())config.Sections[section]=false;
            if(config.Validate().Count>0)throw new Exception("Minimal config rejected: "+string.Join(";",config.Validate()));
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"modular-ops"))){ContextMode=AgentContextMode.ReflectiveAgent,MemoryModules=config,ReflectiveArchiveRoot=Path.Combine(root,"modular-archive")};
            await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
            if(handler.Requests.Count!=4)throw new Exception("Unexpected modular request count: "+handler.Requests.Count);
            var last=handler.Requests[^1];
            bool has1=last.Contains("modular-call-1"),has2=last.Contains("modular-call-2"),has3=last.Contains("modular-call-3");
            if(has3!=true||has1!=(strategy is ContextStrategy.FullHistory or ContextStrategy.CurrentCycle)||has2!=(strategy is not ContextStrategy.LastGroup))throw new Exception("Wrong context strategy: "+strategy);
            if(last.Contains("history_search")||last.Contains("memory_write")||last.Contains("memory_read"))throw new Exception("Disabled module leaked into request");
        }
        using(var handler=new ModularScript())
        using(var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")})
        {
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(client);
            string ws=Path.Combine(root,"no-archive");Directory.CreateDirectory(ws);
            string archive=Path.Combine(root,"no-archive-data");
            var config=new MemoryModuleOptions{Context=ContextStrategy.LastGroup,WorkingMemory=false,StructuredMemory=false,InitialAnalysis=false,PeriodicAnalysis=false,AnalysisBeforeCompletion=false,TaskProgress=false,CompletionCriteria=false,VerifyEvidence=false,AutomaticCompletion=false,HistorySearch=false,HistoryArchive=false};
            foreach(var section in config.Sections.Keys.ToArray())config.Sections[section]=false;
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"no-archive-ops"))){ContextMode=AgentContextMode.ReflectiveAgent,MemoryModules=config,ReflectiveArchiveRoot=archive};
            await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
            if(Directory.Exists(archive))throw new Exception("Disabled archive wrote files");
        }
        using(var handler=new MemoryFlowScript())
        using(var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")})
        {
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(client);
            string ws=Path.Combine(root,"memory-flow");Directory.CreateDirectory(ws);
            var config=new MemoryModuleOptions{PeriodicAnalysis=false,AnalysisBeforeCompletion=false,HistorySearch=false};config.Sections["Knowledge"]=true;
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"memory-flow-ops"))){ContextMode=AgentContextMode.ReflectiveAgent,MemoryModules=config,ReflectiveArchiveRoot=Path.Combine(root,"memory-flow-archive")};
            await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
            if(handler.AnalysisCount!=1||handler.WorkRequests.Count!=2)throw new Exception("Unexpected memory flow requests");
            if(agent.LastMemoryFilePath==null||!File.Exists(agent.LastMemoryFilePath)||agent.LastMemoryRevisionsPath==null||!File.Exists(agent.LastMemoryRevisionsPath))throw new Exception("Saved memory files missing");
            if(!File.ReadAllText(agent.LastMemoryFilePath).Contains("Проект подтверждён")||File.ReadLines(agent.LastMemoryRevisionsPath).Count()<2)throw new Exception("Saved memory revision is incomplete");
            using var next=JsonDocument.Parse(handler.WorkRequests[1]);
            if(!next.RootElement.GetProperty("messages").EnumerateArray().Any(x=>x.GetProperty("content").GetString()?.Contains("Проект подтверждён")==true))throw new Exception("Memory write missing from next model context");
        }
        Console.WriteLine("PASS: modular memory edits, state revisions, all four context strategies and disabled tool isolation.");
    }
}
sealed class ModularScript:HttpMessageHandler
{
    public readonly List<string> Requests=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        var body=await request.Content!.ReadAsStringAsync(token);Requests.Add(body);
        int n=Requests.Count;
        object message=n<=3?new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="modular-call-"+n,type="function",function=new{name="list_files",arguments="{}"}}}}:new{role="assistant",content="Done",tool_calls=Array.Empty<object>()};
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}

sealed class MemoryFlowScript:HttpMessageHandler
{
    public int AnalysisCount;public readonly List<string> WorkRequests=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        var body=await request.Content!.ReadAsStringAsync(token);
        using var doc=JsonDocument.Parse(body);
        object message;
        if(!doc.RootElement.TryGetProperty("tools",out _))
        {
            AnalysisCount++;
            message=new{role="assistant",content=JsonSerializer.Serialize(new{knowledge=new[]{new{id="k",description="Known"}},progress=new[]{new{id="p",description="Inspect",status="Pending"}},completion_criteria=new[]{new{id="c",description="Inspect",status="Pending"}},next_action="Inspect"})};
        }
        else
        {
            WorkRequests.Add(body);
            message=WorkRequests.Count==1?new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="write1",type="function",function=new{name="memory_write",arguments="{\"id\":\"project_analysis\",\"text\":\"Проект подтверждён\"}"}}}}:new{role="assistant",content="Done",tool_calls=Array.Empty<object>()};
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
