using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LunaLocalLlm;

public sealed class ActiveMemorySession
{
    sealed record Operation(int Number,string Tool,JsonElement Arguments,string Result);
    readonly List<Operation> operations=[];
    readonly List<string> history=[];
    readonly Dictionary<string,string> notebook=new(StringComparer.Ordinal);
    readonly string directory;
    readonly bool persist;
    static readonly JsonSerializerOptions JsonOptions=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string DirectoryPath=>directory;
    public string MemoryFilePath=>Path.Combine(directory,"memory-current.json");
    public string MemoryRevisionsPath=>Path.Combine(directory,"memory-revisions.jsonl");
    public void SaveMemoryDocument(string document)
    {
        Directory.CreateDirectory(directory);
        var temporary=MemoryFilePath+".tmp";
        File.WriteAllText(temporary,document,new UTF8Encoding(false));
        File.Move(temporary,MemoryFilePath,true);
        using var parsed=JsonDocument.Parse(document);
        File.AppendAllText(MemoryRevisionsPath,JsonSerializer.Serialize(new{saved_utc=DateTimeOffset.UtcNow,document=parsed.RootElement},JsonOptions)+Environment.NewLine,new UTF8Encoding(false));
    }
    public ActiveMemorySession(string root,Guid id,bool persist=true)
    {
        this.persist=persist;directory=Path.Combine(root,id.ToString("N"));if(persist)Directory.CreateDirectory(directory);
    }
    public void Record(string kind,object data)
    {
        string entry=JsonSerializer.Serialize(new{sequence=history.Count+1,kind,data},JsonOptions);
        if(persist)File.AppendAllText(Path.Combine(directory,"history.jsonl"),entry+Environment.NewLine,new UTF8Encoding(false));
        history.Add(entry);
        if(kind=="tool-result")
        {
            var item=JsonSerializer.SerializeToElement(data);
            string? tool=item.GetProperty("Name").GetString();
            if(tool!=null&&!Handles(tool)&&!ProjectStateMemory.Handles(tool)&&!StructuredStateMemory.Handles(tool))
                operations.Add(new(operations.Count+1,tool,item.GetProperty("arguments").Clone(),
                    item.GetProperty("result").GetProperty("Text").GetString()??string.Empty));
        }
    }
    public string Notebook()=>JsonSerializer.Serialize(notebook,JsonOptions);
    public static object ReadableAssistantMessage(JsonElement message)
    {
        var node=JsonNode.Parse(message.GetRawText())!;
        if(node["tool_calls"] is JsonArray calls)
            foreach(var call in calls)
                if(call?["function"] is JsonObject function&&function["arguments"] is JsonValue value&&value.TryGetValue<string>(out var raw))
                    try{function["arguments"]=JsonSerializer.Serialize(JsonNode.Parse(raw),JsonOptions);}catch(JsonException){}
        return node;
    }
    public string Execute(string name,JsonElement args)
    {
        string? Value(string key)=>args.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        if(name=="memory_read")
        {
            var id=Value("id");
            if(id==null)return Notebook();
            return notebook.TryGetValue(id,out var text)?JsonSerializer.Serialize(new{id,text},JsonOptions):"ERROR: unknown memory id";
        }
        if(name=="memory_write")
        {
            string? id=Value("id"),text=Value("text");
            if(string.IsNullOrWhiteSpace(text)||text.Length>32000)return "ERROR: text must contain 1–32000 characters";
            if(id!=null&&string.IsNullOrWhiteSpace(id))return "ERROR: memory id must not be empty";
            id??=Guid.NewGuid().ToString("N");
            bool existed=notebook.ContainsKey(id);
            var updated=new Dictionary<string,string>(notebook,StringComparer.Ordinal){[id]=text};
            var state=JsonSerializer.Serialize(updated,JsonOptions);
            File.WriteAllText(Path.Combine(directory,"notebook.json.tmp"),state,new UTF8Encoding(false));
            File.Move(Path.Combine(directory,"notebook.json.tmp"),Path.Combine(directory,"notebook.json"),true);
            notebook[id]=text;
            Record("notebook-write",new{id,text,notebook});
            return JsonSerializer.Serialize(new{status=existed?"updated":"created",id},JsonOptions);
        }
        if(name=="history_search")
        {
            string? query=Value("query");
            int Number(string key,int fallback,int min,int max)=>args.TryGetProperty(key,out var v)&&v.TryGetInt32(out int n)?Math.Clamp(n,min,max):fallback;
            bool recent=args.TryGetProperty("recent",out var flag)&&flag.ValueKind==JsonValueKind.True;
            int limit=Number("limit",5,1,20),neighbors=Number("neighbors",1,0,3);
            bool direct=args.TryGetProperty("operation",out var opNumber);
            if(!direct&&!recent&&string.IsNullOrWhiteSpace(query))return "ERROR: provide query, recent=true or operation";
            if(query?.Length>1000)return "ERROR: query is too long";
            IEnumerable<Operation> selected;
            if(direct)
            {
                if(!opNumber.TryGetInt32(out int number)||number<1||number>operations.Count)return "ERROR: unknown operation number";
                selected=new[]{operations[number-1]};
            }
            else if(recent)selected=operations.TakeLast(limit).Reverse();
            else
            {
                var matches=operations.Where(op=>op.Tool.Contains(query!,StringComparison.OrdinalIgnoreCase)
                    ||JsonSerializer.Serialize(op.Arguments,JsonOptions).Contains(query!,StringComparison.OrdinalIgnoreCase)
                    ||op.Result.Contains(query!,StringComparison.OrdinalIgnoreCase)).Reverse().Take(limit).ToArray();
                var numbers=new HashSet<int>();
                foreach(var match in matches)
                    for(int n=Math.Max(1,match.Number-neighbors);n<=Math.Min(operations.Count,match.Number+neighbors);n++)numbers.Add(n);
                var matchNumbers=matches.Select(op=>op.Number).ToHashSet();
                selected=operations.Where(op=>matchNumbers.Contains(op.Number)).Reverse()
                    .Concat(operations.Where(op=>numbers.Contains(op.Number)&&!matchNumbers.Contains(op.Number)).Reverse()).Take(20);
            }
            var selectedOperations=selected.ToArray();
            int perResult=Math.Max(1,12000/Math.Max(1,selectedOperations.Length));
            var output=new List<object>();
            foreach(var op in selectedOperations)
            {
                int offset=direct?Number("offset",0,0,int.MaxValue):0;
                if(offset>op.Result.Length)return "ERROR: offset exceeds result length";
                int length=direct?Number("length",op.Result.Length,1,int.MaxValue):perResult;
                int end=offset+(int)Math.Min((long)length,op.Result.Length-offset);
                string text=op.Result[offset..end];
                object result=offset==0&&end==op.Result.Length?text:
                    new{text,complete=false,offset,total_chars=op.Result.Length,next_offset=end<op.Result.Length?(int?)end:null,
                        retrieval=new{operation=op.Number}};
                output.Add(new{number=op.Number,tool=op.Tool,arguments=op.Arguments,result});
            }
            return JsonSerializer.Serialize(output,JsonOptions);
        }
        return "ERROR: unknown memory tool";
    }
    public static bool Handles(string name)=>name is "history_search" or "memory_read" or "memory_write";
    public static IReadOnlyList<object> Definitions()
    {
        static object Tool(string name,string description,object parameters)=>new{type="function",function=new{name,description,parameters}};
        return new object[]{
            Tool("history_search","Возвращает рабочие операции. recent=true получает последние операции; query выполняет текстовый поиск. Неполный result помечен complete=false: запроси operation по номеру для полного оригинала. offset и length позволяют читать его частями. Инструменты памяти исключены.",new{type="object",properties=new{query=new{type="string"},recent=new{type="boolean"},neighbors=new{type="integer"},limit=new{type="integer"},operation=new{type="integer"},offset=new{type="integer"},length=new{type="integer"}},additionalProperties=false}),
            Tool("memory_read","Читает записную книжку или запись по id.",new{type="object",properties=new{id=new{type="string"}},additionalProperties=false}),
            Tool("memory_write","Добавляет запись или заменяет текст записи с указанным id. Другие записи сохраняются.",new{type="object",properties=new{id=new{type="string"},text=new{type="string"}},required=new[]{"text"},additionalProperties=false})
        };
    }
    public const string Instruction="""
        Ты выполняешь задачу последовательно, используя доступные инструменты.

        Полная история твоей работы сохраняется, но не передаётся тебе автоматически. У тебя есть доступ к истории и собственной записной книжке.

        Если имеющихся сведений недостаточно для принятия решения, воспользуйся инструментами поиска по истории или чтения памяти.

        Сохраняй в записной книжке важные факты, результаты действий, обнаруженные ошибки, ограничения, принятые решения и сведения, которые могут понадобиться на последующих этапах работы.

        Дополняй существующие записи новыми сведениями и исправляй их, если появились подтверждённые изменения. Не удаляй актуальную информацию.

        Перед повторением ранее выполненного действия проверь его предыдущие результаты, если они тебе неизвестны.

        При возникновении ошибки установи её причину и рассмотри альтернативные способы решения.

        Отличай подтверждённые факты от предположений. Не выдумывай результаты действий. Если необходимая информация отсутствует, обратись к истории или выполни соответствующую проверку.

        Используй инструменты памяти по необходимости. Не обращайся к ним без конкретной цели.

        Основная задача имеет приоритет над обслуживанием памяти.
        """;
}
