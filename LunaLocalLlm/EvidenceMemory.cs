using System.Text.Json;
using System.Text.Json.Nodes;

namespace LunaLocalLlm;

// Facts are produced from typed tool results. Model-authored text stays untrusted.
public sealed class EvidenceMemory
{
    public sealed record Fact(string Id,int Operation,string Source,string Subject,string Kind,string Value,string Status);
    readonly List<Fact> facts=[];
    readonly Dictionary<string,string> hypotheses=new(StringComparer.Ordinal);
    readonly Dictionary<string,string> intentions=new(StringComparer.Ordinal);
    readonly List<object> rejected=[];
    int operation, reviewed;
    public object LastReviewedChanges {get;private set;}=Array.Empty<object>();
    public EvidenceMemory(string workspace)
    {
        facts.Add(new("session:workspace",0,"workspace_configuration",workspace,"workspace_root",workspace,"confirmed"));
    }
    public int Record(string tool,LaboratoryToolResult result)
    {
        int id=++operation;
        string subject=result.ResolvedPath??result.Target;
        void Add(string kind,string value,string? at=null,string? suffix=null)
        {
            string location=at??subject;
            var fact=new Fact($"operation_{id}:{kind}"+(suffix==null?"":":"+suffix),id,tool,location,kind,value,"confirmed");
            // Conflicting observations remain visible and require verification.
            for(int i=0;i<facts.Count;i++)
                if(facts[i].Subject==location&&facts[i].Kind==kind&&facts[i].Value!=value&&kind is "path_state" or "python_version")
                {facts[i]=facts[i] with{Status="needs_verification"};fact=fact with{Status="needs_verification"};}
            facts.Add(fact);
        }
        Add("outcome",result.Outcome.ToString());
        if(result.StateChanged is bool changed)Add("state_changed",changed.ToString().ToLowerInvariant());
        if(result.ExitCode is int exit)Add("exit_code",exit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if(result.TestSummary is { } tests&&tests.Status!=TestRunStatus.Unknown&&tests.Status!=TestRunStatus.NotApplicable)
            Add("test_status",tests.Status.ToString());
        if(result.IsError)Add("error",result.ErrorKind??result.FailurePhase??"tool_error");
        if(result.StateChanged==true&&!result.IsError&&result.ResolvedPath!=null)
        {
            if(tool is "write_file" or "create_directory" or "replace_text" or "replace_file")Add("path_state","exists");
            if(tool is "delete_file" or "delete_directory")Add("path_state","deleted");
        }
        if(result.StateChanged==true&&!result.IsError&&result.SourcePath!=null&&result.DestinationPath!=null)
        {
            if(tool is "move_path" or "move_file")Add("path_state","deleted",result.SourcePath,"source");
            if(tool is "move_path" or "move_file" or "copy_path")Add("path_state","exists",result.DestinationPath,"destination");
        }
        if(result.PythonVersion!=null)Add("python_version",result.PythonVersion);
        if(result.PythonInterpreter!=null)Add("python_interpreter",result.PythonInterpreter);
        if(result.PythonPackages!=null&&result.PythonInterpreter!=null)
            foreach(var package in result.PythonPackages)Add("package:"+package.Key,package.Value,result.PythonInterpreter,package.Key);
        return id;
    }
    public object Snapshot()=>new{facts,hypotheses,intentions,rejected};
    public object Changes()=>facts.Where(f=>f.Operation>reviewed).ToArray();
    public string[] ChangedIds()=>facts.Where(f=>f.Operation>reviewed).Select(f=>f.Id).ToArray();
    public static object[] AnalysisOperations(IEnumerable<object> history)
    {
        var calls=new Dictionary<string,(string Name,object Arguments)>(StringComparer.Ordinal);
        var results=new List<object>();
        foreach(var item in history)
        {
            var message=JsonSerializer.SerializeToElement(item);
            if(!message.TryGetProperty("role",out var role))continue;
            if(role.GetString()=="assistant"&&message.TryGetProperty("tool_calls",out var toolCalls)&&toolCalls.ValueKind==JsonValueKind.Array)
                foreach(var call in toolCalls.EnumerateArray())
                {
                    if(!call.TryGetProperty("id",out var id)||!call.TryGetProperty("function",out var fn)||
                       !fn.TryGetProperty("name",out var name)||!fn.TryGetProperty("arguments",out var args))continue;
                    string? key=id.GetString(),tool=name.GetString();
                    if(key==null||tool==null||tool is "memory_read" or "memory_write" or "history_search")continue;
                    object arguments=args.Clone();
                    if(args.ValueKind==JsonValueKind.String)
                        try{using var parsed=JsonDocument.Parse(args.GetString()!);arguments=parsed.RootElement.Clone();}catch(JsonException){}
                    calls[key]=(tool,arguments);
                }
            if(role.GetString()=="tool"&&message.TryGetProperty("tool_call_id",out var callId)&&
               callId.GetString() is string keyId&&calls.Remove(keyId,out var callInfo)&&message.TryGetProperty("content",out var content))
            {
                string text=content.GetString()??"";
                int? number=null;
                if(text.StartsWith("[operation_",StringComparison.Ordinal))
                {
                    int end=text.IndexOf("]\n",StringComparison.Ordinal);
                    if(end>11&&int.TryParse(text[11..end],out int parsed)){number=parsed;text=text[(end+2)..];}
                }
                object result=text;
                try{using var parsed=JsonDocument.Parse(text);result=parsed.RootElement.Clone();}catch(JsonException){}
                results.Add(new{operation=number,tool=callInfo.Name,arguments=callInfo.Arguments,result});
            }
        }
        return results.ToArray();
    }
    public void MarkReviewed()=>reviewed=operation;
    public string WorkingJson=>JsonSerializer.Serialize(new{facts,hypotheses,intentions},Options);
    static readonly JsonSerializerOptions Options=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string Execute(string name,JsonElement args)
    {
        string? Value(string k)=>args.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        string? section=Value("section"),id=Value("id");
        if(name=="memory_read")
        {
            if(section==null)return WorkingJson;
            if(section.Equals("Facts",StringComparison.OrdinalIgnoreCase))
                return JsonSerializer.Serialize(facts.Where(f=>id==null||f.Id==id),Options);
            var map=section.Equals("Hypotheses",StringComparison.OrdinalIgnoreCase)?hypotheses:section.Equals("Intentions",StringComparison.OrdinalIgnoreCase)?intentions:null;
            if(map==null)return "ERROR: unknown section";
            return JsonSerializer.Serialize(id==null?(object)map:map.Where(x=>x.Key==id).ToDictionary(x=>x.Key,x=>x.Value),Options);
        }
        if(section?.Equals("Facts",StringComparison.OrdinalIgnoreCase)==true)
        {
            rejected.Add(new{id,reason="Confirmed facts are read-only"});
            return "ERROR: Confirmed facts are read-only. "+WriteHelp;
        }
        var invalid=ValidateWrite(args);
        if(invalid!=null)return "ERROR: "+invalid+" "+WriteHelp;
        var target=section?.Equals("Hypotheses",StringComparison.OrdinalIgnoreCase)==true?hypotheses:
            section?.Equals("Intentions",StringComparison.OrdinalIgnoreCase)==true?intentions:null;
        if(target==null||string.IsNullOrWhiteSpace(id)||Value("field")!="value"||
           !args.TryGetProperty("value",out var val)||val.ValueKind!=JsonValueKind.String)
            return "ERROR: "+WriteHelp;
        string content=val.GetString()!;
        bool exists=target.TryGetValue(id,out var previous);
        if(content.Length==0)
        {
            if(!exists)return JsonSerializer.Serialize(new{status="SuccessUnchanged",id},Options);
            target.Remove(id);
            return JsonSerializer.Serialize(new{status="deleted",id},Options);
        }
        if(string.IsNullOrWhiteSpace(content))return "ERROR: value must contain text or be empty to delete. "+WriteHelp;
        if(exists&&previous==content)return JsonSerializer.Serialize(new{status="SuccessUnchanged",id},Options);
        target[id]=content;
        return JsonSerializer.Serialize(new{status=exists?"updated":"created",id},Options);
    }
    public static string? ValidateWrite(JsonElement args)
    {
        if(args.ValueKind!=JsonValueKind.Object)return "Arguments must be an object.";
        if(args.EnumerateObject().Any(p=>p.Name is not ("section" or "id" or "field" or "value")))return "Unexpected argument.";
        if(!args.TryGetProperty("section",out var section)||section.ValueKind!=JsonValueKind.String||
            section.GetString() is not ("hypotheses" or "intentions"))return "section must be hypotheses or intentions.";
        if(!args.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(id.GetString()))return "id must be a nonempty string.";
        if(!args.TryGetProperty("field",out var field)||field.ValueKind!=JsonValueKind.String||field.GetString()!="value")return "field must be value.";
        if(!args.TryGetProperty("value",out var value)||value.ValueKind!=JsonValueKind.String||
            value.GetString() is {Length:>0} text&&string.IsNullOrWhiteSpace(text))return "value must be text or an empty string for deletion.";
        return null;
    }
    public const string WriteHelp="""Use section, id, field="value", value (string). Empty value deletes. Example: {"section":"hypotheses","id":"h1","field":"value","value":"Possible cause"}. Confirmed facts cannot be edited.""";
    public static IReadOnlyList<object> MemoryTools()=>new object[]{
        new{type="function",function=new{name="memory_read",description="Читает Facts, Hypotheses или Intentions; без section возвращает всю память.",parameters=new{type="object",properties=new{section=new{type="string"},id=new{type="string"}},additionalProperties=false}}},
        new{type="function",function=new{name="memory_write",description="Создаёт или изменяет гипотезу или намерение. Укажи section (hypotheses или intentions), id, field=value и строковый value. Пустая строка удаляет запись. Факты изменять нельзя.",parameters=new{type="object",properties=new{section=new{type="string",@enum=new[]{"hypotheses","intentions"}},id=new{type="string"},field=new{type="string",@enum=new[]{"value"}},value=new{type="string"}},required=new[]{"section","id","field","value"},additionalProperties=false}}}
    };
    public static string NormalizeAnalysisJson(string response)
    {
        string text=response.Trim();
        if(!text.StartsWith("```",StringComparison.Ordinal))return text;
        var match=System.Text.RegularExpressions.Regex.Match(text,
            @"^```(?:json)?[ \t]*\r?\n(?<json>[\s\S]*?)\r?\n```[ \t]*$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if(!match.Success)throw new FormatException("Expected a single JSON Markdown block without surrounding text.");
        return match.Groups["json"].Value;
    }
    public void AcceptAnalysis(string json)
    {
        JsonObject doc;
        try
        {
            string normalized=NormalizeAnalysisJson(json);
            using var parsed=JsonDocument.Parse(normalized);
            void CheckUnique(JsonElement element)
            {
                if(element.ValueKind==JsonValueKind.Object)
                {
                    var keys=new HashSet<string>(StringComparer.Ordinal);
                    foreach(var property in element.EnumerateObject())
                    {
                        if(!keys.Add(property.Name))throw new FormatException("Duplicate JSON property: "+property.Name);
                        CheckUnique(property.Value);
                    }
                }
                else if(element.ValueKind==JsonValueKind.Array)
                    foreach(var item in element.EnumerateArray())CheckUnique(item);
            }
            CheckUnique(parsed.RootElement);
            doc=JsonNode.Parse(normalized) as JsonObject??throw new FormatException("Expected a JSON object.");
        }
        catch(JsonException error){throw new FormatException($"Invalid JSON at line {error.LineNumber}, byte {error.BytePositionInLine}: {error.Message} Return a valid JSON object with hypotheses and intentions.",error);}
        if(doc.Any(p=>p.Key is not ("hypotheses" or "intentions")))throw new FormatException("Only hypotheses and intentions may be revised; remove other properties.");
        Dictionary<string,string> Read(string key)
        {
            if(doc[key] is not JsonObject obj)throw new FormatException("Expected object: "+key+". Supply both hypotheses and intentions as objects.");
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var p in obj)
                if(p.Value is not JsonValue v||!v.TryGetValue<string>(out var s)||string.IsNullOrWhiteSpace(s))
                    throw new FormatException("Expected nonempty string values in "+key);
                else result[p.Key]=s;
            return result;
        }
        var h=Read("hypotheses");var i=Read("intentions");
        hypotheses.Clear();foreach(var p in h)hypotheses[p.Key]=p.Value;
        intentions.Clear();foreach(var p in i)intentions[p.Key]=p.Value;
        LastReviewedChanges=Changes();
        MarkReviewed();
    }
    public const string AnalysisInstruction="""
        changes lists IDs of changed facts in state.facts.
        Проанализируй изменения и результаты последних операций. Оцени причины ошибок и прогресс.
        Обнови только hypotheses и intentions. Факты ведёт приложение по результатам инструментов.
        Верни JSON объект с двумя объектами hypotheses и intentions, где ключи — устойчивые идентификаторы,
        значения — строки. Удали устаревшие записи, отсутствующие в новой редакции.
        Не выдавай предположения за факты. Не вызывай инструменты.
        """;
}
