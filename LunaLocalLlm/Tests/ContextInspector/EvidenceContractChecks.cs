using System.Text.Json;
using LunaLocalLlm;

internal static class EvidenceContractChecks
{
    static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value);
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    internal static async Task Integration(string root)
    {
        using var script=new EvidenceWriteScript();
        using var http=new HttpClient(script){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
        string workspace=Path.Combine(root,"write-contract");Directory.CreateDirectory(workspace);
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"write-contract-ops")))
        {ContextMode=AgentContextMode.EvidenceBasedMemory,ReflectiveArchiveRoot=Path.Combine(root,"write-contract-archive")};
        await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
        if(script.Work!=10||script.Reviews!=1)throw new Exception("Unexpected write integration boundaries");
        Console.WriteLine("PASS: actual requests contain reviewed and edited memory, unchanged and deletion outcomes.");
    }
    internal static void Run()
    {
        var tools=Json(EvidenceMemory.MemoryTools());
        var schema=tools.EnumerateArray().Single(t=>t.GetProperty("function").GetProperty("name").GetString()=="memory_write")
            .GetProperty("function").GetProperty("parameters");
        Check(schema.GetProperty("required").EnumerateArray().Select(x=>x.GetString()).SequenceEqual(new[]{"section","id","field","value"}),"Wrong required fields");
        Check(!schema.GetProperty("properties").TryGetProperty("text",out _)&&!schema.GetProperty("additionalProperties").GetBoolean(),"Unexpected schema fields");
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
            message=new{role="assistant",content="""{"hypotheses":{"h":"reviewed"},"intentions":{}}"""};
        }
        else
        {
            Work++;
            var messages=root.GetProperty("messages");
            string content=string.Join("\n",messages.EnumerateArray().Where(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String).Select(m=>m.GetProperty("content").GetString()));
            if(Work==6&&!content.Contains("Не записывай их повторно"))throw new Exception("Missing reviewed memory reminder");
            if(Work==7&&(!content.Contains("created")||!content.Contains("first")))throw new Exception("Created memory not in next request");
            if(Work==8&&!content.Contains("SuccessUnchanged"))throw new Exception("Missing unchanged status");
            if(Work==9&&(!content.Contains("updated")||!content.Contains("second")))throw new Exception("Updated memory not in next request");
            if(Work==10&&!content.Contains("deleted"))throw new Exception("Missing deletion status");
            if(Work==10)message=new{role="assistant",content="Done"};
            else
            {
                string name=Work<=5?"list_files":"memory_write";
                object args=Work<=5?new{path="."}:new{section="hypotheses",id="new",field="value",value=Work switch{6 or 7=>"first",8=>"second",_=>""}};
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="write"+Work,type="function",function=new{name,arguments=JsonSerializer.Serialize(args)}}}};
            }
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
