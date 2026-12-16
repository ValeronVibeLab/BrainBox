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
                {ContextMode=AgentContextMode.ReflectiveAgent,ReflectiveInterval=1,ReflectiveArchiveRoot=Path.Combine(root,"reflective-runs")};
            bool stopped=false;
            try{await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);}
            catch(FormatException){stopped=true;}
            if(stopped!=fail||handler.Analyses!=(fail?2:3)||(!fail&&!handler.Updated)||fail&&handler.Work!=1)throw new Exception("Reflective phase boundary failed");
        }
        using(var handler=new ReflectiveScript(false,5))
        using(var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")})
        {
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(Path.Combine(root,"five-work"),Path.Combine(root,"five-ops")))
                {ContextMode=AgentContextMode.ReflectiveAgent,ReflectiveInterval=5,ReflectiveArchiveRoot=Path.Combine(root,"five-runs")};
            await agent.RunAsync([new ChatMessage("user","Inspect workspace")],CancellationToken.None);
            if(!handler.Updated||handler.Analyses!=3||handler.Work!=6)throw new Exception("Five iteration cycle failed");
        }
        Console.WriteLine("PASS: Reflective initial plan, five iterations, updated plan and failure boundary.");
    }
}
sealed class ReflectiveScript(bool fail,int iterations=1):HttpMessageHandler
{
    public int Analyses,Work;public bool Updated;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        HttpResponseMessage Reply(object x)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(x),Encoding.UTF8,"application/json")};
        if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply(new{prompt="test"});
        if(request.RequestUri.AbsolutePath=="/tokenize")return Reply(new{tokens=new[]{1}});
        using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        bool analysis=!doc.RootElement.TryGetProperty("tools",out _);object message;
        if(analysis){Analyses++;message=new{role="assistant",content=fail&&Analyses==2?"":Analyses>=3?"COMPLETE verified":"plan version "+Analyses};}
        else {Work++;if(Work==2)Updated=doc.RootElement.GetRawText().Contains("plan version 2");
            if(iterations>1&&Work==iterations)Updated=Analyses==1&&doc.RootElement.GetProperty("messages").EnumerateArray().Count(m=>m.GetProperty("role").GetString()=="tool")==iterations-1;
            message=Work<=iterations?new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="c1",type="function",function=new{name="list_files",arguments="{}"}}}}:new{role="assistant",content="Done"};}
        return Reply(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}});
    }
}
