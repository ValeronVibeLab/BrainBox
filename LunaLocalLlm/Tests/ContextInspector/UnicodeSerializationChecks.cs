using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using LunaLocalLlm;

internal static class UnicodeSerializationChecks
{
    const string Source="Привет, мир! literal=\\u041B\r\n";
    internal static async Task Run(string root)
    {
        foreach(var mode in new[]{AgentContextMode.AdaptiveMemory,AgentContextMode.StructuredStateMemory})
        {
            string folder=Path.Combine(root,"unicode-"+mode);Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"пример.py"),Source);
            using var handler=new UnicodeScript(mode);
            using var http=new HttpClient(handler){BaseAddress=new Uri("http://localhost")};
            var engine=new HybridModelEngine();engine.UseDiagnosticClient(http);
            var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(folder,Path.Combine(root,"unicode-ops")))
            {ContextMode=mode,AdaptiveOptions=new(true,1,2048),AdaptiveArchiveRoot=Path.Combine(root,"unicode-archive")};
            await agent.RunAsync([new ChatMessage("user","Проверь пример.")],CancellationToken.None);
            string? capture=Environment.GetEnvironmentVariable("BRAINBOX_UNICODE_CAPTURE");
            if(capture!=null)
            {
                var dest=Path.Combine(capture,mode.ToString());Directory.CreateDirectory(dest);
                for(int i=0;i<handler.Bodies.Count;i++)File.WriteAllText(Path.Combine(dest,$"{i:D2}.json"),handler.Bodies[i],new UTF8Encoding(false));
            }
            if(Environment.GetEnvironmentVariable("BRAINBOX_UNICODE_BASELINE")!="1")
            {
                bool sawTarget=false,sawFile=false,sawSource=false;
                foreach(string body in handler.Bodies)
                {
                    using var doc=JsonDocument.Parse(body);
                    foreach(var message in doc.RootElement.GetProperty("messages").EnumerateArray())
                    {
                        string content=message.TryGetProperty("content",out var c)&&c.ValueKind==JsonValueKind.String?c.GetString()!:"";
                        if(content.StartsWith("MEMORY INDEX")||content.StartsWith("{\"task\":"))
                        {
                            sawTarget=true;
                            if(content.StartsWith("{\"task\":")&&!content.Contains("Проверь пример."))throw new Exception("Escaped task in adaptive review");
                            if(content.StartsWith("MEMORY INDEX")&&Regex.IsMatch(content,@"\\u[0-9a-fA-F]{4}"))throw new Exception("Literal Unicode escape in structured memory context");
                        }
                        if(message.GetProperty("role").GetString()=="tool"&&content.Contains("is_read_only"))
                        {
                            sawFile=true;
                            if(content.Contains(@"\u"))throw new Exception("Escaped file_info result");
                        }
                        if(message.GetProperty("role").GetString()=="tool"&&content.Contains("literal="))
                        {
                            sawSource=true;
                            if(content!=Source)throw new Exception("Source text was altered");
                        }
                    }
                }
                if(!sawTarget||(mode==AgentContextMode.StructuredStateMemory&&(!sawFile||!sawSource)))throw new Exception("Unicode coverage missing");
            }
        }
        Console.WriteLine("PASS: Unicode diagnostic requests captured for adaptive and structured memory.");
    }

    sealed class UnicodeScript(AgentContextMode mode):HttpMessageHandler
    {
        public List<string> Bodies {get;}=[];
        int step;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri!.AbsolutePath=="/apply-template")return Reply("{\"prompt\":\"test\"}");
            if(request.RequestUri.AbsolutePath=="/tokenize")return Reply("{\"tokens\":[1]}");
            string body=await request.Content!.ReadAsStringAsync(token);Bodies.Add(body);
            using var doc=JsonDocument.Parse(body);
            bool review=!doc.RootElement.TryGetProperty("tools",out _);
            object message;
            if(review&&mode==AgentContextMode.AdaptiveMemory)
            {
                var fields=new[]{"goal","confirmedFacts","projectState","significantActions","errors","failedApproaches","unresolvedIssues","alternatives","nextDirection","notes"};
                string memory=JsonSerializer.Serialize(fields.ToDictionary(f=>f,_=>"Проверено"),new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
                message=new{role="assistant",content=memory};
            }
            else
            {
                step++;
                if(step>= (mode==AgentContextMode.StructuredStateMemory?6:3))message=new{role="assistant",content="Готово"};
                else
                {
                    string name=step switch{1=>"file_info",2=>mode==AgentContextMode.StructuredStateMemory?"memory_write":"read_file",3=>"memory_read",4=>"read_file",_=>"file_info"};
                    object args=name switch{
                        "memory_write"=>new{block="TASK",id="задача",field="описание",value="Проверено",status="Confirmed",source="операция"},
                        "memory_read"=>new{block="TASK"},
                        _=>new{path="пример.py"}};
                    string raw=JsonSerializer.Serialize(args,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
                    message=new{role="assistant",content=(string?)null,tool_calls=new[]{new{id="unicode"+step,type="function",function=new{name,arguments=raw}}}};
                }
            }
            return Reply(JsonSerializer.Serialize(new{choices=new[]{new{message,finish_reason="stop"}},usage=new{prompt_tokens=100,completion_tokens=20}}));
        }
        static HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
    }
}
