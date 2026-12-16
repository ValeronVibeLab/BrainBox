using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

var root=Path.Combine(Path.GetTempPath(),"BrainBox-ContextInspector-"+Guid.NewGuid().ToString("N"));
var workspace=Path.Combine(root,"workspace");Directory.CreateDirectory(workspace);
var snapshots=Path.Combine(root,"snapshots");
ContextInspector.TestDirectory=snapshots;ContextInspector.Enabled=true;
var supplements=new LaboratorySupplementQueue();
using var handler=new Script(supplements);
using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(workspace,Path.Combine(root,"operations")));
try
{
    await agent.RunAsync([new ChatMessage("user","Inspect the workspace and report findings.")],CancellationToken.None,supplements);
    var dirs=Directory.GetDirectories(snapshots,"*",SearchOption.AllDirectories).Where(d=>File.Exists(Path.Combine(d,"request.json"))).ToArray();
    if(dirs.Length!=handler.Bodies.Count)throw new Exception("Request count mismatch");
    foreach(var dir in dirs)
    {
        using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(dir,"request.json")));
        var body=doc.RootElement.GetProperty("data").GetProperty("utf8_body").GetString();
        if(body==null||!handler.Bodies.Contains(body))throw new Exception("Snapshot differs from transmitted bytes");
        if(!File.Exists(Path.Combine(dir,"response.json")))throw new Exception("Missing response");
    }
    if(dirs.Length<6)throw new Exception("Compaction not reached");
    if(!Directory.GetFiles(snapshots,"history.json",SearchOption.AllDirectories).Any(f=>File.ReadAllText(f).Contains("older than four")))throw new Exception("Compaction not recorded");
    if(!handler.Bodies.Any(b=>b.Contains("additional diagnostic instruction")))throw new Exception("Supplement not sent");
    Console.WriteLine($"PASS: {dirs.Length} actual HTTP bodies matched snapshots; tool failure, supplement and compaction exercised. Output: {root}");
    using var fullHandler=new Script(new LaboratorySupplementQueue());
    using var fullHttp=new HttpClient(fullHandler){BaseAddress=new Uri("http://localhost")};
    var fullEngine=new HybridModelEngine();fullEngine.UseDiagnosticClient(fullHttp);
    var fullAgent=new LaboratoryAgent(fullEngine,new LaboratoryWorkspace(Path.Combine(root,"full-workspace"),Path.Combine(root,"full-operations"))){ContextMode=AgentContextMode.FullHistory};
    await fullAgent.RunAsync([new ChatMessage("user","Inspect the workspace and report findings.")],CancellationToken.None);
    var last=fullHandler.Bodies.Last();
    if(last.Contains("Фактические результаты ранее выполненных действий")||!last.Contains("call1")||!last.Contains("call6"))throw new Exception("Full history was compacted");
    Console.WriteLine("PASS: Full History retains earlier calls and results without summary.");
    using var smallHandler=new Script(new LaboratorySupplementQueue()){TokenCount=131072};
    using var smallHttp=new HttpClient(smallHandler){BaseAddress=new Uri("http://localhost")};
    var smallEngine=new HybridModelEngine();smallEngine.UseDiagnosticClient(smallHttp);
    try { await new LaboratoryAgent(smallEngine,new LaboratoryWorkspace(Path.Combine(root,"small-workspace"),Path.Combine(root,"small-operations"))){ContextMode=AgentContextMode.FullHistory}.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);throw new Exception("Context limit not enforced"); }
    catch(LaboratoryGenerationLimitException) { if(smallHandler.Bodies.Count!=0)throw new Exception("Completion sent after context limit"); }
    Console.WriteLine("PASS: Full History pauses before completion when context is exhausted.");
}
finally{ContextInspector.Enabled=false;ContextInspector.TestDirectory=null;}

sealed class Script(LaboratorySupplementQueue supplements):HttpMessageHandler
{
    public List<string> Bodies {get;}=[];
    public int TokenCount {get;init;}=3;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        if(request.RequestUri!.AbsolutePath=="/apply-template")return JsonResponse("{\"prompt\":\"test prompt\"}");
        if(request.RequestUri.AbsolutePath=="/tokenize")return JsonResponse(JsonSerializer.Serialize(new{tokens=new int[TokenCount]}));
        Bodies.Add(await request.Content!.ReadAsStringAsync(token));
        int n=Bodies.Count;
        if(n==2)supplements.Add("additional diagnostic instruction");
        object message=n>=8?new{role="assistant",content="Inspection complete."}:new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="call"+n,type="function",function=new{name=n==3?"read_file":"list_files",arguments=n==3?"{\"path\":\"missing.txt\"}":"{}"}}}};
        var payload=JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason=n>=8?"stop":"tool_calls"}},usage=new{prompt_tokens=100,completion_tokens=20}});
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(payload,Encoding.UTF8,"application/json")};
    }
    static HttpResponseMessage JsonResponse(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
}
