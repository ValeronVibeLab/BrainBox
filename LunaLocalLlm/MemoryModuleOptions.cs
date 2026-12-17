namespace LunaLocalLlm;

public enum ContextStrategy { FullHistory, CurrentCycle, RecentIterations, LastGroup }

public sealed class MemoryModuleOptions
{
    public ContextStrategy Context {get;set;}=ContextStrategy.FullHistory;
    public int RecentIterations {get;set;}=5;
    public bool HistoryArchive {get;set;}=true;
    public bool HistorySearch {get;set;}=true;
    public bool WorkingMemory {get;set;}=true;
    public bool StructuredMemory {get;set;}=true;
    public bool StateTracking {get;set;}
    public bool InitialAnalysis {get;set;}=true;
    public bool PeriodicAnalysis {get;set;}
    public int AnalysisInterval {get;set;}=5;
    public bool AnalysisAfterError {get;set;}
    public bool AnalysisOnRepetition {get;set;}
    public bool AnalysisBeforeCompletion {get;set;}
    public bool TaskProgress {get;set;}
    public bool CompletionCriteria {get;set;}
    public bool VerifyEvidence {get;set;}
    public bool AutomaticCompletion {get;set;}
    public bool RepetitionControl {get;set;}
    public bool ContextInspector {get;set;}=false;
    public Dictionary<string,bool> Sections {get;set;}=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Knowledge"]=false,["Project"]=true,["Filesystem"]=false,["Environment"]=false,
        ["Tools"]=true,["Dependencies"]=false,["Progress"]=false,["Experience"]=false,
        ["Completion Criteria"]=false,["Next Action"]=false,["Notes"]=false
    };
    public IReadOnlyList<string> Validate(bool evidencePreset=false)
    {
        var errors=new List<string>();
        Sections=new Dictionary<string,bool>(Sections??new(),StringComparer.OrdinalIgnoreCase);
        if(RecentIterations is <1 or >100)errors.Add("Число последних итераций должно быть от 1 до 100.");
        if(AnalysisInterval is <1 or >100)errors.Add("Интервал анализа должен быть от 1 до 100.");
        if(HistorySearch&&!HistoryArchive)errors.Add("Поиск по истории требует включённого архива.");
        if(StructuredMemory&&!WorkingMemory)errors.Add("Разделы памяти требуют включённой рабочей памяти.");
        if(StateTracking&&!StructuredMemory)errors.Add("Отслеживание состояний требует разделов памяти.");
        if((InitialAnalysis||PeriodicAnalysis||AnalysisAfterError||AnalysisOnRepetition||AnalysisBeforeCompletion)&&!WorkingMemory)errors.Add("Самоанализ требует включённой рабочей памяти.");
        if(!evidencePreset&&(PeriodicAnalysis||AnalysisAfterError||AnalysisOnRepetition||AnalysisBeforeCompletion)&&!InitialAnalysis)errors.Add("Дополнительный самоанализ требует первоначального анализа.");
        if(AnalysisOnRepetition&&!RepetitionControl)errors.Add("Анализ при повторении требует контроля повторений.");
        if(RepetitionControl&&!HistoryArchive)errors.Add("Контроль повторений требует архива действий.");
        if(!StructuredMemory&&Sections.Where(x=>x.Value).Any(x=>x.Key is not ("Knowledge" or "Progress" or "Completion Criteria" or "Next Action")))errors.Add("Дополнительные разделы требуют структурированной памяти.");
        if(!TaskProgress&&Sections.GetValueOrDefault("Progress"))errors.Add("Отключите раздел Progress вместе с модулем прогресса.");
        if(!CompletionCriteria&&Sections.GetValueOrDefault("Completion Criteria"))errors.Add("Отключите раздел Completion Criteria вместе с модулем критериев.");
        if(TaskProgress&&!Sections.GetValueOrDefault("Progress"))errors.Add("Прогресс задачи требует раздела Progress.");
        if(CompletionCriteria&&!Sections.GetValueOrDefault("Completion Criteria"))errors.Add("Критерии завершения требуют раздела Completion Criteria.");
        if(AutomaticCompletion&&(!CompletionCriteria||!VerifyEvidence))errors.Add("Автоматическое завершение требует критериев и проверки результатов.");
        if(CompletionCriteria&&!WorkingMemory)errors.Add("Критерии завершения требуют рабочей памяти.");
        if(TaskProgress&&!WorkingMemory)errors.Add("Прогресс задачи требует рабочей памяти.");
        if((PeriodicAnalysis||AnalysisAfterError||AnalysisOnRepetition||AnalysisBeforeCompletion)&&!InitialAnalysis&&!WorkingMemory)errors.Add("Анализ без первоначального плана требует рабочей памяти.");
        return errors;
    }
}
