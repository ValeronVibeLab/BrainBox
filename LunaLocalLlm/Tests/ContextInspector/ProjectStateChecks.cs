using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class ProjectStateChecks
{
    internal static async Task Run(string root)
    {
        var state=new ProjectStateMemory(Path.Combine(root,"state-unit"));
        string Call(string tool,object args)=>state.Execute(tool,JsonSerializer.SerializeToElement(args));
        void Write(string area,string id,string text,string confidence="fact") {
            string receipt=Call("project_state_write",new{area,id,text,source="operation 1",confidence});
            if(receipt.StartsWith("ERROR:"))throw new Exception(receipt);
        }
        JsonElement Read(string area)=>JsonSerializer.SerializeToElement(JsonDocument.Parse(Call("project_state_read",new{area})).RootElement);
        Write("initial","language","Python");
        Write("initial","entry","main.py");
        if(Read("current").GetProperty("entry").GetProperty("Text").GetString()!="main.py")throw new Exception("Initial inheritance failed");
        Write("current","entry","app.py");
        Write("initial","language","Python 3");
        if(Read("initial").GetProperty("entry").GetProperty("Text").GetString()!="main.py"||
           Read("current").GetProperty("entry").GetProperty("Text").GetString()!="app.py"||
           Read("current").GetProperty("language").GetProperty("Text").GetString()!="Python 3")throw new Exception("State independence failed");
        Write("task","next","Run tests","intent");
        Write("current","new","new file");
        Call("project_state_write",new{area="current",id="entry",source="operation 4",remove=true});
        var delta=Read("delta").GetProperty("changes");
        if(delta.GetArrayLength()!=2||Read("task").GetProperty("next").GetProperty("Confidence").GetString()!="intent")throw new Exception("Delta or task failed");
        if(!Call("project_state_write",new{area="current",id="bad",source="",text="unverified"}).StartsWith("ERROR:"))throw new Exception("Missing evidence accepted");
        if(File.ReadAllLines(Path.Combine(root,"state-unit","project-state-revisions.jsonl")).Length!=7)throw new Exception("Revision archive incomplete");
        foreach(bool existing in new[]{true,false})
        {
            string ws=Path.Combine(root,existing?"existing-project":"new-project");Directory.CreateDirectory(ws);
            if(existing)File.WriteAllText(Path.Combine(ws,"main.py"),"print('old')");
            using var script=new ProjectScript(existing);
            using var http=new HttpClient(script){BaseAddress=new Uri("http://localhost")};
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
            string archive=Path.Combine(root,existing?"existing-state":"new-state");
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"project-operations")))
            {ContextMode=AgentContextMode.ProjectStateMemory,ProjectArchiveRoot=archive};
            await agent.RunAsync([new ChatMessage("user","Original project task")],CancellationToken.None);
            if(!script.ContextVerified||!script.HistoryVerified||!script.FailureVerified||!File.Exists(Path.Combine(ws,"app.py")))throw new Exception("Project integration failed");
            if(!Directory.GetFiles(archive,"history.jsonl",SearchOption.AllDirectories).Any())throw new Exception("History missing");
        }
        Console.WriteLine("PASS: Project State Memory initial/current/task, revisions, delta, evidence validation and existing/new project agent cycles.");
    }
}
sealed class ProjectScript(bool existing):HttpMessageHandler
{
    int turn;
    public bool ContextVerified {get;private set;}
    public bool HistoryVerified {get;private set;}
    public bool FailureVerified {get;private set;}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object data)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var msgs=doc.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        int n=++turn;
        if(n==6)
        {
            string body=doc.RootElement.GetRawText();
            ContextVerified=body.Contains("baseline")&&body.Contains("implemented")&&body.Contains("next_step")&&body.Contains("Original project task")&&!body.Contains("Перед продолжением основной задачи проанализируй");
        }
        if(n==8)
        {
            var last=msgs.Last(m=>m.GetProperty("role").GetString()=="tool");
            using var history=JsonDocument.Parse(last.GetProperty("content").GetString()!);
            HistoryVerified=history.RootElement.GetProperty("messages").GetArrayLength()>0&&history.RootElement.GetProperty("total").GetInt32()>5;
        }
        if(n==9)
        {
            var last=msgs.Last(m=>m.GetProperty("role").GetString()=="tool");
            FailureVerified=(last.GetProperty("content").GetString()??"").StartsWith("ERROR:")&&doc.RootElement.GetRawText().Contains("implemented");
        }
        (string name,object args) action=n switch{
            1=>("project_state_write",new{area="initial",id="baseline",text=existing?"main.py exists":"empty workspace",source="workspace inspection"}),
            2=>("write_file",new{path="app.py",content="print('new')"}),
            3=>("project_state_write",new{area="current",id="implemented",text="app.py created",source="write_file result"}),
            4=>("project_state_write",new{area="task",id="next_step",text="verify",source="task",confidence="intent"}),
            5=>("project_state_read",new{area="delta"}),
            6=>("history_search",new{recent=true}),
            7=>("history_search",new{scope="messages",message_start=1,limit=20}),
            8=>("read_file",new{path="missing.py"}),
            _=>("",new{})
        };
        object message=n>8?new{role="assistant",content="Done"}:new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="p"+n,type="function",function=new{name=action.name,arguments=JsonSerializer.Serialize(action.args)}}}};
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
