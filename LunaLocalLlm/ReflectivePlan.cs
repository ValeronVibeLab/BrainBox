using System.IO;
using System.Text.Json;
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
    public void RecordMessage(object message)=>messages.Add(JsonSerializer.SerializeToElement(message));
    public string ReadMessages(JsonElement args)
    {
        int start=args.TryGetProperty("message_start",out var a)&&a.TryGetInt32(out int n)?Math.Clamp(n,1,messages.Count+1):1;
        int limit=args.TryGetProperty("limit",out var b)&&b.TryGetInt32(out int l)?Math.Clamp(l,1,20):5;
        var page=messages.Skip(start-1).Take(limit).Select((m,i)=>new{number=start+i,message=m}).ToArray();
        return Encode(new{messages=page,total=messages.Count,next_start=start+page.Length<=messages.Count?(int?)(start+page.Length):null});
    }
    public void Accept(string plan){Plan=plan;Version++;Pending=false;}
    public static string Encode(object value)=>JsonSerializer.Serialize(value,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
    public const string WorkInstruction="Выполняй задачу пользователя по рабочему плану. Выбери следующее действие инструментом или дай итоговый ответ после проверки результата. Полная история доступна через history_search. Учитывай ошибки и отличай подтверждённые результаты от предположений.";
    public const string AnalysisInstruction="""
        Проанализируй фактический результат последнего действия и сформируй новую полную версию рабочего плана. Используй предыдущий план и задачу пользователя. Сохрани актуальные сведения, исправь ошибки, убери устаревшее. Не повторяй неудачные подходы без новых оснований. Верни только рабочий документ с разделами: Цель, Текущее понимание, Последнее действие, Анализ результата, Проблемы, Проверенные подходы, Возможные решения, Рабочий план, Следующее действие, Критерии завершения, Дополнительные сведения. Разделы могут быть пустыми. Записывай практические выводы и решения. При наличии completion_candidate проверь критерии завершения. Начни документ словом COMPLETE, если задача подтверждённо завершена, или CONTINUE, если нужны действия. При первом запуске составь первоначальный план по задаче. Не заявляй о непроверенных изменениях.
        """;
}
