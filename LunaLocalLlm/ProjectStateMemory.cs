using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace LunaLocalLlm;

public sealed class ProjectStateMemory
{
    public sealed record Entry(string Text,string Source,string Confidence);
    public sealed record Revision(int Version,string Area,string Id,Entry? Before,Entry? After,string Source);
    readonly Dictionary<string,Entry> initial=new(StringComparer.Ordinal);
    readonly Dictionary<string,Entry?> currentOverrides=new(StringComparer.Ordinal);
    readonly Dictionary<string,Entry> task=new(StringComparer.Ordinal);
    readonly List<Revision> revisions=[];
    readonly List<JsonElement> messages=[];
    public void RecordMessage(object message)
    {
        var item=JsonSerializer.SerializeToElement(message);
        File.AppendAllText(Path.Combine(directory,"messages.jsonl"),Serialize(item)+Environment.NewLine,new UTF8Encoding(false));
        messages.Add(item);
    }
    public string ReadMessages(JsonElement args)
    {
        int start=args.TryGetProperty("message_start",out var a)&&a.TryGetInt32(out int n)?Math.Clamp(n,1,messages.Count+1):1;
        int limit=args.TryGetProperty("limit",out var b)&&b.TryGetInt32(out int l)?Math.Clamp(l,1,20):5;
        var page=messages.Skip(start-1).Take(limit).Select((m,i)=>new{number=start+i,message=m}).ToArray();
        int next=start+page.Length;
        return Serialize(new{messages=page,total=messages.Count,next_start=next<=messages.Count?(int?)next:null});
    }
    public static object HistoryDefinition(object definition)
    {
        var node=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(definition))!;
        var function=node["function"]!;
        function["description"]=function["description"]!.GetValue<string>()+" scope=messages читает историю сообщений задачи без системных инструкций; message_start задаёт начальный номер, next_start — следующую страницу.";
        var properties=function["parameters"]!["properties"]!;
        properties["scope"]=System.Text.Json.Nodes.JsonNode.Parse("""{"type":"string","enum":["operations","messages"]}""");
        properties["message_start"]=System.Text.Json.Nodes.JsonNode.Parse("""{"type":"integer"}""");
        return node;
    }
    readonly string directory;
    static readonly JsonSerializerOptions Options=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public ProjectStateMemory(string directory)
    {
        this.directory=directory;
        Directory.CreateDirectory(directory);
    }
    public static bool Handles(string name)=>name is "project_state_read" or "project_state_write";
    public static string Serialize(object value)=>JsonSerializer.Serialize(value,Options);
    Dictionary<string,Entry> Current()
    {
        var result=new Dictionary<string,Entry>(initial,StringComparer.Ordinal);
        foreach(var (id,value) in currentOverrides)
            if(value==null)result.Remove(id);else result[id]=value;
        return result;
    }
    public object Context()=>new{current=Current(),task};
    public object Diagnostic()=>new{version=revisions.Count,initial,current=Current(),task,revisions};
    public string Execute(string name,JsonElement args)
    {
        string? Value(string key)=>args.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        if(name=="project_state_read")
        {
            string? area=Value("area"),id=Value("id");
            if(area=="delta")
            {
                var current=Current();
                var changes=initial.Keys.Union(current.Keys).Order(StringComparer.Ordinal)
                    .Where(k=>!initial.TryGetValue(k,out var a)||!current.TryGetValue(k,out var b)||a.Text!=b.Text||a.Confidence!=b.Confidence)
                    .Select(k=>new{id=k,kind=!initial.ContainsKey(k)?"added":!current.ContainsKey(k)?"removed":"changed",
                        initial=initial.GetValueOrDefault(k),current=current.GetValueOrDefault(k)}).ToArray();
                return Serialize(new{changes,note="Разница представлений модели; проверяй фактические изменения по указанным источникам."});
            }
            IReadOnlyDictionary<string,Entry>? entries=area switch{"initial"=>initial,"current"=>Current(),"task"=>task,_=>null};
            if(entries==null)return "ERROR: area must be initial, current, task or delta";
            if(id==null)return Serialize(entries);
            return entries.TryGetValue(id,out var entry)?Serialize(new{id,entry}):"ERROR: unknown state id";
        }
        if(name!="project_state_write")return "ERROR: unknown state tool";
        string? target=Value("area"),key=Value("id"),text=Value("text"),source=Value("source"),confidence=Value("confidence")??"fact";
        bool remove=args.TryGetProperty("remove",out var flag)&&flag.ValueKind==JsonValueKind.True;
        if(target is not ("initial" or "current" or "task"))return "ERROR: area must be initial, current or task";
        if(string.IsNullOrWhiteSpace(key)||key.Length>200)return "ERROR: provide an id of at most 200 characters";
        if(string.IsNullOrWhiteSpace(source)||source.Length>2000)return "ERROR: source must identify the operation or evidence";
        if(confidence is not ("fact" or "hypothesis" or "intent" or "uncertain"))return "ERROR: invalid confidence";
        if(!remove&&(string.IsNullOrWhiteSpace(text)||text.Length>32000))return "ERROR: text must contain 1–32000 characters";
        var before=(target=="initial"?initial:target=="current"?Current():task).GetValueOrDefault(key);
        Entry? after=remove?null:new(text!,source,confidence);
        var revision=new Revision(revisions.Count+1,target,key,before,after,source);
        File.AppendAllText(Path.Combine(directory,"project-state-revisions.jsonl"),Serialize(revision)+Environment.NewLine,new UTF8Encoding(false));
        if(target=="current")currentOverrides[key]=after;
        else
        {
            var entries=target=="initial"?initial:task;
            if(after==null)entries.Remove(key);else entries[key]=after;
        }
        revisions.Add(revision);
        return Serialize(new{status=remove?"removed":before==null?"created":"updated",area=target,id=key,version=revisions.Count});
    }
    public static IReadOnlyList<object> Definitions()
    {
        static object Tool(string name,string description,object parameters)=>new{type="function",function=new{name,description,parameters}};
        return new object[]{
            Tool("project_state_read","Читает initial, current, task или delta. Delta сравнивает представления, а не файловую систему.",new{type="object",properties=new{area=new{type="string",@enum=new[]{"initial","current","task","delta"}},id=new{type="string"}},required=new[]{"area"},additionalProperties=false}),
            Tool("project_state_write","Создаёт или изменяет одну запись состояния. Укажи источник сведений. remove=true удаляет запись выбранного состояния.",new{type="object",properties=new{area=new{type="string",@enum=new[]{"initial","current","task"}},id=new{type="string"},text=new{type="string"},source=new{type="string"},confidence=new{type="string",@enum=new[]{"fact","hypothesis","intent","uncertain"}},remove=new{type="boolean"}},required=new[]{"area","id","source"},additionalProperties=false})
        };
    }
    public const string Instruction="""
        Веди представление проекта с помощью project_state_read и project_state_write.
        initial описывает исходное состояние по мере исследования. Исправляй его при обнаружении ошибок в исходных сведениях. current изначально наследует initial и отражает подтверждённые изменения проекта. Обновляй отдельные записи current после существенных изменений. task хранит текущие цели, препятствия, решения и следующие действия.
        Указывай источник существенных сведений (например номер рабочей операции). Различай факты, гипотезы, намерения и неопределённость. Не считай неудачную операцию изменением проекта без проверки.
        Используй уже известные сведения. При необходимости читай initial и delta через project_state_read, а историю через history_search. Delta отражает различия представлений, которые требуют проверки по источникам.
        Выполнение задачи важнее обслуживания состояния. Исследуй нужную часть проекта и продолжай работу без обязательного полного обследования.
        """;
}
