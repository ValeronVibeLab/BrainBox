namespace LunaLocalLlm;

/// <summary>Thread-safe FIFO queue of additions for one running laboratory task.</summary>
public sealed class LaboratorySupplementQueue
{
    readonly object sync=new();
    readonly Queue<string> supplements=new();

    public bool HasPending { get { lock(sync)return supplements.Count>0; } }

    public void Add(string text)
    {
        if(string.IsNullOrWhiteSpace(text))return;
        lock(sync)supplements.Enqueue(text);
    }

    public IReadOnlyList<string> TakeAll()
    {
        lock(sync)
        {
            var result=supplements.ToArray();
            supplements.Clear();
            return result;
        }
    }
}
