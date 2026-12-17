using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class EvidenceRecoveryChecks
{
    internal static async Task Run(string root)
    {
        const string qwen="```json\n{\n  \"hypotheses\": {},\n  \"intentions\": {}\n}\n```";
        var memory=new EvidenceMemory("workspace");
        foreach(var response in new[]{"{\"hypotheses\":{},\"intentions\":{}}",qwen,"```\r\n{\"hypotheses\":{},\"intentions\":{}}\r\n```"})
            memory.AcceptAnalysis(response);
        memory.Execute("memory_write",JsonDocument.Parse("""{"section":"hypotheses","id":"h","field":"value","value":"kept"}""").RootElement);
        string previous=memory.WorkingJson;
        foreach(var response in new[]{"{\"hypotheses\":", "{\"hypotheses\":[],\"intentions\":{}}",
            "{\"facts\":[],\"hypotheses\":{},\"intentions\":{}}",
            "```json\n{}\n```\nextra", "{\"hypotheses\":{},\"hypotheses\":{},\"intentions\":{}}"})
        {
            bool rejected=false;try{memory.AcceptAnalysis(response);}catch(FormatException){rejected=true;}
            if(!rejected||memory.WorkingJson!=previous)throw new Exception("Invalid response changed memory");
        }
        using var handler=new EvidenceRecoveryScript();
        using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
        string workspace=Path.Combine(root,"recovery-work");Directory.CreateDirectory(workspace);for(int i=1;i<=15;i++)Directory.CreateDirectory(Path.Combine(workspace,"d"+i));
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"recovery-ops")))
        {ContextMode=AgentContextMode.EvidenceBasedMemory,ReflectiveArchiveRoot=Path.Combine(root,"recovery-archive")};
        await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
        if(handler.Work!=16||handler.Analyses!=4||!handler.Recovered)throw new Exception($"Recovery boundaries incorrect: work={handler.Work}, analyses={handler.Analyses}, recovered={handler.Recovered}");
        Console.WriteLine("PASS: Qwen fenced response, strict schema, two-attempt recovery, retained facts and full history.");
    }
}
sealed class EvidenceRecoveryScript:HttpMessageHandler
{
    public int Work,Analyses;
    public bool Recovered;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var root=doc.RootElement;object message;
        if(!root.TryGetProperty("tools",out _))
        {
            Analyses++;
            if(Analyses==1&&Work!=5||Analyses is 2 or 3&&Work!=10||Analyses==4&&Work!=15)
                throw new Exception("Review at wrong work count");
            if(Analyses==1)
            {
                using var payload=JsonDocument.Parse(root.GetProperty("messages")[1].GetProperty("content").GetString()!);
                var operations=payload.RootElement.GetProperty("recent_operations");
                if(operations.GetArrayLength()!=5||operations[0].GetProperty("tool").GetString()!="list_files"||
                   operations[0].GetProperty("arguments").ValueKind!=JsonValueKind.Object||
                   operations[0].GetProperty("operation").GetInt32()!=1)
                    throw new Exception("Analysis operation projection invalid");
            }
            if(Analyses==3)
            {
                string correction=root.GetProperty("messages").EnumerateArray().Last().GetProperty("content").GetString()!;
                if(!correction.Contains("Invalid JSON"))throw new Exception("Missing concrete error");
            }
            if(Analyses==4)
            {
                using var state=JsonDocument.Parse(root.GetProperty("messages")[1].GetProperty("content").GetString()!);
                var u=state.RootElement;
                if(u.GetProperty("state").GetProperty("hypotheses").GetProperty("h").GetString()!="kept"||
                   u.GetProperty("changes").EnumerateArray().Any(f=>f.GetString()!.StartsWith("operation_5:"))||
                   !u.GetProperty("changes").EnumerateArray().Any(f=>f.GetString()!.StartsWith("operation_6:"))||
                   !u.GetProperty("changes").EnumerateArray().Any(f=>f.GetString()!.StartsWith("operation_15:")))
                    throw new Exception("Unreviewed changes or prior hypotheses lost");
                Recovered=true;
            }
            string content=Analyses switch
            {
                1=>"```json\n{\"hypotheses\":{\"h\":\"kept\"},\"intentions\":{}}\n```",
                2=>"{\"hypotheses\":",
                3=>"{\"facts\":[],\"hypotheses\":{},\"intentions\":{}}",
                _=>"{\"hypotheses\":{\"h\":\"kept\"},\"intentions\":{}}"
            };
            message=new{role="assistant",content};
        }
        else
        {
            Work++;
            if(Work==6)
            {
                string context=root.GetProperty("messages").GetRawText();
                if(!context.Contains("hypotheses")||!context.Contains("kept"))
                    throw new Exception("Reviewed memory missing from first working request");
            }
            if(Work==16)
            {
                string history=root.GetProperty("messages").GetRawText();
                for(int i=1;i<=15;i++)if(!history.Contains("rec"+i+"\""))throw new Exception("Missing full history "+i);
                message=new{role="assistant",content="Done"};
            }
            else message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="rec"+Work,type="function",function=new{name="list_files",arguments=JsonSerializer.Serialize(new{path="d"+Work})}}}};
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
