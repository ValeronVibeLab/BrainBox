using System.IO;
using System.Text.Json;

namespace LunaLocalLlm;

public sealed class AppPreferences
{
    public string ModelSource { get; set; } = ModelSourceKind.LocalGguf;
    public string OpenAiModelId { get; set; } = "";
    public string? StartupContextMode {get;set;}="ReflectiveAgent";
    public bool StartupContextInspector {get;set;}=true;
    public string? LastModelPath { get; set; }
    public bool HistoryEnabled { get; set; } = true;
    public bool VoiceEnabled { get; set; } = true;
    public bool LaboratoryToolsEnabled { get; set; } = true;
    public bool LaboratoryFullAccessEnabled { get; set; }
    public bool LaboratoryRestrictToWorkspace { get; set; } = true;
    public MemoryModuleOptions MemoryModules {get;set;}=new();
    public AgentExecutionOptions AgentExecution {get;set;}=new();
    public int EvidenceAnalysisInterval {get;set;}=5;
    public int ReflectiveInterval {get;set;}=5;
    public ActiveReviewOptions ActiveReview {get;set;}=new();
    public AdaptiveMemoryOptions AdaptiveMemory {get;set;}=new();
    public string? DevelopmentWorkspacePath { get; set; }
    public string Language { get; set; } = "ru";
    public ResponseProcessingPreferences ResponseProcessing { get; set; } = new();

    static string PathName => Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm","app-settings.json");
    static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true};

    public static AppPreferences Load()
    {
        try
        {
            var settings=JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(PathName),JsonOptions)??new();
            settings.ResponseProcessing??=new();
            settings.Language=string.Equals(settings.Language,"en",StringComparison.OrdinalIgnoreCase)?"en":"ru";
            settings.ModelSource=ModelSourceKind.Normalize(settings.ModelSource);
            return settings;
        }
        catch{return new();}
    }

    public void Save()
    {
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";
        File.WriteAllText(temporary,JsonSerializer.Serialize(this,JsonOptions));File.Move(temporary,PathName,true);
    }
}
