using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class ReflectiveChecks
{
    internal static async Task Run(string root)
    {
        foreach(bool fail in new[]{false,true})
        {
            using var handler=new ReflectiveScript(fail);using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
            string ws=Path.Combine(root,"reflective-work-"+fail);Directory.CreateDirectory(ws);
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"reflective-ops")))
                {ContextMode=AgentContextMode.ReflectiveAgent,ReflectiveInterval=5,ReflectiveArchiveRoot=Path.Combine(root,"reflective-runs"),MemoryModules=LegacyReflectiveOptions()};
            bool stopped=false;
            try{await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);}
            catch(FormatException){stopped=true;}
            if(stopped!=fail||handler.Analyses!=(fail?6:2)||handler.Work!=5||handler.Final!=(fail?0:1)||(!fail&&!handler.Updated))throw new Exception("Reflective phase boundary failed");
        }
        var plan=new ReflectivePlan();
        string Document(string status,int[] evidence,string description="Inspect",string reason="")=>JsonSerializer.Serialize(new{knowledge=new[]{new{id="k",description="Known"}},progress=new[]{new{id="p",description="Inspect",status="Completed",result="OK"}},completion_criteria=new[]{new{id="c",description,status,evidence,change_reason=reason}}});
        plan.Accept(Document("Pending",[]));int op=plan.RecordOperation(true);
        plan.Accept(Document("Verified",[op]));
        if(!plan.Complete)throw new Exception("Verified criteria rejected");
        bool invalid=false;try{plan.Accept(Document("Verified",[999]));}catch(FormatException){invalid=true;}
        if(!invalid||!plan.Complete)throw new Exception("Invalid evidence changed state");
        invalid=false;try{plan.Accept(Document("Pending",[],"Easier"));}catch(FormatException){invalid=true;}
        if(!invalid)throw new Exception("Criterion changed without reason");
        Console.WriteLine("PASS: Reflective structured plans, evidence, five iterations, automatic completion and failure boundary.");
    }
    internal static MemoryModuleOptions LegacyReflectiveOptions()
    {
        var options=new MemoryModuleOptions{Context=ContextStrategy.CurrentCycle,PeriodicAnalysis=true,AnalysisBeforeCompletion=true,TaskProgress=true,CompletionCriteria=true,VerifyEvidence=true,AutomaticCompletion=true};
        options.Sections["Knowledge"]=true;options.Sections["Progress"]=true;options.Sections["Completion Criteria"]=true;options.Sections["Next Action"]=true;
        return options;
    }
}
sealed class ReflectiveScript(bool fail):HttpMessageHandler
{
    public int Analyses,Work,Final;public bool Updated;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        bool noTools=!doc.RootElement.TryGetProperty("tools",out _);object message;
        string system=doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()??"";
        if(noTools&&system.StartsWith("Изучи"))
        {
            Analyses++;
            if(Analyses==2)Updated=doc.RootElement.GetRawText().Contains("operation_5");
            string plan=JsonSerializer.Serialize(new{knowledge=new[]{new{id="k",description="Workspace"}},progress=new[]{new{id="p",description="Inspect",status=Analyses==1?"Pending":"Completed",result="",operation=Analyses==1?(int?)null:1}},completion_criteria=new[]{new{id="c",description="Inspect workspace",status=Analyses==1?"Pending":"Verified",evidence=Analyses==1?Array.Empty<int>():new[]{1}}},next_action="Inspect"});
            message=new{role="assistant",content=fail&&Analyses>=2?"invalid":plan};
        }
        else if(noTools){Final++;message=new{role="assistant",content="Done"};}
        else {Work++;message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="c"+Work,type="function",function=new{name="list_files",arguments="{}"}}}};}
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
