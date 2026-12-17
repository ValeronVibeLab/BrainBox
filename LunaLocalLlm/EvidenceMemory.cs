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
    public void MarkReviewed()=>reviewed=operation;
    public string WorkingJson=>JsonSerializer.Serialize(new{facts,hypotheses,intentions},Options);
    static readonly JsonSerializerOptions Options=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string Execute(string name,JsonElement args)
    {
        string? Value(string k)=>args.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        string? section=Value("section"),id=Value("id"),text=Value("text");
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
            // A claim must match an existing structured fact exactly; free text cannot establish a fact.
            if(id!=null&&Value("field")=="value"&&args.TryGetProperty("value",out var value)&&value.ValueKind==JsonValueKind.String&&
                facts.Any(f=>f.Id==id&&f.Value==value.GetString()&&f.Status=="confirmed"))
                return JsonSerializer.Serialize(new{status="confirmed",id},Options);
            rejected.Add(new{id,reason="No matching confirmed structured evidence",text});
            return "ERROR: fact requires an exact confirmed evidence id and value; store interpretations in Hypotheses.";
        }
        var target=section?.Equals("Hypotheses",StringComparison.OrdinalIgnoreCase)==true?hypotheses:
            section?.Equals("Intentions",StringComparison.OrdinalIgnoreCase)==true?intentions:null;
        if(target==null||string.IsNullOrWhiteSpace(text))return "ERROR: provide Hypotheses or Intentions and text.";
        id=string.IsNullOrWhiteSpace(id)?Guid.NewGuid().ToString("N"):id;
        bool exists=target.ContainsKey(id);target[id]=text;
        return JsonSerializer.Serialize(new{status=exists?"updated":"created",id},Options);
    }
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
        Проанализируй изменения и результаты последних операций. Оцени причины ошибок и прогресс.
        Обнови только hypotheses и intentions. Факты ведёт приложение по результатам инструментов.
        Верни JSON объект с двумя объектами hypotheses и intentions, где ключи — устойчивые идентификаторы,
        значения — строки. Удали устаревшие записи, отсутствующие в новой редакции.
        Не выдавай предположения за факты. Не вызывай инструменты.
        """;
}
