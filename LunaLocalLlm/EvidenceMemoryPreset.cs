namespace LunaLocalLlm;

public static class EvidenceMemoryPreset
{
    public static MemoryModuleOptions Create(int interval=5)=>new()
    {
        Context=ContextStrategy.FullHistory,HistoryArchive=true,HistorySearch=true,
        WorkingMemory=true,StructuredMemory=false,StateTracking=false,
        InitialAnalysis=false,PeriodicAnalysis=true,AnalysisInterval=Math.Clamp(interval,1,100),
        AnalysisAfterError=false,AnalysisOnRepetition=false,AnalysisBeforeCompletion=false,
        TaskProgress=false,CompletionCriteria=false,VerifyEvidence=true,AutomaticCompletion=false,
        RepetitionControl=false,ContextInspector=true,Sections=new(StringComparer.OrdinalIgnoreCase)
    };
}
