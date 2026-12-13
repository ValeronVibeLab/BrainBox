using System.IO;
using System.Text.Json;

namespace LunaLocalLlm;

public sealed class ChatSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = AppText.DefaultChatTitle;
    public string Instructions { get; set; } = string.Empty;
    public List<ChatMessage> Messages { get; set; } = [];
    public List<ModelResponseMeasurement> Measurements { get; set; } = [];
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public override string ToString() => Title;
}

public sealed class ChatStore
{
    public int Version { get; set; } = 3;
    public string SystemInstructions { get; set; } = string.Empty;
    public Guid? CurrentChatId { get; set; }
    public List<ChatSession> Chats { get; set; } = [];
}

public static class ChatStorage
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public static string DataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LunaLocalLlm", "chats.json");

    public static ChatStore Load()
    {
        try
        {
            if(!File.Exists(DataPath))return new();
            var store=JsonSerializer.Deserialize<ChatStore>(File.ReadAllText(DataPath),JsonOptions)??new();
            store.SystemInstructions??=string.Empty;
            foreach(var chat in store.Chats){chat.Instructions??=string.Empty;chat.Messages??=[];chat.Measurements??=[];}
            return store;
        }
        catch(Exception ex)
        {
            try{File.Copy(DataPath,$"{DataPath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}",false);}catch{}
            AudioDiagnostics.Log($"chat storage read failed: {ex.Message}");
            return new();
        }
    }

    public static void Save(ChatStore store)
    {
        try
        {
            store.Version=3;var directory=Path.GetDirectoryName(DataPath)!;Directory.CreateDirectory(directory);
            var temporary=DataPath+".tmp";File.WriteAllText(temporary,JsonSerializer.Serialize(store,JsonOptions));
            File.Move(temporary,DataPath,true);
        }
        catch(Exception ex){AudioDiagnostics.Log($"chat storage write failed: {ex.Message}");}
    }
}
