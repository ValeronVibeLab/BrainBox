using System.IO;
using System.Text.Json;

namespace LunaLocalLlm;

public sealed class AppPreferences
{
    public string ModelSource { get; set; } = ModelSourceKind.LocalGguf;
    public string OpenAiModelId { get; set; } = "";
    public bool StartupContextInspector {get;set;}=true;
    public string? LastModelPath { get; set; }
    public bool HistoryEnabled { get; set; } = true;
    public bool VoiceEnabled { get; set; }
    public bool LaboratoryToolsEnabled { get; set; } = true;
    public bool LaboratoryFullAccessEnabled { get; set; } = true;
    public bool LaboratoryRestrictToWorkspace { get; set; }
    public AgentExecutionOptions AgentExecution {get;set;}=new();
    public AgentModuleSettings AgentModules {get;set;}=new();
    public string? DevelopmentWorkspacePath { get; set; } = @"E:\OfflineVibecode";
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
