using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace LunaLocalLlm;

public sealed class StructuredStateMemory
{
    static readonly string[] Blocks=["PROJECT","FILESYSTEM","TOOLS","ENVIRONMENT","DEPENDENCIES","TASK","EXPERIENCE"];
    static readonly JsonSerializerOptions Options=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    sealed class Entry
    {
        public Dictionary<string,JsonNode?> Initial {get;set;}=new(StringComparer.Ordinal);
        public Dictionary<string,JsonNode?> Current {get;set;}=new(StringComparer.Ordinal);
        public string Status {get;set;}="Unknown";
        public string Source {get;set;}="";
        public int Revision {get;set;}
    }
    readonly Dictionary<string,Dictionary<string,Entry>> blocks=Blocks.ToDictionary(x=>x,x=>new Dictionary<string,Entry>(StringComparer.Ordinal));
    readonly string directory;
    readonly List<JsonElement> messages=[];
    public void RecordMessage(object message)
    {
        var item=JsonSerializer.SerializeToElement(message);
        File.AppendAllText(Path.Combine(directory,"messages.jsonl"),Encode(item)+Environment.NewLine);
        messages.Add(item);
    }
    public string ReadMessages(JsonElement args)
    {
        int start=args.TryGetProperty("message_start",out var a)&&a.TryGetInt32(out int n)?Math.Clamp(n,1,messages.Count+1):1;
        int limit=args.TryGetProperty("limit",out var b)&&b.TryGetInt32(out int l)?Math.Clamp(l,1,20):5;
        var page=messages.Skip(start-1).Take(limit).Select((m,i)=>new{number=start+i,message=m}).ToArray();
        int next=start+page.Length;
        return Encode(new{messages=page,total=messages.Count,next_start=next<=messages.Count?(int?)next:null});
    }
    readonly Dictionary<string,string> officialTools;
    int revision;
    public StructuredStateMemory(string directory,IReadOnlyList<object> workingTools)
    {
        this.directory=directory;Directory.CreateDirectory(directory);
        officialTools=workingTools.Select(x=>JsonSerializer.SerializeToElement(x).GetProperty("function"))
            .ToDictionary(x=>x.GetProperty("name").GetString()!,x=>x.GetProperty("description").GetString()!,StringComparer.Ordinal);
    }
    public static bool Handles(string name)=>name is "memory_read" or "memory_write";
    static string Encode(object x)=>JsonSerializer.Serialize(x,Options);
    static string? Value(JsonElement a,string k)=>a.TryGetProperty(k,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    static string Normalize(string? block)=>block?.ToUpperInvariant()??"";
    object View(string block,string id,Entry e)=>new{id,block,initial=e.Initial,current=Effective(e),e.Status,e.Source,e.Revision};
    static Dictionary<string,JsonNode?> Effective(Entry e)
    {
        var result=e.Initial.ToDictionary(x=>x.Key,x=>x.Value?.DeepClone(),StringComparer.Ordinal);
        foreach(var (key,value) in e.Current)result[key]=value?.DeepClone();
        return result;
    }
    public object Index()=>blocks.ToDictionary(x=>x.Key,x=>x.Value.Keys.Order(StringComparer.Ordinal).ToArray());
    public object Task()=>blocks["TASK"].Select(x=>View("TASK",x.Key,x.Value)).ToArray();
    public object Diagnostic()=>new{index=Index(),blocks=blocks.ToDictionary(b=>b.Key,b=>b.Value.Select(e=>View(b.Key,e.Key,e.Value)).ToArray()),version=revision};
    public string Execute(string name,JsonElement args)
    {
        string block=Normalize(Value(args,"block"));string? id=Value(args,"id");
        if(name=="memory_read")
        {
            if(block=="")return Encode(new{index=Index(),task=Task()});
            if(!blocks.TryGetValue(block,out var entries))return "ERROR: unknown block";
            if(block=="TOOLS"&&Value(args,"state")=="initial")return Encode(officialTools);
            if(id!=null&&!entries.ContainsKey(id))return "ERROR: unknown memory id";
            var selected=id==null?entries:entries.Where(x=>x.Key==id).ToDictionary();
            if(Value(args,"state")=="delta")return Encode(selected.Select(x=>new{id=x.Key,delta=Effective(x.Value).Where(y=>!x.Value.Initial.TryGetValue(y.Key,out var old)||!JsonNode.DeepEquals(old,y.Value)).ToDictionary(y=>y.Key,y=>new{initial=x.Value.Initial.GetValueOrDefault(y.Key),current=y.Value})}).ToArray());
            return Value(args,"state") switch {"initial"=>Encode(selected.Select(x=>new{id=x.Key,block,state=x.Value.Initial,x.Value.Status,x.Value.Source,x.Value.Revision}).ToArray()),"current"=>Encode(selected.Select(x=>new{id=x.Key,block,state=Effective(x.Value),x.Value.Status,x.Value.Source,x.Value.Revision}).ToArray()),_=>Encode(selected.Select(x=>View(block,x.Key,x.Value)).ToArray())};
        }
        if(name!="memory_write")return "ERROR: unknown memory tool";
        if(!blocks.TryGetValue(block,out var target))return "ERROR: unknown block";
        if(block=="TOOLS"&&Value(args,"state")=="initial")return "ERROR: official tool definitions are read-only";
        if(string.IsNullOrWhiteSpace(id)||id.Length>200)return "ERROR: id required, max 200 characters";
        string state=Value(args,"state")??"current";
        if(state is not ("initial" or "current"))return "ERROR: state must be initial or current";
        if(block is "TASK" or "EXPERIENCE" && state=="initial")return "ERROR: block has no initial state";
        string status=Value(args,"status")??(target.TryGetValue(id!,out var previous)?previous.Status:"Unknown"),source=Value(args,"source")??(target.TryGetValue(id!,out var previousSource)?previousSource.Source:"");
        if(status is not ("Unknown" or "Confirmed" or "Assumed" or "Stale"))return "ERROR: invalid status";
        if(status=="Confirmed"&&string.IsNullOrWhiteSpace(source))return "ERROR: confirmed entry requires source";
        string? field=Value(args,"field");if(string.IsNullOrWhiteSpace(field)||field.Length>100)return "ERROR: field required";
        if(!args.TryGetProperty("value",out var raw))return "ERROR: value required";
        if(block=="FILESYSTEM"&&field=="path"&&!args.TryGetProperty("root",out _)&&!target.ContainsKey(id))return "ERROR: filesystem path requires root";
        bool existed=target.TryGetValue(id,out var entry);entry??=new();
        var before=Encode(View(block,id,entry));
        var fields=state=="initial"?entry.Initial:entry.Current;
        bool changed=!fields.TryGetValue(field,out var old)||!JsonNode.DeepEquals(old,JsonNode.Parse(raw.GetRawText()));
        if(changed)fields[field]=JsonNode.Parse(raw.GetRawText());
        if(block=="FILESYSTEM"&&field=="path"&&args.TryGetProperty("root",out var root))fields["root"]=JsonNode.Parse(root.GetRawText());
        entry.Status=status;entry.Source=source;entry.Revision=++revision;
        var after=Encode(View(block,id,entry));
        File.AppendAllText(Path.Combine(directory,"revisions.jsonl"),Encode(new{revision,block,id,before,after,source})+Environment.NewLine);
        target[id]=entry;
        return Encode(new{status=existed?"updated":"created",id,block,state,field,changed,revision});
    }
    public static IReadOnlyList<object> Definitions()
    {
        static object Tool(string name,string description,object parameters)=>new{type="function",function=new{name,description,parameters}};
        return new object[]{
            Tool("memory_read","Читает индекс, TASK, блок, запись, initial/current или delta. Без block возвращает индекс и TASK.",new{type="object",properties=new{block=new{type="string"},id=new{type="string"},state=new{type="string"}},additionalProperties=false}),
            Tool("memory_write","Изменяет одно поле записи. Confirmed требует source. Для FILESYSTEM path укажи root. Официальное описание TOOLS доступно только для чтения.",new{type="object",properties=new{block=new{type="string"},id=new{type="string"},state=new{type="string"},field=new{type="string"},value=new{},status=new{type="string"},source=new{type="string"},root=new{type="string"}},required=new[]{"block","id","field","value"},additionalProperties=false})
        };
    }
    public const string Instruction="""
        Структурированная память — твоё рабочее представление о проекте и среде. Перед действием определи необходимые сведения. Используй текущий контекст или memory_read. Если сведения неизвестны, исследуй нужную часть среды и сохрани значимые результаты через memory_write.
        PROJECT, FILESYSTEM, TOOLS, ENVIRONMENT и DEPENDENCIES имеют исходное initial и текущее current. TASK хранит текущую работу, EXPERIENCE — практический опыт. Current наследует initial и допускает точечные изменения. Unknown означает неизвестно, Confirmed требует источника, Assumed — предположение, Stale — необходимость проверки.
        Используй подтверждённые сведения. При противоречии проверь результат, исправь запись и учти опыт. После существенного подтверждённого изменения обнови current. Не считай впервые обнаруженный файл созданным тобой. История доступна через history_search. Не перечитывай и не записывай несущественное. Главная цель — задача пользователя.
        """;
}
