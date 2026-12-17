using System.Net;
using System.Text;
using System.Text.Json;
using LunaLocalLlm;

internal static class ToolEfficiencyChecks
{
    internal static async Task Run(string root)
    {
        string project=Path.Combine(root,"efficiency-project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project,"game.py"),string.Concat(Enumerable.Repeat("# Пример кода\n",1500))+"# КОНЕЦ");
        string env=Path.Combine(project,"custom-env");Directory.CreateDirectory(env);
        File.WriteAllText(Path.Combine(env,"pyvenv.cfg"),"home = python");
        for(int i=0;i<600;i++)File.WriteAllText(Path.Combine(env,$"dependency{i:D3}.py"),"internal");
        using var handler=new Replay();
        using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
        var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(project,Path.Combine(root,"efficiency-operations")))
            {ContextMode=AgentContextMode.FullHistory};
        await agent.RunAsync([new ChatMessage("user","Inspect the project")],CancellationToken.None);
        if(!handler.ListVerified||!handler.PartialVerified||!handler.PageVerified)
            throw new Exception("Tool delivery replay failed");
        Console.WriteLine("PASS: synthetic Tetris-style replay, full history, large source paging and environment exclusion.");
    }

    sealed class Replay:HttpMessageHandler
    {
        int step;string? resultId;
        public bool ListVerified,PartialVerified,PageVerified;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply("{\"prompt\":\"test\"}");
            if(request.RequestUri.AbsolutePath=="/tokenize")return Reply("{\"tokens\":[1]}");
            using var doc=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var messages=doc.RootElement.GetProperty("messages").EnumerateArray().ToArray();
            var results=messages.Where(m=>m.GetProperty("role").GetString()=="tool").Select(m=>m.GetProperty("content").GetString()??"").ToArray();
            step++;
            if(step==2)
            {
                ListVerified=results.Last().Contains("game.py")&&!results.Last().Contains("dependency000");
                if(!ListVerified)throw new Exception("Environment contents leaked");
            }
            if(step==3)
            {
                string text=results.Last();PartialVerified=text.Contains("Неполный результат");
                var match=System.Text.RegularExpressions.Regex.Match(text,@"result_id=([0-9a-f-]{36})");
                resultId=match.Groups[1].Value;
                if(!PartialVerified||resultId.Length==0)throw new Exception("Partial result not identified");
            }
            if(step==4)
            {
                PageVerified=results.Last().Contains("# КОНЕЦ");
                if(!PageVerified)throw new Exception("Full source tail unavailable");
            }
            object message;
            if(step>=4)message=new{role="assistant",content="Done"};
            else
            {
                string name=step==1?"list_files":step==2?"read_file":"read_lines";
                string arguments=step==1?"{}":step==2?"{\"path\":\"game.py\"}":
                    JsonSerializer.Serialize(new{result_id=resultId,offset_chars=18000,max_chars=5000});
                message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="replay"+step,type="function",function=new{name,arguments}}}};
            }
            return Reply(JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}}));
        }
        static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
    }
}
