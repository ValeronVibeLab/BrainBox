using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
var root=Path.Combine(Path.GetTempPath(),"BrainBox-Baseline-Tests-"+Guid.NewGuid().ToString("N"));
var ws=Path.Combine(root,"workspace");Directory.CreateDirectory(ws);
await GgufPlanningChecks.Run(root);
EnvironmentTraversalChecks.Run(root);
ContextInspector.TestDirectory=Path.Combine(root,"inspector");ContextInspector.Enabled=true;
var definitions=LaboratoryAgent.Definitions().Concat(LaboratoryAgent.LegacyDefinitions())
    .Concat(new[]{AgentHistoryArchive.Definition()}).Concat(ReflectivePlan.MemoryTools()).ToArray();
var schemas=LaboratoryToolArgumentValidator.CreateSchemas(definitions,true);
Check(schemas.Count==28,"Registered tool count including two legacy aliases");
foreach(var name in new LaboratoryAgent(new HybridModelEngine(),new LaboratoryWorkspace(ws,Path.Combine(root,"ops"))).AvailableToolNames)
    Check(schemas.ContainsKey(name),"Missing schema "+name);
static JsonElement J(string s){using var d=JsonDocument.Parse(s);return d.RootElement.Clone();}
foreach(var (name,arguments,valid) in new (string,string,bool)[]{
    ("replace_text","""{"path":"a","new_text":"b"}""",false),
    ("replace_text","""{"path":"a","old_text":"x","new_text":"b"}""",true),
    ("replace_text","""{"path":"a","start_line":1,"end_line":2,"expected_text":"x","new_text":""}""",true),
    ("replace_text","""{"path":"a","old_text":"x","start_line":1,"new_text":"b"}""",false),
    ("replace_text","""{"path":"a","start_line":3,"end_line":2,"expected_text":"x","new_text":""}""",false),
    ("read_lines","""{}""",false),("read_lines","""{"result_id":"x","path":"a"}""",false),
    ("python_environment","""{"action":"install"}""",false),("python_environment","""{"action":"run","arguments":[]}""",false),
    ("python_environment","""{"action":"bad"}""",false),("run_process","""{"executable":2}""",false),
    ("list_files","""{"depth":0}""",false),("file_info","""{"path":"a","extra":1}""",false)
})Check((LaboratoryToolArgumentValidator.Validate(name,J(arguments),schemas)==null)==valid,"Validation "+name+" "+arguments);
foreach(var definition in definitions)
{
    var f=JsonSerializer.SerializeToElement(definition).GetProperty("function");
    string name=f.GetProperty("name").GetString()!;
    var schema=f.GetProperty("parameters");
    var sample=new Dictionary<string,object>();
    if(schema.TryGetProperty("required",out var required))
        foreach(var item in required.EnumerateArray())
        {
            string key=item.GetString()!;
            var prop=schema.GetProperty("properties").GetProperty(key);
            string? type=prop.GetProperty("type").GetString();
            sample[key]=prop.TryGetProperty("enum",out var choices)?choices[0].GetString()!:
                type=="integer"?1:type=="array"?new[]{"x"}:type=="boolean"?true:"x";
        }
    if(name=="replace_text"||name=="apply_patch")sample["old_text"]="x";
    if(name=="read_lines")sample["path"]="x";
    if(name=="history_search")sample["recent"]=true;
    if(name=="memory_write")sample["text"]="x";
    Check(LaboratoryToolArgumentValidator.Validate(name,JsonSerializer.SerializeToElement(sample),schemas)==null,"Valid sample rejected: "+name);
    sample["unknown_property"]=true;
    Check(LaboratoryToolArgumentValidator.Validate(name,JsonSerializer.SerializeToElement(sample),schemas)!=null,"Unknown property accepted: "+name);
}
Check(new LaboratoryAgent(new HybridModelEngine(),new LaboratoryWorkspace(ws,Path.Combine(root,"ops2"))).AvailableToolNames.Count==26,"Exposed tool count");
Console.WriteLine("PASS: 26 exposed tools, 2 legacy aliases; valid samples and invalid properties checked.");
using var handler=new BaselineScript();
using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"operations"))){ArchiveRoot=Path.Combine(root,"archive")};
var answer=await agent.RunAsync([new ChatMessage("user","Inspect workspace"),new ChatMessage("assistant","Earlier answer"),new ChatMessage("user","Clarification")],CancellationToken.None);
Check(answer=="Done"&&handler.Analysis==1&&handler.Work.Count==8,"Unexpected loop count");
var last=J(handler.Work[^1]).GetProperty("messages").EnumerateArray().ToArray();
Check(last.Any(m=>m.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String&&c.GetString()!.Contains("Earlier answer")),"Assistant history lost");
Check(last.Count(m=>m.GetProperty("role").GetString()=="tool")==7,"Tool history lost");
Check(handler.Work.All(b=>!b.Contains("Диагностика BrainBox: несколько одинаковых")),"Diagnostic feedback leaked");
Check(handler.Work[1].Contains("invalid arguments"),"Validation error not delivered");
var files=Directory.GetFiles(ContextInspector.DirectoryPath,"request.json",SearchOption.AllDirectories);
Check(files.Length==handler.Bodies.Count,"Inspector count");
foreach(var file in files)
{
    var body=J(File.ReadAllText(file)).GetProperty("data").GetProperty("utf8_body").GetString();
    Check(body!=null&&handler.Bodies.Contains(body),"Inspector body differs");
}
using var cancelled=new CancellationTokenSource();cancelled.Cancel();
try{await agent.RunAsync([new ChatMessage("user","cancel")],cancelled.Token);throw new Exception("Cancellation ignored");}
catch(OperationCanceledException){}
Console.WriteLine($"PASS: initial analysis, {handler.Work.Count} work requests, full history, rejection, repeat observation, cancellation, {files.Length} exact snapshots. {root}");

sealed class BaselineScript:HttpMessageHandler
{
    public int Analysis;
    public List<string> Work=[];public List<string> Bodies=[];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        static HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        string body=await request.Content!.ReadAsStringAsync(token);Bodies.Add(body);
        using var doc=JsonDocument.Parse(body);
        object message;
        if(!doc.RootElement.TryGetProperty("tools",out _))
        {Analysis++;message=new{role="assistant",content="{\"project\":[],\"tools\":[]}"};}
        else
        {
            Work.Add(body);int n=Work.Count;
            if(n>=8)message=new{role="assistant",content="Done"};
            else
            {
                string name=n==1?"replace_text":"list_files";
                string args=n==1?"{\"path\":\"a.py\",\"new_text\":\"x\"}":"{}";
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="call-"+n,type="function",function=new{name,arguments=args}}}};
            }
        }
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
