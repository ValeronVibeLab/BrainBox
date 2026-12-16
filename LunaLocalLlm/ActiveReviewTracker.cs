namespace LunaLocalLlm;

public sealed record ActiveReviewOptions(bool Enabled=true,int Interval=5)
{
    public ActiveReviewOptions Normalize()=>this with{Interval=Math.Clamp(Interval,1,100)};
}
public sealed class ActiveReviewTracker(ActiveReviewOptions options)
{
    public int Operations {get;private set;}
    public bool Pending {get;private set;}
    bool sent;
    public void WorkCompleted()
    {
        if(!options.Enabled)return;
        Operations++;
        if(Operations>=options.Normalize().Interval)Pending=true;
    }
    public bool InstructionSent()
    {
        if(!Pending)return false;
        sent=true;return true;
    }
    public bool MemoryUpdated()
    {
        if(!Pending||!sent)return false;
        Operations=0;Pending=false;sent=false;return true;
    }
    public bool AwaitingResponse=>Pending&&sent;
    public const string Instruction="""
        Перед продолжением основной задачи проанализируй последние рабочие операции.

        Используй `history_search` с recent=true и limit=5, чтобы получить последние пять рабочих операций и их результаты.

        Сопоставь полученные сведения с содержимым своей записной книжки.

        Определи:

        - Какие новые сведения получены.
        - Какие действия выполнены успешно.
        - Какие ошибки возникли и каковы их причины.
        - Какие действия и неудачные подходы не следует повторять.
        - Какие сведения ещё необходимо получить.
        - Какое действие следует выполнить дальше.

        Используй `memory_write`, чтобы сохранить значимые сведения, дополнить или исправить существующие записи.

        Не заменяй актуальные сведения без основания. Не записывай предположения как подтверждённые факты.

        После актуализации памяти продолжи выполнение исходной задачи.
        """;
}
