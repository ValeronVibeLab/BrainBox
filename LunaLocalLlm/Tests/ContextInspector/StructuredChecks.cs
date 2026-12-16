using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class StructuredChecks
{
    internal static async Task Run(string root)
    {
        var state=new StructuredStateMemory(Path.Combine(root,"structured-unit"),Array.Empty<object>());
        string Call(string name,object args)=>state.Execute(name,JsonSerializer.SerializeToElement(args));
        if(!Call("memory_read",new{}).Contains("FILESYSTEM"))throw new Exception("Empty index missing");
        if(!Call("memory_write",new{block="FILESYSTEM",id="main",state="initial",field="path",value="src/main.py",status="Confirmed",source="operation_1"}).StartsWith("ERROR:"))throw new Exception("Path root was not required");
        Call("memory_write",new{block="FILESYSTEM",id="main",state="initial",field="path",value="src/main.py",root="E:/project",status="Confirmed",source="operation_1"});
        Call("memory_write",new{block="FILESYSTEM",id="main",state="current",field="path",value="src/app.py",source="operation_2",status="Confirmed"});
        Call("memory_write",new{block="TASK",id="next",field="action",value="test",source="user",status="Assumed"});
        string read=Call("memory_read",new{block="FILESYSTEM",id="main"});
        if(!read.Contains("src/main.py")||!read.Contains("src/app.py")||!Call("memory_read",new{block="FILESYSTEM",state="delta"}).Contains("src/app.py"))throw new Exception("State inheritance or delta failed");
        if(!Call("memory_write",new{block="PROJECT",id="guess",field="purpose",value="game",status="Confirmed"}).StartsWith("ERROR:"))throw new Exception("Confirmed without source accepted");
        if(!File.Exists(Path.Combine(root,"structured-unit","revisions.jsonl")))throw new Exception("Revisions missing");
        using var handler=new StructuredScript();using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(client);
        var ws=Path.Combine(root,"structured-workspace");Directory.CreateDirectory(ws);
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"structured-operations")))
        {ContextMode=AgentContextMode.StructuredStateMemory,StructuredArchiveRoot=Path.Combine(root,"structured-runs")};
        await agent.RunAsync([new ChatMessage("user","Inspect and create a file")],CancellationToken.None);
        if(!handler.Preserved||!File.Exists(Path.Combine(ws,"sample.txt")))throw new Exception("Working result lost during memory access");
        Console.WriteLine("PASS: Structured State Memory blocks, delta, evidence, index, revisions and working result retention.");
    }
}
sealed class StructuredScript:HttpMessageHandler
{
    int turn;public bool Preserved {get;private set;}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));int n=++turn;
        if(n==4){var body=doc.RootElement.GetRawText();Preserved=body.Contains("sample.txt")&&body.Contains("MEMORY INDEX")&&!body.Contains("Перед продолжением основной задачи проанализируй");}
        (string name,object args) action=n switch{
            1=>("write_file",new{path="sample.txt",content="hello"}),
            2=>("memory_write",new{block="FILESYSTEM",id="sample.txt",field="path",value="sample.txt",root="workspace",status="Confirmed",source="operation_1"}),
            3=>("memory_read",new{block="FILESYSTEM",id="sample.txt"}),
            _=>("",new{})};
        object message=n>3?new{role="assistant",content="Done"}:new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="s"+n,type="function",function=new{name=action.name,arguments=JsonSerializer.Serialize(action.args)}}}};
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
