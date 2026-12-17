using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;

namespace LunaLocalLlm;

public partial class LaboratoryPanel : System.Windows.Controls.UserControl
{
    LaboratoryAgent? agent;LaboratoryWorkspace? workspace;int observedOperationCount;bool synchronizingModes;
    public string ModelTitle { get; set; }="Не загружена";
    public event Action<bool>? ToolsModeChanged;
    public event Action<bool>? FullAccessChanged;
    public event Action<string,bool>? ContextSelectionChanged;
    public event Action<string>? WorkspacePathChanged;
    public event Action<bool>? WorkspaceRestrictionChanged;
    public event Action? StopTaskRequested;

    public event Action<MemoryModuleOptions>? MemoryModulesChanged;
    public MemoryModuleOptions MemoryModules {get;set;}=new();
    void MemoryModules_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new MemoryModulesWindow(MemoryModules){Owner=Window.GetWindow(this)};
        WindowPlacementSettings.AttachAuxiliary(dialog,"memory-modules");
        if(dialog.ShowDialog()==true){MemoryModules=dialog.Options;ContextModeBox.SelectedIndex=6;MemoryModulesChanged?.Invoke(MemoryModules);}
    }
    public event Action<AgentExecutionOptions>? ExecutionOptionsChanged;
    void ExecutionOptions_Click(object sender,RoutedEventArgs e)
    {
        if(agent==null)return;
        var dialog=new AgentExecutionWindow(agent.ExecutionOptions){Owner=Window.GetWindow(this)};
        if(dialog.ShowDialog()==true){agent.ExecutionOptions=dialog.Options;ExecutionOptionsChanged?.Invoke(dialog.Options);}
    }
    void RefreshEnvironment_Click(object sender,RoutedEventArgs e)
    {
        LaboratoryEnvironmentPassport.Invalidate();
        LaboratoryDiagnostics.Log("Environment passport cache invalidated by user.");
    }
    public event Action<int>? EvidenceIntervalChanged;
    public event Action<int>? ReflectiveIntervalChanged;
    void ReflectiveSettings_Click(object sender,RoutedEventArgs e)
    {
        if(agent==null)return;
        var dialog=new ActiveReviewSettingsWindow(new(true,agent.ReflectiveInterval)){Owner=Window.GetWindow(this),Title="Интервал анализа Reflective Agent"};
        if(dialog.ShowDialog()==true){agent.ReflectiveInterval=dialog.Options.Interval;ReflectiveIntervalChanged?.Invoke(agent.ReflectiveInterval);}
    }
    public event Action<ActiveReviewOptions>? ActiveReviewOptionsChanged;
    void ActiveReviewSettings_Click(object sender,RoutedEventArgs e)
    {
        if(agent==null)return;
        var dialog=new ActiveReviewSettingsWindow(agent.ActiveReviewOptions){Owner=Window.GetWindow(this)};
        WindowPlacementSettings.AttachAuxiliary(dialog,"active-review-settings");
        if(dialog.ShowDialog()==true){agent.ActiveReviewOptions=dialog.Options;ActiveReviewOptionsChanged?.Invoke(dialog.Options);}
    }
    public event Action<AdaptiveMemoryOptions>? AdaptiveOptionsChanged;
    void AdaptiveSettings_Click(object sender,RoutedEventArgs e)
    {
        if(agent==null)return;
        var dialog=new AdaptiveMemorySettingsWindow(agent.AdaptiveOptions){Owner=Window.GetWindow(this)};
        WindowPlacementSettings.AttachAuxiliary(dialog,"adaptive-memory-settings");
        if(dialog.ShowDialog()==true){agent.AdaptiveOptions=dialog.Options;AdaptiveOptionsChanged?.Invoke(dialog.Options);}
    }
    void ReviewMemory_Click(object sender,RoutedEventArgs e)=>agent?.RequestMemoryReview();
    void Revisions_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new AdaptiveMemoryRevisionsWindow{Owner=Window.GetWindow(this)};
        WindowPlacementSettings.AttachAuxiliary(dialog,"adaptive-memory-revisions");
        dialog.Show();
    }
    public LaboratoryPanel(){InitializeComponent();ApplyLanguage();}
    void ContextMode_Changed(object sender,SelectionChangedEventArgs e)
    { if(agent!=null){agent.ContextMode=ContextModeBox.SelectedIndex==7?AgentContextMode.EvidenceBasedMemory:ContextModeBox.SelectedIndex==6?AgentContextMode.ReflectiveAgent:ContextModeBox.SelectedIndex==5?AgentContextMode.StructuredStateMemory:ContextModeBox.SelectedIndex==4?AgentContextMode.ProjectStateMemory:ContextModeBox.SelectedIndex==3?AgentContextMode.ActiveMemory:ContextModeBox.SelectedIndex==2?AgentContextMode.AdaptiveMemory:ContextModeBox.SelectedIndex==1?AgentContextMode.FullHistory:AgentContextMode.Compacted;ContextSelectionChanged?.Invoke(agent.ContextMode.ToString(),ContextInspector.Enabled);} }
    void ContextSettings_Click(object sender,RoutedEventArgs e)
    {
        if(agent==null)return;
        bool evidence=agent.ContextMode==AgentContextMode.EvidenceBasedMemory;
        bool modular=agent.ContextMode==AgentContextMode.ReflectiveAgent;
        var dialog=new ContextSettingsWindow(agent.ContextMode,modular?MemoryModules.ContextInspector:ContextInspector.Enabled){Owner=Window.GetWindow(this)};
        WindowPlacementSettings.AttachAuxiliary(dialog,"context-settings");
        if(dialog.ShowDialog()!=true)return;
        if(modular){MemoryModules.ContextInspector=dialog.InspectorEnabled;agent.MemoryModules=MemoryModules;MemoryModulesChanged?.Invoke(MemoryModules);}
        else ContextInspector.Enabled=evidence||dialog.InspectorEnabled;
        ContextSelectionChanged?.Invoke(agent.ContextMode.ToString(),ContextInspector.Enabled);
        var args=new RoutedEventArgs();
        switch(dialog.SelectedAction)
        {
            case "evidence":
                var evidenceDialog=new ActiveReviewSettingsWindow(new(true,agent.EvidenceAnalysisInterval),true){Owner=Window.GetWindow(this),Title="Evidence-Based Memory — интервал"};
                if(evidenceDialog.ShowDialog()==true){agent.EvidenceAnalysisInterval=evidenceDialog.Options.Interval;EvidenceIntervalChanged?.Invoke(agent.EvidenceAnalysisInterval);}
                break;
            case "adaptive":AdaptiveSettings_Click(this,args);break;
            case "review":ReviewMemory_Click(this,args);break;
            case "revisions":Revisions_Click(this,args);break;
            case "active":ActiveReviewSettings_Click(this,args);break;
            case "modules":MemoryModules_Click(this,args);break;
            case "folder":OpenContextFolder_Click(this,args);break;
            case "clear":ClearInspector_Click(this,args);break;
            case "limits":ExecutionOptions_Click(this,args);break;
            case "environment":RefreshEnvironment_Click(this,args);break;
        }
    }
    void OpenContextFolder_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ContextInspector.DirectoryPath);
            Process.Start(new ProcessStartInfo("explorer.exe"){UseShellExecute=true,ArgumentList={ContextInspector.DirectoryPath}});
        }
        catch(Exception error){BrainBoxDialog.Show(Window.GetWindow(this),"Контекст","Не удалось открыть папку",error.Message,BrainBoxDialogKind.Error);}
    }
    void ClearInspector_Click(object sender,RoutedEventArgs e)
    {
        if(!BrainBoxDialog.Confirm(Window.GetWindow(this),"Context Inspector","Очистить снимки?","Сохранённые запросы и ответы будут удалены.","Очистить","Отмена"))return;
        try{ContextInspector.Clear();}catch(Exception error){BrainBoxDialog.Show(Window.GetWindow(this),"Context Inspector","Не удалось очистить снимки",error.Message,BrainBoxDialogKind.Error);}
    }
    public void ApplyLanguage()
    {
        ContextModeLabel.Text=AppText.Pick("Контекст","Context");
        ContextSettingsButton.Content=AppText.Pick("Параметры","Settings");
        OpenContextFolderButton.Content=AppText.Pick("Папка","Folder");
        OpenContextFolderButton.ToolTip=AppText.Pick("Открыть папку Context Inspector","Open Context Inspector folder");
        DevelopmentTitle.Text=AppText.Pick("Разработка","Development");
        WorkspaceLabel.Text=AppText.Pick("Рабочая папка","Workspace folder");
        ChooseWorkspaceButton.Content=AppText.Pick("Обзор…","Browse…");
        StopTaskButton.Content=AppText.Pick("■  Остановить задачу","■  Stop task");
        RestrictWorkspaceCheckBox.Content=AppText.Pick("Ограничить рабочей папкой","Restrict to workspace");
        ToolsModeToggle.Content=AppText.Pick("Режим разработки","Dev mode");
        FullAccessToggle.Content=AppText.Pick("Полный доступ","Full access");
        OpenProjectFolderButton.Content=AppText.Pick("▣  Открыть папку","▣  Open folder");
        OpenProjectFolderButton.ToolTip=AppText.Pick("Открыть рабочую папку проекта разработки","Open development workspace folder");
        ClearHistoryButton.Content=AppText.Pick("⌫  Очистить список","⌫  Clear list");
        ClearHistoryButton.ToolTip=AppText.Pick("Скрыть ранее отображённые действия; сохранённый журнал не удаляется","Hide displayed entries; saved log is not deleted");
        CopyMenuButton.Content=AppText.Pick("⧉  Копировать  ▾","⧉  Copy  ▾");
        CopySelectedMenuItem.Header=AppText.Pick("Копировать выбранное действие","Copy selected action");
        CopyLatestMenuItem.Header=AppText.Pick("Копировать действия последнего запроса","Copy latest request actions");
        CopyLogMenuItem.Header=AppText.Pick("Копировать весь журнал","Copy entire log");
        CopyReportMenuItem.Header=AppText.Pick("Копировать полный отчёт","Copy full report");
        JournalTitleText.Text=AppText.Pick("Действия модели","Model actions");
        DetailsTitleText.Text=AppText.Pick("Содержание действия","Action details");
        if(JournalList.SelectedItem is LaboratoryOperation selected)OperationDetails.Text=FormatOperation(selected);
        else OperationDetails.Text=AppText.Pick("Выберите действие в журнале, чтобы увидеть команду, параметры, результат и изменения.","Select an action in the log to inspect its command, parameters, result, and changes.");
    }
    public void Initialize(LaboratoryAgent laboratoryAgent)
    {
        if(agent!=null)return;agent=laboratoryAgent;workspace=agent.Workspace;JournalList.ItemsSource=workspace.Operations;workspace.Changed+=WorkspaceChanged;observedOperationCount=workspace.Operations.Count;
        synchronizingModes=true;ToolsModeToggle.IsChecked=agent.Enabled;FullAccessToggle.IsChecked=agent.FullAccessEnabled;WorkspacePathBox.Text=workspace.RootPath;RestrictWorkspaceCheckBox.IsChecked=workspace.RestrictToWorkspace;synchronizingModes=false;Refresh(true);
    }
    public void ApplyStartupContext(string? mode,bool inspector)
    {
        ContextModeBox.SelectedIndex=(mode??"ReflectiveAgent") switch{"EvidenceBasedMemory"=>7,"ReflectiveAgent"=>6,"StructuredStateMemory"=>5,"ProjectStateMemory"=>4,"ActiveMemory"=>3,"AdaptiveMemory"=>2,"FullHistory"=>1,_=>0};
        ContextInspector.Enabled=inspector;
        if(agent!=null)agent.ContextMode=(AgentContextMode)ContextModeBox.SelectedIndex switch
        {AgentContextMode.EvidenceBasedMemory=>AgentContextMode.EvidenceBasedMemory,AgentContextMode.ReflectiveAgent=>AgentContextMode.ReflectiveAgent,AgentContextMode.StructuredStateMemory=>AgentContextMode.StructuredStateMemory,AgentContextMode.ProjectStateMemory=>AgentContextMode.ProjectStateMemory,AgentContextMode.ActiveMemory=>AgentContextMode.ActiveMemory,AgentContextMode.AdaptiveMemory=>AgentContextMode.AdaptiveMemory,AgentContextMode.FullHistory=>AgentContextMode.FullHistory,_=>AgentContextMode.Compacted};
        ContextInspector.Enabled=inspector;
    }
    public string CurrentContextMode=>agent?.ContextMode.ToString()??"unknown";
    public double JournalSplitRatio
    {
        get
        {
            double total=JournalRow.ActualHeight+DetailsRow.ActualHeight;
            return total>0?Math.Clamp(JournalRow.ActualHeight/total,0.2,0.8):0.57;
        }
        set
        {
            double ratio=double.IsFinite(value)?Math.Clamp(value,0.2,0.8):0.57;
            JournalRow.Height=new GridLength(ratio,GridUnitType.Star);
            DetailsRow.Height=new GridLength(1-ratio,GridUnitType.Star);
        }
    }
    public void SetToolsActive(bool active)
    {
        var brush=(Brush)new BrushConverter().ConvertFromString(active?"#C4C2CE":"#2E2D38")!;JournalBorder.BorderBrush=DetailsBorder.BorderBrush=brush;DevelopmentTitle.Foreground=(Brush)new BrushConverter().ConvertFromString(active?"#FFE27A":"#8C8C8C")!;
    }
    void ToolsModeToggle_Changed(object sender,RoutedEventArgs e){if(synchronizingModes)return;ToolsModeChanged?.Invoke(ToolsModeToggle.IsChecked==true);}
    void FullAccessToggle_Changed(object sender,RoutedEventArgs e){if(synchronizingModes)return;FullAccessChanged?.Invoke(FullAccessToggle.IsChecked==true);}
    void RestrictionChanged(object sender,RoutedEventArgs e){if(synchronizingModes)return;WorkspaceRestrictionChanged?.Invoke(RestrictWorkspaceCheckBox.IsChecked==true);}
    void StopTask_Click(object sender,RoutedEventArgs e)=>StopTaskRequested?.Invoke();
    void ChooseWorkspace_Click(object sender,RoutedEventArgs e)
    {
        using var dialog=new System.Windows.Forms.FolderBrowserDialog{Description=AppText.Pick("Выберите папку разработки","Choose development workspace")};
        if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK){WorkspacePathBox.Text=dialog.SelectedPath;WorkspacePathChanged?.Invoke(dialog.SelectedPath);}
    }
    void WorkspaceChanged(object? sender,EventArgs e)=>Dispatcher.Invoke(()=>{var count=workspace?.Operations.Count??0;var appended=count>observedOperationCount;observedOperationCount=count;Refresh(appended);});
    void UpdateHistoryWarning(){var warning=workspace?.HistoryWarning;HistoryWarningText.Text=warning??string.Empty;HistoryWarningBorder.Visibility=string.IsNullOrWhiteSpace(warning)?Visibility.Collapsed:Visibility.Visible;}
    void CopyMenu_Click(object sender,RoutedEventArgs e){if(CopyMenuButton.ContextMenu is not { } menu)return;menu.PlacementTarget=CopyMenuButton;menu.IsOpen=true;}
    void OpenProjectFolder_Click(object sender,RoutedEventArgs e)
    {
        if(workspace==null)return;
        try{Process.Start(new ProcessStartInfo("explorer.exe",$"\"{workspace.RootPath}\""){UseShellExecute=true});}
        catch(Exception error){LaboratoryDiagnostics.Log($"laboratory project folder open failed: {error}");}
    }
    void ClearDisplayedHistory_Click(object sender,RoutedEventArgs e)
    {
        if(workspace==null)return;
        workspace.ClearDisplayedOperations();
        JournalList.SelectedItem=null;
        OperationDetails.Text=AppText.Pick("Список очищен только в текущем окне. Сохранённая история и файлы проекта не удалены.","List cleared in this window only. Saved history and project files are kept.");
    }
    void Refresh(bool followLatest=false)
    {
        if(workspace==null)return;UpdateHistoryWarning();JournalList.Items.Refresh();if(followLatest&&workspace.Operations.Count>0){var latest=workspace.Operations[^1];JournalList.SelectedItem=latest;JournalList.ScrollIntoView(latest);}
    }
    void JournalList_SelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(JournalList.SelectedItem is not LaboratoryOperation operation)return;OperationDetails.Text=FormatOperation(operation);
    }
    static string FormatOperation(LaboratoryOperation operation)
    {
        var actor=(operation.Actor=="Модель"||operation.Actor=="Model")?AppText.DefaultModelLabel:operation.Actor;
        var text=new StringBuilder()
            .AppendLine($"#{operation.Sequence} | {operation.Time:dd.MM.yyyy HH:mm:ss}")
            .AppendLine($"Diagnostic stage: {operation.DiagnosticStage??"tool operation"}; agent step: {operation.AgentStep}; turn: {(operation.TurnId==Guid.Empty?"n/a":operation.TurnId)}")
            .AppendLine($"{AppText.Pick("Исполнитель","Actor")}: {actor}")
            .AppendLine($"{AppText.Pick("Модель","Model")}: {operation.ModelName}")
            .AppendLine($"{AppText.Pick("Статус","Status")}: {operation.Status}")
            .AppendLine($"{AppText.Pick("Итог","Outcome")}: {operation.Outcome??"—"}; {AppText.Pick("изменение состояния","state change")}: {(operation.StateChanged is null?AppText.Pick("не установлено","unknown"):operation.StateChanged.Value?AppText.Pick("да","yes"):AppText.Pick("нет","no"))}")
            .AppendLine($"{AppText.Pick("Инструмент","Tool")}: {operation.Tool}")
            .AppendLine($"{AppText.Pick("Цель","Target")}: {operation.Target}")
            .AppendLine($"CorrelationId: {operation.CorrelationId}")
            .AppendLine().AppendLine(AppText.Pick("Параметры:","Parameters:")).AppendLine(operation.Parameters)
            .AppendLine().AppendLine(AppText.Pick("Результат:","Result:")).AppendLine(operation.Result);
        if(operation.ExitCode is not null)text.AppendLine().AppendLine($"Exit code: {operation.ExitCode}");
        if(operation.ToolCallIndex is not null)text.AppendLine($"Tool call: {operation.ToolCallIndex}; id: {operation.ToolCallId??"n/a"}; calls in response: {operation.ToolCallCount?.ToString()??"n/a"}");
        if(operation.FinishReason is not null)text.AppendLine($"Finish reason: {operation.FinishReason}");
        if(operation.MaxTokens is not null)text.AppendLine($"Generation max tokens: {operation.MaxTokens}; prompt tokens: {operation.PromptTokens?.ToString()??"unavailable"}; completion tokens: {operation.CompletionTokens?.ToString()??"unavailable"}");
        if(operation.DurationMilliseconds is not null)text.AppendLine($"Duration: {operation.DurationMilliseconds} ms ({operation.MetricAvailability??"measured"})");
        if(operation.ExecutionDurationMilliseconds is not null)text.AppendLine($"Child process duration: {operation.ExecutionDurationMilliseconds} ms");
        if(operation.ValidationStatus is not null)text.AppendLine($"Validation: {operation.ValidationStatus}");
        if(operation.PermissionStatus is not null)text.AppendLine($"Permission: {operation.PermissionStatus}");
        if(operation.FailurePhase is not null)text.AppendLine($"Failure phase: {operation.FailurePhase}");
        if(operation.ErrorKind is not null)text.AppendLine($"Error kind: {operation.ErrorKind}");
        if(operation.ResolvedPath is not null)text.AppendLine($"{AppText.Pick("Разрешённый путь","Resolved path")}: {operation.ResolvedPath}");
        if(operation.WorkingDirectory is not null)text.AppendLine($"Working directory: {operation.WorkingDirectory}");
        if(operation.StandardOutputReference is not null)text.AppendLine($"STDOUT file: {operation.StandardOutputReference}");
        if(operation.StandardErrorReference is not null)text.AppendLine($"STDERR file: {operation.StandardErrorReference}");
        if(operation.DiagnosticDetail is not null)text.AppendLine().AppendLine("Diagnostic detail:").AppendLine(operation.DiagnosticDetail);
        if(operation.ResultSentToModel is not null)text.AppendLine().AppendLine($"Result sent to model{(operation.ResultTruncatedBeforeModel==true?" (truncated)":"")}:").AppendLine(operation.ResultSentToModel);
        if(operation.Before!=null)text.AppendLine().AppendLine(AppText.Pick("До:","Before:")).AppendLine(operation.Before);
        if(operation.After!=null)text.AppendLine().AppendLine(AppText.Pick("После:","After:")).AppendLine(operation.After);
        return text.ToString();
    }
    void CopySelectedOperation_Click(object sender,RoutedEventArgs e){if(JournalList.SelectedItem is LaboratoryOperation operation)Copy(FormatOperation(operation));}
    void CopyLatestRequest_Click(object sender,RoutedEventArgs e){if(workspace!=null)Copy(string.Join(Environment.NewLine+Environment.NewLine,workspace.LatestRequestOperations().Select(FormatOperation)));}
    void CopyLog_Click(object sender,RoutedEventArgs e){if(workspace!=null)Copy(string.Join(Environment.NewLine,workspace.Operations.Select(FormatOperation)));}
    void CopyReport_Click(object sender,RoutedEventArgs e)
    {
        if(workspace==null)return;var report=$"# {AppText.Pick("BrainBox — отчёт разработки","BrainBox — development report")}\n\n{AppText.Pick("Проект","Project")}: {workspace.ProjectName}\n{AppText.Pick("Модель","Model")}: {ModelTitle}\n{AppText.Pick("Операций","Operations")}: {workspace.Operations.Count}\n\n## {AppText.Pick("Журнал действий","Action log")}\n\n{string.Join("\n\n---\n\n",workspace.Operations.Select(FormatOperation))}";Copy(report);
    }
    static void Copy(string text){if(!string.IsNullOrWhiteSpace(text))System.Windows.Clipboard.SetText(text);}
}
