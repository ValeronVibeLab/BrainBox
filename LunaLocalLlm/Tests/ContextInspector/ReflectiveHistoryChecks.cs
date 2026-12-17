using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class ReflectiveHistoryChecks
{
    internal static async Task Run(string root)
    {
        foreach(string trigger in new[]{"periodic","error","repeat"})
        {
            using var handler=new HistoryScript(trigger);
            using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
            var options=ReflectiveChecks.LegacyReflectiveOptions();
            options.Context=ContextStrategy.FullHistory;
            options.ContextInspector=true;
            options.AnalysisInterval=2;
            options.PeriodicAnalysis=trigger=="periodic";
            options.AnalysisAfterError=trigger=="error";
            options.AnalysisOnRepetition=trigger=="repeat";
            options.RepetitionControl=true;
            options.AnalysisBeforeCompletion=false;
            options.AutomaticCompletion=false;
            var workspace=Path.Combine(root,"history-"+trigger);Directory.CreateDirectory(workspace);
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"history-ops-"+trigger)))
            {ContextMode=AgentContextMode.ReflectiveAgent,MemoryModules=options,ReflectiveArchiveRoot=Path.Combine(root,"history-archive-"+trigger)};
            await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
            if(handler.Analyses!=2||handler.FirstAfterReview==null||handler.Following==null)
                throw new Exception(trigger+": missing review or working requests");
            foreach(var body in new[]{handler.FirstAfterReview,handler.Following})
            {
                using var doc=JsonDocument.Parse(body);
                var messages=doc.RootElement.GetProperty("messages").EnumerateArray().ToArray();
                var text=string.Join("\n",messages.Select(m=>m.GetRawText()));
                for(int i=1;i<=handler.WorkBeforeReview;i++)
                    if(!text.Contains("\"c"+i+"\""))throw new Exception(trigger+": missing call "+i);
                int plans=messages.Count(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&(c.GetString()??"").StartsWith("Рабочая память:"));
                if(plans!=1||!text.Contains("plan-v2")||text.Contains("plan-v1"))throw new Exception(trigger+": stale or duplicate plan");
            }
            if(ContextInspector.Enabled)
            {
                var snapshots=Directory.GetFiles(ContextInspector.DirectoryPath,"request.json",SearchOption.AllDirectories)
                    .Select(f=>{using var d=JsonDocument.Parse(File.ReadAllText(f));return d.RootElement.GetProperty("data").GetProperty("utf8_body").GetString();}).ToHashSet();
                if(handler.Bodies.Any(b=>!snapshots.Contains(b)))throw new Exception(trigger+": HTTP body not captured by Inspector");
            }
        }
        Console.WriteLine("PASS: Full History immediately restored after periodic, error and repetition reviews; plans replaced; Inspector bodies verified.");
    }
}

sealed class HistoryScript(string trigger):HttpMessageHandler
{
    public int Analyses,Work,WorkBeforeReview;
    public string? FirstAfterReview,Following;
    public List<string> Bodies {get;}=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        string body=await request.Content!.ReadAsStringAsync(token);Bodies.Add(body);
        using var doc=JsonDocument.Parse(body);
        var root=doc.RootElement;object message;
        if(!root.TryGetProperty("tools",out _))
        {
            Analyses++;
            if(Analyses==2)WorkBeforeReview=Work;
            var plan=JsonSerializer.Serialize(new{knowledge=new[]{new{id="k",description="plan-v"+Analyses}},
                progress=new[]{new{id="p",description="Inspect",status="Pending"}},
                completion_criteria=new[]{new{id="c",description="Inspect workspace",status="Pending",evidence=Array.Empty<int>()}},
                next_action="Inspect"});
            message=new{role="assistant",content=plan};
        }
        else
        {
            Work++;
            if(Analyses==2)
            {
                if(FirstAfterReview==null)FirstAfterReview=body;
                else Following=body;
            }
            if(Analyses==2&&Following!=null)message=new{role="assistant",content="Done"};
            else
            {
                string name=trigger=="error"&&Analyses==1?"read_file":"list_files";
                string args=name=="read_file"?"{\"path\":\"missing.txt\"}":"{}";
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="c"+Work,type="function",function=new{name,arguments=args}}}};
            }
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}

