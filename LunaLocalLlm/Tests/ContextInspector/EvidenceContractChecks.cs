using System.Text.Json;
using LunaLocalLlm;

internal static class EvidenceContractChecks
{
    static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value);
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    internal static async Task Integration(string root)
    {
        string snapshots=Path.Combine(root,"evidence-contract-inspector");
        var oldDir=ContextInspector.TestDirectory;bool oldEnabled=ContextInspector.Enabled;
        ContextInspector.TestDirectory=snapshots;ContextInspector.Enabled=true;
        try
        {
            using var script=new EvidenceWriteScript();
            using var http=new HttpClient(script){BaseAddress=new Uri("http://localhost")};
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
            string workspace=Path.Combine(root,"write-contract");Directory.CreateDirectory(workspace);
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"write-contract-ops")))
            {ContextMode=AgentContextMode.EvidenceBasedMemory,ReflectiveArchiveRoot=Path.Combine(root,"write-contract-archive")};
            Check(!agent.AvailableToolNames.Contains("memory_write")&&agent.AvailableToolNames.Contains("memory_read")&&agent.AvailableToolNames.Contains("history_search"),"Wrong available tools");
            await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
            Check(script.Work==14&&script.Reviews==2,"Unexpected review boundaries");
            var requests=Directory.GetFiles(snapshots,"request.json",SearchOption.AllDirectories);
            Check(requests.Length==16,"Missing inspector requests");
            int working=0,analysis=0;
            foreach(string path in requests)
            {
                using var capture=JsonDocument.Parse(File.ReadAllText(path));
                var body=capture.RootElement.GetProperty("data").GetProperty("json");
                if(body.TryGetProperty("tools",out var tools))
                {
                    working++;
                    var names=tools.EnumerateArray().Select(t=>t.GetProperty("function").GetProperty("name").GetString()).ToArray();
                    Check(!names.Contains("memory_write")&&names.Contains("memory_read")&&names.Contains("history_search"),"Wrong transmitted tools");
                    string system=body.GetProperty("messages").EnumerateArray().Where(m=>m.GetProperty("role").GetString()=="system").Select(m=>m.GetProperty("content").GetString()).First()!;
                    Check(!system.Contains("memory_write")&&!system.Contains("field=value"),"Contradictory system instruction");
                }
                else analysis++;
            }
            Check(working==14&&analysis==2,"Wrong captured request counts");
            Console.WriteLine("PASS: inspector verified read-only working tools, analysis revisions, rejected writes and full history.");
        }
        finally {ContextInspector.TestDirectory=oldDir;ContextInspector.Enabled=oldEnabled;}
    }
    internal static void Run()
    {
        var tools=Json(EvidenceMemory.MemoryTools());
        Check(tools.EnumerateArray().All(t=>t.GetProperty("function").GetProperty("name").GetString()!="memory_write"),"Evidence write tool exposed");
        var memory=new EvidenceMemory("workspace");
        string Write(string section,string id,string value)=>memory.Execute("memory_write",Json(new{section,id,field="value",value}));
        void Status(string response,string expected)
        {
            using var doc=JsonDocument.Parse(response);
            Check(doc.RootElement.GetProperty("status").GetString()==expected,"Unexpected write status: "+response);
        }
        foreach(string section in new[]{"hypotheses","intentions"})
        {
            Status(Write(section,"h","first"),"created");
            var snapshot=memory.WorkingJson;
            Status(Write(section,"h","first"),"SuccessUnchanged");
            Check(snapshot==memory.WorkingJson,"Duplicate changed memory");
            Status(Write(section,"h","second"),"updated");
            Status(Write(section,"h",""),"deleted");
            Status(Write(section,"h",""),"SuccessUnchanged");
        }
        foreach(var args in new object[]{
            new{section="facts",id="session:workspace",field="value",value="changed"},
            new{section="hypotheses",id="h",field="other",value="x"},
            new{section="hypotheses",id="h",text="x"},
            new{section="hypotheses",id="h",field="value",value=" "},
            new{section="hypotheses",id="h",field="value",value="x",extra="x"}})
        {
            Check(EvidenceMemory.ValidateWrite(Json(args))!=null,"Invalid arguments accepted");
            Check(memory.Execute("memory_write",Json(args)).StartsWith("ERROR:"),"Invalid write accepted");
        }
        Check(Json(memory.WorkingJson).ValueKind==JsonValueKind.String,"Serialization sanity");
        var monitor=new LaboratoryActionMonitor();
        string? warning=null;
        for(int i=0;i<6;i++)warning=monitor.Observe("memory_write",i.ToString(),"ERROR: invalid arguments: required property is missing",true)??warning;
        Check(warning!=null&&monitor.UnproductiveRepeats==6,"Different arguments hid repeated failure");
        monitor.Observe("memory_write","ok","created",false);
        Check(monitor.UnproductiveRepeats==0,"Successful operation did not reset repeat count");
        for(int i=0;i<8;i++)Check(monitor.Observe("write_file",i.ToString(),"OK",false)==null,"Successful writes flagged");
        string stderr="Traceback (most recent call last):\nModuleNotFoundError: No module named 'setuptools._distutils.msvccompiler'\nhint: This usually indicates a problem with the package.";
        string? evidence=LaboratoryActionMonitor.FailureEvidence(stderr,true,1);
        Check(evidence!=null&&evidence.Contains("ModuleNotFoundError")&&!evidence.Contains("hint:"),"Wrong primary error");
        Console.WriteLine("PASS: evidence tool contract, unchanged/delete, protected facts, repeated failures and process cause.");
    }
}

internal sealed class EvidenceWriteScript:HttpMessageHandler
{
    internal int Work,Reviews;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(System.Net.HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),System.Text.Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var root=doc.RootElement;
        object message;
        if(!root.TryGetProperty("tools",out _))
        {
            Reviews++;
            if(Work!=(Reviews==1?5:13))throw new Exception("Review outside interval");
            message=new{role="assistant",content=Reviews==1?"""{"hypotheses":{"h":"reviewed"},"intentions":{"next":"inspect"}}""":"""{"hypotheses":{},"intentions":{"next":"finish"}}"""};
        }
        else
        {
            Work++;
            var messages=root.GetProperty("messages");
            string content=string.Join("\n",messages.EnumerateArray().Where(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String).Select(m=>m.GetProperty("content").GetString()));
            if(Work==6&&!content.Contains("reviewed"))throw new Exception("Review missing");
            if(Work==9&&!content.Contains("unavailable in Evidence-Based Memory"))throw new Exception("Unauthorized write not rejected");
            if(Work==14)
            {
                string memory=messages.EnumerateArray().Where(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String).Select(m=>m.GetProperty("content").GetString()!).Single(c=>c.StartsWith("Рабочая память:"));
                if(!memory.Contains("finish")||memory.Contains("reviewed")||memory.Contains("forbidden"))throw new Exception("Memory not replaced");
                for(int i=1;i<=5;i++)if(!messages.GetRawText().Contains("call"+i+"\""))throw new Exception("Full history missing");
                message=new{role="assistant",content="Done"};
            }
            else
            {
                string name=Work switch{6=>"memory_read",7=>"history_search",8=>"memory_write",_=>"list_files"};
                object args=Work switch{6=>new{section="hypotheses"},7=>new{query="list_files"},8=>new{section="hypotheses",id="new",field="value",value="forbidden"},_=>new{path="."}};
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="call"+Work,type="function",function=new{name,arguments=JsonSerializer.Serialize(args)}}}};
            }
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
