using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace LunaLocalLlm;

public sealed class ReflectivePlan
{
    public string Plan {get;private set;}="";
    public int Version {get;private set;}
    public int WorkOperations {get;set;}
    public int Iterations {get;set;}
    public int Cycle {get;set;}=1;
    public string? Candidate {get;set;}
    public List<object> CycleHistory {get;}=[];
    public bool Pending {get;set;}=true;
    public List<object> LastGroup {get;set;}=[];
    readonly List<JsonElement> messages=[];
    readonly Dictionary<int,bool> evidence=[];
    public JsonObject? Document {get;private set;}
    public bool Complete=>Document?["completion_criteria"] is JsonArray criteria&&criteria.Count>0&&criteria.All(c=>c?["status"]?.GetValue<string>()=="Verified");
    public bool Blocked=>Document?["completion_criteria"] is JsonArray criteria&&criteria.Count>0&&criteria.All(c=>c?["status"]?.GetValue<string>() is "Verified" or "Blocked")&&!Complete;
    public object Evidence()=>evidence.Select(x=>new{id=x.Key,success=x.Value}).ToArray();
    public int RecordOperation(bool success){int id=evidence.Count+1;evidence[id]=success;return id;}
    public void RecordMessage(object message)=>messages.Add(JsonSerializer.SerializeToElement(message));
    public string ReadMessages(JsonElement args)
    {
        int start=args.TryGetProperty("message_start",out var a)&&a.TryGetInt32(out int n)?Math.Clamp(n,1,messages.Count+1):1;
        int limit=args.TryGetProperty("limit",out var b)&&b.TryGetInt32(out int l)?Math.Clamp(l,1,20):5;
        var page=messages.Skip(start-1).Take(limit).Select((m,i)=>new{number=start+i,message=m}).ToArray();
        return Encode(new{messages=page,total=messages.Count,next_start=start+page.Length<=messages.Count?(int?)(start+page.Length):null});
    }
    public void Accept(string plan)
    {
        JsonObject next;try{next=JsonNode.Parse(plan) as JsonObject??throw new FormatException("Plan must be a JSON object.");}catch(JsonException e){throw new FormatException("Invalid plan JSON.",e);}
        foreach(string section in new[]{"knowledge","progress","completion_criteria"})
        {
            if(next[section] is not JsonArray entries)throw new FormatException("Missing section: "+section);
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var entry in entries)
            {
                string? id=entry?["id"]?.GetValue<string>();
                // Some models supply the result and status without repeating a description.
                if(section=="progress"&&entry is JsonObject progress&&string.IsNullOrWhiteSpace(progress["description"]?.ToString())&&!string.IsNullOrWhiteSpace(progress["result"]?.ToString()))
                    progress["description"]=progress["result"]!.ToString();
                if(string.IsNullOrWhiteSpace(id)||!ids.Add(id)||string.IsNullOrWhiteSpace(entry?["description"]?.GetValue<string>()))throw new FormatException("Invalid entry in "+section+" (id="+(id??"missing")+"): id must be unique and description must be nonempty.");
                string? status=entry?["status"]?.GetValue<string>();
                if(section=="progress"&&status is not ("Pending" or "InProgress" or "Completed" or "Failed" or "Blocked"))throw new FormatException("Invalid progress status.");
                if(section=="completion_criteria"&&status is not ("Pending" or "Verified" or "Blocked"))throw new FormatException("Invalid criterion status.");
                if(section=="progress"&&entry?["operation"] is { } reference&&(!int.TryParse(reference.ToString(),out int operationId)||!evidence.ContainsKey(operationId)))throw new FormatException("Unknown progress operation.");
                if(section=="completion_criteria"&&status=="Verified")
                {
                    if(entry?["evidence"] is not JsonArray refs||refs.Count==0||refs.Any(r=>r==null||!int.TryParse(r.ToString(),out int op)||!evidence.GetValueOrDefault(op)))throw new FormatException("Verified criterion requires successful operation IDs.");
                }
                if(section=="completion_criteria"&&status=="Blocked"&&string.IsNullOrWhiteSpace(entry?["reason"]?.GetValue<string>()))throw new FormatException("Blocked criterion requires reason.");
            }
            if(section=="completion_criteria"&&entries.Count==0)throw new FormatException("At least one completion criterion is required.");
            if(Document?[section] is JsonArray old)
                foreach(var prior in old)
                {
                    string id=prior!["id"]!.GetValue<string>();
                    var updated=entries.FirstOrDefault(e=>e?["id"]?.GetValue<string>()==id);
                    if(updated==null)throw new FormatException("Existing entry must be retained: "+id);
                    if(section=="completion_criteria"&&prior["description"]?.ToString()!=updated["description"]?.ToString()&&string.IsNullOrWhiteSpace(updated["change_reason"]?.ToString()))throw new FormatException("Criterion change requires reason: "+id+". Keep the previous description verbatim: "+prior["description"]?.ToString()+" or provide change_reason.");
                    if(section=="progress"&&prior["status"]?.ToString()=="Completed"&&updated["status"]?.ToString()!="Completed"&&string.IsNullOrWhiteSpace(updated["change_reason"]?.ToString()))throw new FormatException("Completed action change requires reason: "+id);
                }
        }
        Document=next;Plan=next.ToJsonString(new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});Version++;Pending=false;
    }
    public static object Changes(string previous,string current)
    {
        var before=string.IsNullOrEmpty(previous)?new JsonObject():JsonNode.Parse(previous)!.AsObject();
        var after=JsonNode.Parse(current)!.AsObject();
        var changes=new List<object>();
        foreach(string section in new[]{"knowledge","progress","completion_criteria"})
        {
            var old=(before[section] as JsonArray??new JsonArray()).Where(n=>n!=null).ToDictionary(n=>n!["id"]!.ToString(),n=>n);
            foreach(var item in after[section]!.AsArray())
            {
                string id=item!["id"]!.ToString();old.TryGetValue(id,out var prior);
                if(!JsonNode.DeepEquals(prior,item))changes.Add(new{section,id,before=prior,after=item});
            }
        }
        return changes;
    }
    public static string Encode(object value)=>JsonSerializer.Serialize(value,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    public const string WorkInstruction="Выполняй задачу пользователя по рабочему плану. Выбери следующее действие инструментом или дай итоговый ответ после проверки результата. История доступна через history_search. Учитывай ошибки и отличай подтверждённые сведения от предположений.";
    public const string AnalysisInstruction="""
        Изучи предыдущий план и все результаты текущего цикла. Верни только полный JSON документ с массивами knowledge, progress, completion_criteria и полем next_action. Каждый элемент имеет id и description. knowledge содержит подтверждённые знания. progress содержит status (Pending, InProgress, Completed, Failed, Blocked), result и operation (номер операции при наличии). completion_criteria содержит status (Pending, Verified, Blocked), evidence (массив номеров успешных операций) и reason для блокировки. При первом анализе сформулируй конкретные критерии исходной задачи. Сохраняй стабильные id, выполненные действия и критерии. Для изменения описания критерия или статуса завершённого действия укажи change_reason. Исправляй знания по доказательствам. Проверяй каждый критерий по фактическим результатам. Если осталось что выполнить, укажи следующее действие. Если задача невозможна, укажи причины блокировки. Номера операций доступны в evidence_index. Не утверждай неподтверждённое.
        """;
}
