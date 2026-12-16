using System.IO;
using System.Text;
using System.Text.Json;

namespace LunaLocalLlm;

public sealed class ActiveMemorySession
{
    readonly List<string> history=[];
    readonly Dictionary<string,string> notebook=new(StringComparer.Ordinal);
    readonly string directory;
    static readonly JsonSerializerOptions JsonOptions=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public string DirectoryPath=>directory;
    public ActiveMemorySession(string root,Guid id)
    {
        directory=Path.Combine(root,id.ToString("N"));Directory.CreateDirectory(directory);
    }
    public void Record(string kind,object data)
    {
        string entry=JsonSerializer.Serialize(new{sequence=history.Count+1,kind,data},JsonOptions);
        File.AppendAllText(Path.Combine(directory,"history.jsonl"),entry+Environment.NewLine,new UTF8Encoding(false));
        history.Add(entry);
    }
    public string Notebook()=>JsonSerializer.Serialize(notebook,JsonOptions);
    public string Execute(string name,JsonElement args)
    {
        string? Value(string key)=>args.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        if(name=="memory_read")
        {
            var id=Value("id");
            if(id==null)return Notebook();
            return notebook.TryGetValue(id,out var text)?JsonSerializer.Serialize(new{id,text}):"ERROR: unknown memory id";
        }
        if(name=="memory_write")
        {
            string? id=Value("id"),text=Value("text");
            if(string.IsNullOrWhiteSpace(text)||text.Length>32000)return "ERROR: text must contain 1–32000 characters";
            if(id!=null&&!notebook.ContainsKey(id))return "ERROR: unknown memory id";
            id??=Guid.NewGuid().ToString("N");
            var updated=new Dictionary<string,string>(notebook,StringComparer.Ordinal){[id]=text};
            var state=JsonSerializer.Serialize(updated);
            File.WriteAllText(Path.Combine(directory,"notebook.json.tmp"),state,new UTF8Encoding(false));
            File.Move(Path.Combine(directory,"notebook.json.tmp"),Path.Combine(directory,"notebook.json"),true);
            notebook[id]=text;
            Record("notebook-write",new{id,text,notebook});
            return JsonSerializer.Serialize(new{id,text});
        }
        if(name=="history_search")
        {
            string? query=Value("query");
            if(string.IsNullOrWhiteSpace(query))return "ERROR: query must not be empty";
            if(query.Length>1000)return "ERROR: query is too long";
            int Number(string key,int fallback,int min,int max)=>args.TryGetProperty(key,out var v)&&v.TryGetInt32(out int n)?Math.Clamp(n,min,max):fallback;
            int neighbors=Number("neighbors",1,0,3),limit=Number("limit",5,1,20);
            var matches=new List<object>();var seen=new HashSet<int>();int chars=0;
            for(int i=history.Count-1;i>=0&&matches.Count<limit;i--)
            {
                if(history[i].Contains("\"kind\":\"agent-request\"",StringComparison.Ordinal)||!history[i].Contains(query,StringComparison.OrdinalIgnoreCase))continue;
                var group=new List<object>();
                for(int j=Math.Max(0,i-neighbors);j<=Math.Min(history.Count-1,i+neighbors);j++)
                {
                    if(!seen.Add(j))continue;
                    string value=history[j];int remaining=12000-chars;if(remaining<=0)break;
                    if(value.Length>remaining)value=value[..remaining]+" [truncated]";
                    chars+=value.Length;group.Add(new{sequence=j+1,entry=value});
                }
                if(group.Count>0)matches.Add(new{match=i+1,neighbors=group});
                if(chars>=12000)break;
            }
            return JsonSerializer.Serialize(new{query,matches});
        }
        return "ERROR: unknown memory tool";
    }
    public static bool Handles(string name)=>name is "history_search" or "memory_read" or "memory_write";
    public static IReadOnlyList<object> Definitions()
    {
        static object Tool(string name,string description,object parameters)=>new{type="function",function=new{name,description,parameters}};
        return new object[]{
            Tool("history_search","Текстовый поиск по полной истории текущей задачи. Возвращает совпадения и соседние записи.",new{type="object",properties=new{query=new{type="string"},neighbors=new{type="integer"},limit=new{type="integer"}},required=new[]{"query"},additionalProperties=false}),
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
