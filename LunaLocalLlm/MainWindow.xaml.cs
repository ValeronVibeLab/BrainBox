using Icon = System.Drawing.Icon;
using System.IO;
using System.Net.Http;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Forms = System.Windows.Forms;
using Brush = System.Windows.Media.Brush;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace LunaLocalLlm;

public partial class MainWindow : Window
{
    readonly HybridModelEngine server = new(); readonly Forms.NotifyIcon tray; readonly AudioDeviceSettings audioSettings=AudioDeviceSettings.Load(); readonly WindowPlacementSettings windowPlacement=WindowPlacementSettings.Load();WindowState lastNonMinimizedState=WindowState.Normal; readonly ChatStore chatStore=ChatStorage.Load(); readonly ModelProfileStore modelProfiles=ModelProfileStore.Load(); readonly AppPreferences appPreferences=AppPreferences.Load(); readonly Dictionary<string,ContextPlan> contextPlans=new(StringComparer.OrdinalIgnoreCase); readonly AudioCueService audioCues=new(); readonly LaboratoryWorkspace laboratoryWorkspace=new(); readonly LaboratoryAgent laboratory; ChatSession currentChat=null!; bool loadingChats; bool suppressPreferenceSave=true;
    CancellationTokenSource? gen; string? generationCancellationReason; Emoji.Wpf.RichTextBox? modelText; bool closing; readonly TtsService tts=new(); readonly WhisperService whisper=new(); string? recordingFile; bool recording; CancellationTokenSource? conversationCancel; TaskCompletionSource? generationDone; bool conversation; bool stopCurrentConversationResponse; string? selectedModelPath; string? loadedModelPath; LaboratorySupplementQueue? laboratorySupplements; ChatSession? laboratoryChat;
    public MainWindow(){AppText.Language=appPreferences.Language;InitializeComponent();ApplyEditionUi();ThinkingCheck.Visibility=Visibility.Collapsed;if(!string.IsNullOrWhiteSpace(appPreferences.DevelopmentWorkspacePath))laboratoryWorkspace.SetRootPath(appPreferences.DevelopmentWorkspacePath);laboratoryWorkspace.RestrictToWorkspace=appPreferences.LaboratoryRestrictToWorkspace;laboratory=new LaboratoryAgent(server,laboratoryWorkspace){ExecutionOptions=appPreferences.AgentExecution??new(),Enabled=appPreferences.LaboratoryToolsEnabled,FullAccessEnabled=appPreferences.LaboratoryFullAccessEnabled,ExecutionApprovalAsync=ConfirmLaboratoryExecutionAsync};LlamaServer.PreparationTimeoutSeconds=laboratory.ExecutionOptions.PreparationTimeoutSeconds;
        laboratory.Modules=appPreferences.AgentModules??new();
        EmbeddedLaboratory.ModulesChanged+=modules=>{laboratory.Modules=modules;appPreferences.AgentModules=modules;SavePreferences();};
        EmbeddedLaboratory.ExecutionOptionsChanged+=options=>{laboratory.ExecutionOptions=options;appPreferences.AgentExecution=options;LlamaServer.PreparationTimeoutSeconds=options.PreparationTimeoutSeconds;SavePreferences();};
        laboratory.IntermediateText+=(iteration,text)=>Dispatcher.Invoke(()=>{
            if(laboratoryChat==null)return;
            laboratoryChat.Messages.Add(new ChatMessage("activity",text){AgentIteration=iteration});
            SaveChats();
            AddMessage($"Модель · итерация {iteration}",ResponseTextNormalizer.ForDisplay(text,appPreferences.ResponseProcessing),"#B58BDD",false);
        });EmbeddedLaboratory.ContextSelectionChanged+=(mode,inspector)=>{appPreferences.StartupContextInspector=inspector;if(!suppressPreferenceSave)SavePreferences();};EmbeddedLaboratory.StopTaskRequested+=()=>Stop_Click(this,new RoutedEventArgs());EmbeddedLaboratory.ToolsModeChanged+=LaboratoryToolsModeChanged;EmbeddedLaboratory.FullAccessChanged+=LaboratoryFullAccessChanged;EmbeddedLaboratory.WorkspacePathChanged+=path=>{try{laboratoryWorkspace.SetRootPath(path);appPreferences.DevelopmentWorkspacePath=path;SavePreferences();}catch(Exception error){LaboratoryDiagnostics.Log($"workspace change failed: {error}");}};EmbeddedLaboratory.WorkspaceRestrictionChanged+=restricted=>{laboratoryWorkspace.RestrictToWorkspace=restricted;appPreferences.LaboratoryRestrictToWorkspace=restricted;SavePreferences();};EmbeddedLaboratory.Initialize(laboratory);
        EmbeddedLaboratory.ApplyStartupContext(null,appPreferences.StartupContextInspector);
        RestorePreferences();SetLoadedModel(null);ApplyLanguage();tts.CleanResponseText=appPreferences.ResponseProcessing.CleanTextForSpeech;WindowPlacementSettings.AttachChromeMaximizeHook(this);windowPlacement.Apply(this);lastNonMinimizedState=windowPlacement.Maximized?WindowState.Maximized:WindowState.Normal;InitializeChats();whisper.CaptureDeviceId=audioSettings.CaptureDeviceId;tts.OutputDeviceId=audioSettings.RenderDeviceId;audioCues.OutputDeviceId=audioSettings.RenderDeviceId;SetVoiceStatus(AppText.StatusNoModel);SetEngineStatus(AppText.EngineNotLoaded);Loaded+=(_,_)=>RestoreInternalLayout();Loaded+=MainWindow_Loaded;SourceInitialized+=(_,_)=>SetDarkTitleBar();StateChanged+=Window_StateChanged;tray=new Forms.NotifyIcon{Icon=new Icon(Path.Combine(AppContext.BaseDirectory,"Assets","BrainBoxIcon.ico")),Text=CoreEdition.IsEnabled?"BrainBox Core":"BrainBox",Visible=true};tray.DoubleClick+=(_,_)=>RestoreFromTray();server.StatusChanged+=(_,s)=>Dispatcher.Invoke(()=>SetEngineStatus(s));tts.PlaybackStateChanged+=(_,active)=>Dispatcher.Invoke(()=>{UpdateSpeechSettingsAvailability();if(active){StopButton.IsEnabled=true;SetVoiceStatus(AppText.StatusSpeaking);}else if(gen!=null){StopButton.IsEnabled=true;SetVoiceStatus(AppText.StatusGenerating);}else{StopButton.IsEnabled=false;if(!conversation)SetVoiceStatus(IdleStatus());}});tts.SpeechFailed+=(_,error)=>Dispatcher.BeginInvoke(()=>{VoiceCheck.IsChecked=false;SetVoiceStatus(AppText.Pick("Ошибка озвучки","Voice error"));AudioDiagnostics.Log($"Lira playback unavailable: {error}");});}
    TextBlock? apiTokenSummary;
    void ApplyEditionUi(){if(CoreEdition.IsEnabled)Title="BrainBox Core";}
    void LanguageToggle_Click(object sender,RoutedEventArgs e)
    {
        appPreferences.Language=AppText.IsEnglish?"ru":"en";
        AppText.Language=appPreferences.Language;
        SavePreferences();
        ApplyLanguage();
    }
    void ApplyLanguage()
    {
        LanguageToggleButton.Content=AppText.IsEnglish?"EN":"RU";
        LanguageToggleButton.ToolTip=AppText.IsEnglish?"Переключить на русский":"Switch to English";
        BrowseModelButton.Content=AppText.Pick("Выбрать модель","Select model");
        ModelSettingsButton.Content=AppText.Pick("Настройки модели","Model settings");
        ResponseProcessingButton.Content=AppText.Pick("Обработка ответов","Response processing");
        SpeechSettingsButton.Content=AppText.Pick("Озвучка","Voice settings");
        InstructionsButton.Content=AppText.Pick("Инструкции","Instructions");
        NewChatButton.Content=AppText.Pick("Новый чат","New chat");
        RenameChatButton.Content=AppText.Pick("Переименовать","Rename");
        DeleteChatButton.Content=AppText.Pick("Удалить","Delete");
        ConfigureChatInstructionMenu();
        var sidebarVisible=ChatSidebar.Visibility==Visibility.Visible;
        ChatSidebarToggle.ToolTip=sidebarVisible?AppText.Pick("Скрыть список чатов","Hide chat list"):AppText.Pick("Показать список чатов","Show chat list");
        HistoryCheck.Content=AppText.Pick("История","History");
        VoiceCheck.Content=AppText.Pick("Голос","Voice");
        ThinkingCheck.Content=AppText.Pick("Размышление","Thinking");
        ThinkingCheck.ToolTip=server.SupportsThinking?AppText.Pick("Включить внутреннее рассуждение модели","Enable model internal reasoning"):AppText.Pick("Шаблон модели не поддерживает enable_thinking","Model template does not support enable_thinking");
        SetConversationButton(conversation);
        StopButton.Content=AppText.Pick("■  Остановить ответ","■  Stop");
        CopyChatButton.Content=AppText.Pick("⧉  Копировать чат","⧉  Copy chat");
        CopyChatButton.ToolTip=AppText.Pick("Копировать весь чат","Copy entire chat");
        SendButton.Content=(gen!=null&&laboratorySupplements!=null)?AppText.Pick("Дополнить задание","Add note"):AppText.Pick("Отправить","Send");
        if(LoadButton.IsEnabled)SetModelPowerState(loadedModelPath!=null,true);
        var sourceId=(ModelSourceBox.SelectedItem as ModelSourceOption)?.Id??ModelSourceKind.Normalize(appPreferences.ModelSource);
        ModelSourceBox.ItemsSource=new[]{new ModelSourceOption(ModelSourceKind.LocalGguf,AppText.Pick("Локальная GGUF","Local GGUF")),new ModelSourceOption(ModelSourceKind.OpenAiApi,"OpenAI API")};
        ModelSourceBox.SelectedItem=((IEnumerable<ModelSourceOption>)ModelSourceBox.ItemsSource).First(item=>item.Id==sourceId);
        UpdateModelSourceUi();
        ConfigureOpenAiButton();
        var modelName=loadedModelPath!=null?(IsOpenAiSource()?SelectedOpenAiModel():ModelIdentity.FromPath(loadedModelPath).Name):AppText.DefaultModelLabel;
        laboratory.CurrentModelName=modelName;
        EmbeddedLaboratory.ModelTitle=loadedModelPath!=null?modelName:AppText.NotLoaded;
        EmbeddedLaboratory.ApplyLanguage();
        if(currentChat!=null&&gen==null)RenderCurrentChat();
        if(gen==null&&!conversation&&!tts.IsPlaybackActive)SetVoiceStatus(IdleStatus());
        else SetVoiceStatus(AppText.TranslateStatus(VoiceStatus.Text));
        if(loadedModelPath==null)SetEngineStatus(AppText.EngineNotLoaded);
        UpdateModelBarLayout();
        UpdateComposerControlsLayout();
    }
    async Task<bool> ConfirmLaboratoryExecutionAsync(LaboratoryExecutionRequest request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var mode=request.Visible?AppText.Pick("Видимый запуск, потоки не перехватываются.","Visible launch, streams are not captured."):AppText.Pick("Скрытый запуск.","Hidden launch.");
        return await Dispatcher.InvokeAsync(()=>BrainBoxDialog.Confirm(this,AppText.Pick("Подтверждение запуска","Execution confirmation"),AppText.Pick("Модель запрашивает запуск программы","The model requests to run a program"),AppText.Pick($"Команда:\n{request.DisplayCommand}\n\nРабочий каталог:\n{request.WorkingDirectory}\n\n{mode}\nОграничение времени скрытого запуска: {request.TimeoutSeconds} с\n\nЗапущенный код работает с обычными правами пользователя Windows и не изолирован полноценной песочницей.",$"Command:\n{request.DisplayCommand}\n\nWorking directory:\n{request.WorkingDirectory}\n\n{mode}\nHidden launch timeout: {request.TimeoutSeconds} s\n\nExecuted code runs with standard Windows user permissions and is not fully sandboxed."),AppText.Pick("Запустить","Run"),AppText.Pick("Отмена","Cancel"),BrainBoxDialogKind.Warning));
    }
    void RestorePreferences(){ConfigureComposerLayout();ConfigureChatInstructionMenu();ConfigureModelSources();InstructionsButton.Content=AppText.Pick("Инструкции","Instructions");laboratory.StatusChanged+=(_,status)=>Dispatcher.Invoke(()=>SetVoiceStatus(status));HistoryCheck.IsChecked=appPreferences.HistoryEnabled;VoiceCheck.IsChecked=appPreferences.VoiceEnabled;if(!string.IsNullOrWhiteSpace(appPreferences.LastModelPath)&&File.Exists(appPreferences.LastModelPath)){selectedModelPath=appPreferences.LastModelPath;ModelSettingsButton.IsEnabled=true;}SpeakButton.IsEnabled=false;suppressPreferenceSave=false;}
    void ConfigureModelSources(){ModelSourceBox.ItemsSource=new[]{new ModelSourceOption(ModelSourceKind.LocalGguf,AppText.Pick("Локальная GGUF","Local GGUF")),new ModelSourceOption(ModelSourceKind.OpenAiApi,"OpenAI API")};ModelSourceBox.SelectedItem=((IEnumerable<ModelSourceOption>)ModelSourceBox.ItemsSource).First(x=>x.Id==ModelSourceKind.Normalize(appPreferences.ModelSource));if(!string.IsNullOrWhiteSpace(appPreferences.OpenAiModelId)){OpenAiModelBox.Items.Add(appPreferences.OpenAiModelId);OpenAiModelBox.SelectedItem=appPreferences.OpenAiModelId;}ConfigureApiTokenSummary();UpdateModelSourceUi();ConfigureOpenAiButton();}
    void ConfigureApiTokenSummary(){if(apiTokenSummary==null){apiTokenSummary=new TextBlock{Foreground=(Brush)new BrushConverter().ConvertFromString("#8E9DA4")!,FontSize=10,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0),Visibility=Visibility.Collapsed};ComposerLeftPanel.Children.Insert(Math.Min(3,ComposerLeftPanel.Children.Count),apiTokenSummary);}UpdateApiTokenSummary();}
    void UpdateApiTokenSummary(){if(apiTokenSummary==null)return;if(!IsOpenAiSource()||currentChat==null){apiTokenSummary.Visibility=Visibility.Collapsed;return;}var entries=currentChat.Measurements.Where(x=>x.ModelKey.StartsWith("openai:",StringComparison.OrdinalIgnoreCase)).ToArray();if(entries.Length==0){apiTokenSummary.Visibility=Visibility.Visible;apiTokenSummary.Text=AppText.Pick("API: токенов пока нет","API: no tokens yet");return;}var input=entries.Where(x=>x.InputTokens.HasValue).Sum(x=>x.InputTokens!.Value);var output=entries.Where(x=>x.OutputTokens.HasValue).Sum(x=>x.OutputTokens!.Value);apiTokenSummary.Visibility=Visibility.Visible;apiTokenSummary.Text=AppText.Pick($"API · вход {input:N0} · выход {output:N0}",$"API · input {input:N0} · output {output:N0}");}
    string? ApiMessageTokenSummary(Guid messageId){if(!IsOpenAiSource())return null;var entry=currentChat.Measurements.LastOrDefault(x=>x.MessageId==messageId&&x.ModelKey.StartsWith("openai:",StringComparison.OrdinalIgnoreCase));return entry==null?null:AppText.Pick($"API · вход {entry.InputTokens?.ToString("N0")??"—"} · выход {entry.OutputTokens?.ToString("N0")??"—"} токенов",$"API · input {entry.InputTokens?.ToString("N0")??"—"} · output {entry.OutputTokens?.ToString("N0")??"—"} tokens");}
    void SetComboTextLight(){var light=(Brush)new BrushConverter().ConvertFromString("#E2E2E2")!;ModelSourceBox.Foreground=light;OpenAiModelBox.Foreground=light;TextElement.SetForeground(ModelSourceBox,light);TextElement.SetForeground(OpenAiModelBox,light);}
    bool IsOpenAiSource()=>appPreferences.ModelSource==ModelSourceKind.OpenAiApi;
    void ModelSource_SelectionChanged(object sender,SelectionChangedEventArgs e){if(ModelSourceBox.SelectedItem is not ModelSourceOption source)return;if(loadedModelPath!=null&&source.Id!=ModelSourceKind.LocalGguf){ModelSourceBox.SelectedItem=((IEnumerable<ModelSourceOption>)ModelSourceBox.ItemsSource).First(x=>x.Id==ModelSourceKind.LocalGguf);return;}appPreferences.ModelSource=source.Id;if(!suppressPreferenceSave)SavePreferences();UpdateModelSourceUi();ConfigureOpenAiButton();}
    void OpenAiModel_SelectionChanged(object sender,SelectionChangedEventArgs e)=>SaveOpenAiModelId();
    string SelectedOpenAiModel()=>OpenAiModelBox.SelectedItem as string??string.Empty;
    void SaveOpenAiModelId(){if(!IsOpenAiSource())return;appPreferences.OpenAiModelId=SelectedOpenAiModel();if(!suppressPreferenceSave)SavePreferences();UpdateModelSourceUi();ConfigureOpenAiButton();}
    void ConfigureOpenAiButton(){if(!IsOpenAiSource())return;var connected=loadedModelPath!=null;LoadButton.Content=connected?AppText.Pick("Отключить API","Disconnect API"):AppText.Pick("Подключить API","Connect API");LoadButton.Style=(Style)FindResource("ApiModelButtonStyle");LoadButton.Background=(Brush)new BrushConverter().ConvertFromString(connected?"#283842":"#E6E6E6")!;LoadButton.Foreground=(Brush)new BrushConverter().ConvertFromString(connected?"#A9D4E5":"#202020")!;LoadButton.Width=132;LoadButton.MinWidth=132;LoadButton.Height=32;LoadButton.IsEnabled=connected||!string.IsNullOrWhiteSpace(SelectedOpenAiModel());}
    async void RefreshOpenAiModels_Click(object sender,RoutedEventArgs e){try{RefreshOpenAiModelsButton.IsEnabled=false;OpenAiModeHint.Text=AppText.Pick("Получаю список моделей, доступных вашему ключу…","Fetching models available to your key…");using var token=new CancellationTokenSource(TimeSpan.FromSeconds(30));var models=await server.ListOpenAiModelsAsync(token.Token);var current=SelectedOpenAiModel();OpenAiModelBox.Items.Clear();foreach(var model in models)OpenAiModelBox.Items.Add(model);var selected=models.Contains(current,StringComparer.OrdinalIgnoreCase)?current:models.FirstOrDefault();OpenAiModelBox.SelectedItem=selected;if(models.Count==0)throw new InvalidOperationException(AppText.Pick("API не вернул доступных GPT-моделей для этого ключа.","The API returned no available GPT models for this key."));SaveOpenAiModelId();OpenAiModeHint.Text=AppText.Pick($"Доступно моделей: {models.Count}. Выберите нужную и подключите её.",$"Available models: {models.Count}. Select one and connect it.");}catch(Exception x){OpenAiModeHint.Text=AppText.Pick("Не удалось получить список моделей.","Could not fetch the model list.");BrainBoxDialog.Show(this,"OpenAI API",AppText.Pick("Не удалось обновить модели","Could not refresh models"),x.Message,BrainBoxDialogKind.Error);}finally{RefreshOpenAiModelsButton.IsEnabled=true;}}
    void UpdateModelSourceUi(){var cloud=IsOpenAiSource();UpdateContextStatus();ModelSourceLabel.Text=AppText.Pick("Источник","Source");OpenAiModelBox.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;RefreshOpenAiModelsButton.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;OpenAiModeHint.Visibility=cloud?Visibility.Visible:Visibility.Collapsed;OpenAiModeHint.Text=AppText.Pick("OpenAI API: нажмите «Обновить модели» после настройки OPENAI_API_KEY.","OpenAI API: click Refresh models after configuring OPENAI_API_KEY.");BrowseModelButton.Visibility=cloud?Visibility.Collapsed:Visibility.Visible;ModelSettingsButton.Visibility=cloud?Visibility.Collapsed:Visibility.Visible;if(!cloud){UpdateModelSelectionPanel();SetModelPowerState(loadedModelPath!=null,loadedModelPath!=null||!string.IsNullOrWhiteSpace(selectedModelPath));return;}var model=SelectedOpenAiModel();ModelPathBox.Text=string.IsNullOrWhiteSpace(model)?AppText.Pick("Модель OpenAI не выбрана","No OpenAI model selected"):"OpenAI · "+model;ModelPathBox.Foreground=(Brush)new BrushConverter().ConvertFromString("#7AB6D2")!;ModelSelectionPanel.Background=(Brush)new BrushConverter().ConvertFromString("#1D1D25")!;ModelSelectionPanel.BorderBrush=(Brush)new BrushConverter().ConvertFromString("#46616F")!;ModelSelectionPanel.BorderThickness=new Thickness(2);ModelSelectionPanel.ToolTip=AppText.Pick("Список обновляется через OpenAI API и зависит от прав ключа.","The list is refreshed through the OpenAI API and depends on key permissions.");ConfigureOpenAiButton();}
    void ConfigureChatInstructionMenu(){var menu=new System.Windows.Controls.ContextMenu();var edit=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Инструкции чата…","Chat instructions…")};edit.Click+=ChatInstructions_Click;menu.Items.Add(edit);ChatList.ContextMenu=menu;}
    void ConfigureComposerLayout(){PromptBox.MinHeight=64;PromptBox.MaxHeight=160;SendButton.Height=64;SendButton.MinWidth=92;SendButton.VerticalAlignment=VerticalAlignment.Bottom;}
    void ModelBarGrid_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(ContextStatusBadge==null)return;
        bool narrow=e.NewSize.Width<620;
        Grid.SetRow(ContextStatusBadge,narrow?1:0);
        Grid.SetColumn(ContextStatusBadge,narrow?0:1);
        Grid.SetColumnSpan(ContextStatusBadge,narrow?2:1);
        ContextStatusBadge.HorizontalAlignment=narrow?HorizontalAlignment.Left:HorizontalAlignment.Right;
        ContextStatusBadge.Margin=narrow?new Thickness(0,0,0,3):new Thickness(8,0,0,0);
    }
    void UpdateModelBarLayout()
    {
        if(ModelBarGrid.ActualWidth<=0)return;
        var infinite=new System.Windows.Size(double.PositiveInfinity,double.PositiveInfinity);
        BrowseModelButton.Measure(infinite);
        LoadButton.Measure(infinite);
        ModelUtilityPanel.Measure(infinite);
        var needed=BrowseModelButton.DesiredSize.Width+LoadButton.DesiredSize.Width+ModelUtilityPanel.DesiredSize.Width+140;
        var wrap=ModelBarGrid.ActualWidth<needed;
        Grid.SetRow(ModelUtilityPanel,wrap?1:0);
        Grid.SetColumn(ModelUtilityPanel,wrap?0:3);
        Grid.SetColumnSpan(ModelUtilityPanel,wrap?4:1);
        ModelUtilityPanel.HorizontalAlignment=wrap?HorizontalAlignment.Left:HorizontalAlignment.Right;
        ModelUtilityPanel.Margin=wrap?new Thickness(0,6,0,0):new Thickness(0);
    }
    void ComposerControlsGrid_SizeChanged(object sender,SizeChangedEventArgs e)=>UpdateComposerControlsLayout();
    void UpdateComposerControlsLayout()
    {
        if(ComposerControlsGrid.ActualWidth<=0)return;
        var infinite=new System.Windows.Size(double.PositiveInfinity,double.PositiveInfinity);
        ComposerLeftPanel.Measure(infinite);
        ComposerRightPanel.Measure(infinite);
        var needed=ComposerLeftPanel.DesiredSize.Width+ComposerRightPanel.DesiredSize.Width+12;
        var wrap=ComposerControlsGrid.ActualWidth<needed;
        Grid.SetRow(ComposerRightPanel,wrap?1:0);
        Grid.SetColumn(ComposerRightPanel,wrap?0:1);
        Grid.SetColumnSpan(ComposerRightPanel,wrap?2:1);
        ComposerRightPanel.Margin=wrap?new Thickness(0,6,0,0):new Thickness(0);
    }
    void RestoreInternalLayout()
    {
        double ratio=double.IsFinite(windowPlacement.MainSplitRatio)?Math.Clamp(windowPlacement.MainSplitRatio,0.3,0.7):0.55;
        ChatContentColumn.Width=new GridLength(ratio,GridUnitType.Star);
        LaboratoryContentColumn.Width=new GridLength(1-ratio,GridUnitType.Star);
        EmbeddedLaboratory.JournalSplitRatio=windowPlacement.JournalSplitRatio;
        ChatSidebar.Width=Math.Clamp(windowPlacement.SidebarWidth,140,300);
        ChatSidebar.Visibility=windowPlacement.SidebarVisible?Visibility.Visible:Visibility.Collapsed;
        ChatSidebarToggle.Content=windowPlacement.SidebarVisible?"‹":"›";
        ChatSidebarToggle.ToolTip=windowPlacement.SidebarVisible?AppText.Pick("Скрыть список чатов","Hide chat list"):AppText.Pick("Показать список чатов","Show chat list");
    }
    void CaptureInternalLayout()
    {
        double total=ChatContentColumn.ActualWidth+LaboratoryContentColumn.ActualWidth;
        if(total>0)windowPlacement.MainSplitRatio=Math.Clamp(ChatContentColumn.ActualWidth/total,0.3,0.7);
        windowPlacement.JournalSplitRatio=EmbeddedLaboratory.JournalSplitRatio;
        windowPlacement.SidebarVisible=ChatSidebar.Visibility==Visibility.Visible;
        if(ChatSidebar.ActualWidth>0)windowPlacement.SidebarWidth=ChatSidebar.ActualWidth;
    }
    void ChatRowGrid_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        ChatSidebar.Width=Math.Clamp(windowPlacement.SidebarWidth,140,Math.Max(140,ChatRowGrid.ActualWidth-180));
    }
    void ConversationBox_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        var maxWidth=GetMessageCardMaxWidth();
        foreach(var block in ConversationBox.Document.Blocks)
            if(block is BlockUIContainer container&&container.Child is Border card)
                card.MaxWidth=maxWidth;
    }
    double GetMessageCardMaxWidth()
    {
        var available=ConversationBox.ViewportWidth>0?ConversationBox.ViewportWidth:ConversationBox.ActualWidth;
        return available<=0?680:Math.Max(220,Math.Min(680,available-24));
    }
    void SavePreferences(){try{appPreferences.Save();}catch(Exception ex){AudioDiagnostics.Log($"app preferences save failed: {ex.Message}");}}
    void SetThinkingPreference(bool enabled){var previous=suppressPreferenceSave;suppressPreferenceSave=true;ThinkingCheck.IsChecked=enabled;suppressPreferenceSave=previous;}
    void ModePreference_Changed(object sender,RoutedEventArgs e){if(suppressPreferenceSave)return;appPreferences.HistoryEnabled=HistoryCheck.IsChecked==true;appPreferences.VoiceEnabled=VoiceCheck.IsChecked==true;SavePreferences();if(ReferenceEquals(sender,ThinkingCheck)&&loadedModelPath!=null){try{var profile=modelProfiles.Get(loadedModelPath);profile.ThinkingEnabled=ThinkingCheck.IsChecked==true;modelProfiles.Set(loadedModelPath,profile);}catch(Exception ex){AudioDiagnostics.Log($"model thinking preference save failed: {ex.Message}");}}}
    async void MainWindow_Loaded(object sender,RoutedEventArgs e)
    {
        Loaded-=MainWindow_Loaded;
        if(BrainBoxData.IsPortable)
        {
            var startupProfile=string.IsNullOrWhiteSpace(selectedModelPath)?null:modelProfiles.Get(selectedModelPath);
            var verification=new{portableRoot=BrainBoxData.LocalRoot,selectedModel=selectedModelPath,modelExists=File.Exists(selectedModelPath),
                contextMode=EmbeddedLaboratory.CurrentContextMode,inspector=ContextInspector.Enabled,
                workspace=laboratoryWorkspace.RootPath,
                tools=laboratory.Enabled,fullAccess=laboratory.FullAccessEnabled,restricted=laboratoryWorkspace.RestrictToWorkspace,profile=startupProfile};
            var dir=Path.Combine(BrainBoxData.LocalRoot,"LunaLocalLlm");Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"startup-verification.json"),System.Text.Json.JsonSerializer.Serialize(verification,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            return;
        }
if(!MicrosoftRuntimeRequirement.IsCompatibleInstalledRuntime())BrainBoxDialog.Show(this,AppText.Pick("Зависимость голосового модуля","Voice component dependency"),AppText.Pick("Не найден Microsoft Visual C++ Runtime x64 версии 14.40 или новее","Microsoft Visual C++ Runtime x64 14.40 or newer was not found"),AppText.Pick("Локальная озвучка Piper/Лиры и компоненты NumPy могут быть недоступны. Текстовый чат останется доступен. Установите официальный пакет Microsoft и перезапустите BrainBox:\n","Local Piper/Lira speech and NumPy components may be unavailable. Text chat will remain available. Install Microsoft's official package and restart BrainBox:\n")+MicrosoftRuntimeRequirement.OfficialDownloadUrl,BrainBoxDialogKind.Warning);if(IsOpenAiSource())return;var recovered=await server.TryAttachExistingAsync();if(recovered==null)return;
        selectedModelPath=recovered;loadedModelPath=recovered;ModelSettingsButton.IsEnabled=true;var profile=modelProfiles.Get(recovered);server.UpdateGenerationSettings(profile);SetLoadedModel(recovered);SetModelPowerState(true);SendButton.IsEnabled=true;SpeakButton.IsEnabled=true;SetThinkingPreference(server.SupportsThinking&&profile.ThinkingEnabled);ThinkingCheck.IsEnabled=server.SupportsThinking;ThinkingCheck.ToolTip=server.SupportsThinking?AppText.Pick("Включить внутреннее рассуждение модели","Enable model internal reasoning"):AppText.Pick("Шаблон модели не поддерживает enable_thinking","Model template does not support enable_thinking");appPreferences.LastModelPath=recovered;SavePreferences();ShowRecoveredModelWarning(recovered);
    }
    void SetLoadedModel(string? path){var loaded=!string.IsNullOrWhiteSpace(path);var modelName=loaded?(IsOpenAiSource()?SelectedOpenAiModel():ModelIdentity.FromPath(path!).Name):AppText.DefaultModelLabel;laboratory.CurrentModelName=modelName;ModelSourceBox.IsEnabled=!loaded;BrowseModelButton.IsEnabled=!loaded;PromptBox.IsEnabled=loaded;EmbeddedLaboratory.ModelTitle=loaded?modelName:AppText.NotLoaded;PromptBox.BorderBrush=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString(loaded?"#4A4856":"#24242D")!;UpdateModelSourceUi();ConfigureOpenAiButton();UpdateLaboratoryVisualState();if(currentChat!=null)RenderCurrentChat();if(!loaded){if(!conversation)SetVoiceStatus(AppText.StatusNoModel);return;}if(!conversation&&gen==null)SetVoiceStatus(IdleStatus());}
    void UpdateContextStatus()
    {
        if(ContextStatusBadge==null)return;
        var path=loadedModelPath??selectedModelPath;
        if(IsOpenAiSource()||string.IsNullOrWhiteSpace(path))
        {
            ContextStatusBadge.Visibility=Visibility.Collapsed;
            return;
        }
        bool loaded=loadedModelPath!=null;
        var configured=modelProfiles.Get(path);
        var active=loaded?server.ActiveLocalProfile:null;
        bool automatic=active?.AutomaticContext??configured.AutomaticContext;
        string mode=automatic?AppText.Pick("Авто","Auto"):AppText.Pick("Вручную","Manual");
        string size=loaded?server.ContextSize.ToString("N0"):
            automatic?AppText.Pick("при загрузке","on load"):configured.ContextSize.ToString("N0");
        bool pending=active!=null&&(active.AutomaticContext!=configured.AutomaticContext ||
            (configured.AutomaticContext?active.MemoryPolicy!=configured.MemoryPolicy:server.ContextSize!=configured.ContextSize));
        ContextStatusText.Text=AppText.Pick("Контекст","Context")+": "+mode+" · "+size+(pending?" *":"");
        string detail=loaded?AppText.Pick("Размер загруженного контекста","Loaded context size"):
            AppText.Pick("Настройки выбранной модели","Selected model settings");
        if(loaded&&contextPlans.TryGetValue(Path.GetFullPath(path),out var plan))detail+="\n"+plan.Describe();
        if(pending)detail+="\n"+AppText.Pick("Изменения вступят в силу после перезагрузки модели.","Changes apply after reloading the model.");
        ContextStatusBadge.ToolTip=detail;
        ContextStatusBadge.Visibility=Visibility.Visible;
    }
    void UpdateLaboratoryVisualState(){ChatAreaBorder.BorderBrush=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#2B2A34")!;ChatAreaBorder.BorderThickness=new Thickness(1);EmbeddedLaboratory.SetToolsActive(laboratory.Enabled);}
    void LaboratoryToolsModeChanged(bool enabled){laboratory.Enabled=enabled;appPreferences.LaboratoryToolsEnabled=enabled;if(!suppressPreferenceSave)SavePreferences();UpdateLaboratoryVisualState();if(gen==null&&!conversation&&!tts.IsPlaybackActive)SetVoiceStatus(IdleStatus());}
    void LaboratoryFullAccessChanged(bool enabled){laboratory.FullAccessEnabled=enabled;appPreferences.LaboratoryFullAccessEnabled=enabled;if(!suppressPreferenceSave)SavePreferences();}
    void UpdateModelSelectionPanel(){var converter=new BrushConverter();var active=!string.IsNullOrWhiteSpace(loadedModelPath);var path=active?loadedModelPath:selectedModelPath;ModelPathBox.Text=string.IsNullOrWhiteSpace(path)?AppText.Pick("Модель не выбрана","No model selected"):Path.GetFileNameWithoutExtension(path);ModelPathBox.FontSize=active?15:14;ModelPathBox.Foreground=(System.Windows.Media.Brush)converter.ConvertFromString(active?"#C5A2D8":"#B0B0B0")!;ModelSelectionPanel.Background=(System.Windows.Media.Brush)converter.ConvertFromString("#1D1D25")!;ModelSelectionPanel.BorderBrush=(System.Windows.Media.Brush)converter.ConvertFromString(active?"#685674":"#383643")!;ModelSelectionPanel.BorderThickness=new Thickness(2);ModelSelectionPanel.ToolTip=path;UpdateContextStatus();}
    void SetModelPowerState(bool loaded,bool enabled=true){if(IsOpenAiSource()){ConfigureOpenAiButton();return;}LoadButton.Content=loaded?AppText.Pick("Выгрузить","Unload"):AppText.Pick("Загрузить","Load");LoadButton.Style=(Style)FindResource(loaded?"UnloadModelButtonStyle":"LoadModelButtonStyle");LoadButton.IsEnabled=enabled;}
    void InitializeChats(){if(chatStore.Chats.Count==0)chatStore.Chats.Add(new());currentChat=chatStore.Chats.FirstOrDefault(x=>x.Id==chatStore.CurrentChatId)??chatStore.Chats[0];chatStore.CurrentChatId=currentChat.Id;RefreshChatList();RenderCurrentChat();ChatStorage.Save(chatStore);}
    void RefreshChatList(){loadingChats=true;ChatList.ItemsSource=null;ChatList.ItemsSource=chatStore.Chats;ChatList.SelectedItem=currentChat;loadingChats=false;}
    void ScrollConversationToEndAfterLayout()=>Dispatcher.BeginInvoke(()=>{ConversationBox.UpdateLayout();ConversationBox.ScrollToEnd();},DispatcherPriority.ContextIdle);
    void RenderCurrentChat(){ConversationBox.Document.Blocks.Clear();foreach(var message in currentChat.Messages){var fromUser=message.role=="user";var text=fromUser?message.content:ResponseTextNormalizer.ForDisplay(message.content,appPreferences.ResponseProcessing);AddMessage(message.role=="activity"?$"Модель · итерация {message.AgentIteration}":fromUser?AppText.UserSender:AppText.ModelSender,text,fromUser?"#7899B7":"#B58BDD",fromUser,ApiMessageTokenSummary(message.Id));}UpdateCopyChatAvailability();UpdateApiTokenSummary();ScrollConversationToEndAfterLayout();}
    void UpdateCopyChatAvailability()=>CopyChatButton.IsEnabled=currentChat!=null&&currentChat.Messages.Count>0;
    void SaveChats(){currentChat.UpdatedAt=DateTime.Now;chatStore.CurrentChatId=currentChat.Id;ChatStorage.Save(chatStore);if(modelText?.Tag is TextBlock tokenInfo&&currentChat.Messages.LastOrDefault(x=>x.role=="assistant") is { } latest)tokenInfo.Text=ApiMessageTokenSummary(latest.Id)??string.Empty;UpdateApiTokenSummary();}
    void SetChatControls(bool enabled){ChatList.IsHitTestVisible=enabled;NewChatButton.IsEnabled=enabled;RenameChatButton.IsEnabled=enabled;DeleteChatButton.IsEnabled=enabled;ResponseProcessingButton.IsEnabled=enabled;ModelSettingsButton.IsEnabled=enabled&&selectedModelPath!=null;UpdateSpeechSettingsAvailability();}
    void UpdateGenerationExclusiveControls(){var generating=gen!=null;LoadButton.IsEnabled=!generating;if(!generating)ConfigureOpenAiButton();InstructionsButton.IsEnabled=!generating;if(!conversation)SpeakButton.IsEnabled=loadedModelPath!=null&&!generating&&!recording;}
    void UpdateSpeechSettingsAvailability()=>SpeechSettingsButton.IsEnabled=gen==null&&!conversation&&!recording&&!tts.IsPlaybackActive;
    void ApplyAudioDevices(AudioDeviceOption capture,AudioDeviceOption render)
    {
        audioSettings.CaptureDeviceId=capture.Id;whisper.CaptureDeviceId=capture.Id;
        audioSettings.RenderDeviceId=render.Id;tts.OutputDeviceId=render.Id;audioCues.OutputDeviceId=render.Id;
        try{audioSettings.Save();}catch(Exception ex){AudioDiagnostics.Log($"audio settings save failed: {ex.Message}");}
    }
    void CopyConversation_Click(object s,RoutedEventArgs e){var text=new StringBuilder();foreach(var message in currentChat.Messages){if(text.Length>0)text.AppendLine().AppendLine();text.AppendLine(message.role=="user"?AppText.UserSender:AppText.ModelSender);text.Append(message.content);}if(gen!=null&&modelText!=null&&!string.IsNullOrWhiteSpace(modelText.Text)){if(text.Length>0)text.AppendLine().AppendLine();text.AppendLine(AppText.ModelSender);text.Append(modelText.Text);}var statistics=ChatStatisticsFormatter.Format(currentChat.Measurements);if(!string.IsNullOrWhiteSpace(statistics)){if(text.Length>0)text.AppendLine().AppendLine();text.Append(statistics);}CopyToClipboard(text.ToString());}
    void CopyToClipboard(string text){if(string.IsNullOrWhiteSpace(text))return;try{System.Windows.Clipboard.SetText(text);}catch(Exception ex){BrainBoxDialog.Show(this,AppText.Pick("Ошибка","Error"),AppText.Pick("Не удалось скопировать текст","Failed to copy text"),ex.Message,BrainBoxDialogKind.Error);}}
    void ChatList_SelectionChanged(object s,SelectionChangedEventArgs e){if(loadingChats)return;if(gen!=null||conversation){RefreshChatList();return;}if(ChatList.SelectedItem is ChatSession selected&&selected.Id!=currentChat.Id){currentChat=selected;chatStore.CurrentChatId=selected.Id;RenderCurrentChat();ChatStorage.Save(chatStore);}}
    void ChatSidebarToggle_Click(object s,RoutedEventArgs e){var visible=ChatSidebar.Visibility==Visibility.Visible;ChatSidebar.Visibility=visible?Visibility.Collapsed:Visibility.Visible;ChatSidebarToggle.Content=visible?"›":"‹";ChatSidebarToggle.ToolTip=visible?AppText.Pick("Показать список чатов","Show chat list"):AppText.Pick("Скрыть список чатов","Hide chat list");}
    void NewChat_Click(object s,RoutedEventArgs e){if(gen!=null||conversation)return;currentChat=new();chatStore.Chats.Insert(0,currentChat);SaveChats();RefreshChatList();RenderCurrentChat();}
    void RenameChat_Click(object s,RoutedEventArgs e){if(gen!=null||conversation)return;var name=PromptText(AppText.Pick("Переименовать чат","Rename chat"),AppText.Pick("Название чата","Chat name"),currentChat.Title);if(name==null)return;name=name.Trim();if(name.Length==0)return;currentChat.Title=name;SaveChats();RefreshChatList();}
    void DeleteChat_Click(object s,RoutedEventArgs e){if(gen!=null||conversation)return;if(!ShowDeleteConfirmation(AppText.Pick($"Удалить чат «{currentChat.Title}»?",$"Delete chat \"{currentChat.Title}\"?")))return;chatStore.Chats.Remove(currentChat);if(chatStore.Chats.Count==0)chatStore.Chats.Add(new());currentChat=chatStore.Chats[0];SaveChats();RefreshChatList();RenderCurrentChat();}
    bool ShowDeleteConfirmation(string message)
    {
        var dialog=new Window{Title=AppText.Pick("BrainBox — Удаление чата","BrainBox — Delete chat"),Owner=this,Width=430,Height=190,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#17171E")!,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#C8C8C8")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"delete-chat");
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(38)});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var titleBar=new Border{Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#111116")!,BorderBrush=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#2A2935")!,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(14,0,8,0)};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        titleGrid.Children.Add(new TextBlock{Text="BrainBox",FontSize=16,FontWeight=FontWeights.Bold,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center});
        var close=new System.Windows.Controls.Button{Content="×",Width=30,MinWidth=30,Height=28,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var content=new Grid{Margin=new Thickness(18,16,18,14)};content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(content,1);root.Children.Add(content);
        var heading=new TextBlock{Text=AppText.Pick("Удаление чата","Delete chat"),FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#D0A0A4")!,Margin=new Thickness(0,0,0,8)};content.Children.Add(heading);
        var description=new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#BEBEBE")!,FontSize=13};Grid.SetRow(description,1);content.Children.Add(description);
        var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90,Style=(Style)FindResource("QuietButton")};var delete=new System.Windows.Controls.Button{Content=AppText.Pick("Удалить","Delete"),MinWidth=90,Margin=new Thickness(8,0,0,0),Style=(Style)FindResource("DestructiveQuietButton"),Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#271A1C")!,BorderBrush=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#6E3E43")!,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#D0A0A4")!};
        cancel.Click+=(_,_)=>dialog.DialogResult=false;delete.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(delete);Grid.SetRow(buttons,2);content.Children.Add(buttons);dialog.Content=root;
        WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);
        return dialog.ShowDialog()==true;
    }
    void ShowRecoveredModelWarning(string modelPath)
    {
        var dialog=new Window{Title=AppText.Pick("BrainBox — Загруженная модель","BrainBox — Loaded model"),Owner=this,Width=470,Height=205,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#17171E")!,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#C8C8C8")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"loaded-model");
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(38)});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});var titleBar=new Border{Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#111116")!,BorderBrush=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#2A2935")!,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(14,0,8,0)};var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text="BrainBox",FontSize=16,FontWeight=FontWeights.Bold,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Content="×",Width=30,MinWidth=30,Height=28,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.Close();Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,args)=>{if(args.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var content=new Grid{Margin=new Thickness(18,16,18,14)};content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(content,1);root.Children.Add(content);content.Children.Add(new TextBlock{Text=AppText.Pick("Обнаружена загруженная модель","Running model detected"),FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#D6BF75")!,Margin=new Thickness(0,0,0,8)});var description=new TextBlock{Text=AppText.Pick($"После предыдущего сбоя остался собственный процесс модели «{Path.GetFileNameWithoutExtension(modelPath)}». BrainBox восстановил подключение и не запускал второй экземпляр.",$"A previously launched process for \"{Path.GetFileNameWithoutExtension(modelPath)}\" is still running. BrainBox reconnected without starting a second instance."),TextWrapping=TextWrapping.Wrap,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#BEBEBE")!,FontSize=13};Grid.SetRow(description,1);content.Children.Add(description);var ok=new System.Windows.Controls.Button{Content=AppText.Pick("Понятно","OK"),MinWidth=95,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Style=(Style)FindResource("QuietButton")};ok.Click+=(_,_)=>dialog.Close();Grid.SetRow(ok,2);content.Children.Add(ok);dialog.Content=root;WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);dialog.ShowDialog();
    }
    void Instructions_Click(object s,RoutedEventArgs e)
    {
        var brush=new BrushConverter();
        var editor=new Window{Title=AppText.Pick("BrainBox — Общие инструкции","BrainBox — Global instructions"),Owner=this,Width=620,Height=430,MinWidth=380,MinHeight=280,ResizeMode=ResizeMode.CanResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(System.Windows.Media.Brush)brush.ConvertFromString("#14141A")!,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#C9C9C9")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(editor,"global-instructions");
        System.Windows.Shell.WindowChrome.SetWindowChrome(editor,new System.Windows.Shell.WindowChrome{CaptionHeight=42,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        WindowPlacementSettings.AttachChromeMaximizeHook(editor);
        var frame=new Border{Background=(System.Windows.Media.Brush)brush.ConvertFromString("#14141A")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#343240")!,BorderThickness=new Thickness(1),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Background=(System.Windows.Media.Brush)brush.ConvertFromString("#111116")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#2A2935")!,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(14,0,8,0)};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var icon=new System.Windows.Controls.Image{Source=new System.Windows.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory,"Assets","BrainBoxIcon.png"))),Width=23,Height=23,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};titleGrid.Children.Add(icon);
        var title=new TextBlock{Text=AppText.Pick("BrainBox — Общие инструкции","BrainBox — Global instructions"),FontSize=15,FontWeight=FontWeights.Bold,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(title,1);titleGrid.Children.Add(title);
        var close=new System.Windows.Controls.Button{Content="×",Width=32,MinWidth=32,Height=28,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0),Background=(System.Windows.Media.Brush)brush.ConvertFromString("#281B1D")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#57353A")!,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#D5BFC1")!};System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close,true);close.Click+=(_,_)=>editor.DialogResult=false;Grid.SetColumn(close,2);titleGrid.Children.Add(close);titleBar.Child=titleGrid;root.Children.Add(titleBar);
        var text=new System.Windows.Controls.TextBox{Text=chatStore.SystemInstructions,AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=(System.Windows.Media.Brush)brush.ConvertFromString("#17171E")!,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#D0CDD2")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#343240")!,CaretBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#B9A3C8")!,BorderThickness=new Thickness(1),Padding=new Thickness(12,10,12,10),FontSize=13,SelectionBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#554763")!,SelectionOpacity=.65,VerticalContentAlignment=VerticalAlignment.Top};var textFrame=new Border{Margin=new Thickness(14,14,14,10),CornerRadius=new CornerRadius(6),ClipToBounds=true,Child=text};Grid.SetRow(textFrame,1);root.Children.Add(textFrame);
        var footer=new Border{Background=(System.Windows.Media.Brush)brush.ConvertFromString("#16161D")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#2B2A34")!,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(14,10,14,10)};var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};var cancelButton=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90};var saveButton=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=100,Margin=new Thickness(8,0,0,0),Background=(System.Windows.Media.Brush)brush.ConvertFromString("#2B2535")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#655572")!,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#D6C0E2")!};cancelButton.Click+=(_,_)=>editor.DialogResult=false;saveButton.Click+=(_,_)=>editor.DialogResult=true;buttons.Children.Add(cancelButton);buttons.Children.Add(saveButton);footer.Child=buttons;Grid.SetRow(footer,2);root.Children.Add(footer);editor.Content=frame;editor.PreviewKeyDown+=(_,args)=>{if(args.Key==Key.Escape){editor.DialogResult=false;args.Handled=true;}};
        WindowPlacementSettings.FitWindowToMonitor(editor,0.90,0.85);
        if(editor.ShowDialog()==true){chatStore.SystemInstructions=text.Text;ChatStorage.Save(chatStore);}
    }
    void ChatInstructions_Click(object? s,RoutedEventArgs e)
    {
        if(gen!=null||conversation)return;
        var edited=EditInstructions(AppText.Pick("Инструкции чата","Chat instructions"),currentChat.Instructions,AppText.Pick("Дополняют общие инструкции и действуют только в этом чате.","Appended to global instructions for this chat only."));
        if(edited==null)return;
        currentChat.Instructions=edited;SaveChats();RefreshChatList();
    }
    string? EditInstructions(string heading,string initial,string description)
    {
        var brush=new BrushConverter();
        var dialog=new Window{Title="BrainBox — "+heading,Owner=this,Width=620,Height=430,MinWidth=380,MinHeight=280,ResizeMode=ResizeMode.CanResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)brush.ConvertFromString("#14141A")!,Foreground=(Brush)brush.ConvertFromString("#C9C9C9")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"chat-instructions");
        System.Windows.Shell.WindowChrome.SetWindowChrome(dialog,new System.Windows.Shell.WindowChrome{CaptionHeight=42,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        WindowPlacementSettings.AttachChromeMaximizeHook(dialog);
        var frame=new Border{Background=(Brush)brush.ConvertFromString("#14141A")!,BorderBrush=(Brush)brush.ConvertFromString("#343240")!,BorderThickness=new Thickness(1),ClipToBounds=true};var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Background=(Brush)brush.ConvertFromString("#111116")!,BorderBrush=(Brush)brush.ConvertFromString("#2A2935")!,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(14,0,8,0)};var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text="BrainBox — "+heading,FontSize=15,FontWeight=FontWeights.Bold,Foreground=(Brush)brush.ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Content="×",Width=32,MinWidth=32,Height=28,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0),Style=(Style)FindResource("QuietButton")};System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close,true);close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;root.Children.Add(titleBar);
        var hint=new TextBlock{Text=description,Foreground=(Brush)brush.ConvertFromString("#969696")!,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(14,12,14,0)};Grid.SetRow(hint,1);root.Children.Add(hint);var text=new System.Windows.Controls.TextBox{Text=initial,AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=(Brush)brush.ConvertFromString("#17171E")!,Foreground=(Brush)brush.ConvertFromString("#D0CDD2")!,BorderBrush=(Brush)brush.ConvertFromString("#343240")!,CaretBrush=(Brush)brush.ConvertFromString("#B9A3C8")!,BorderThickness=new Thickness(1),Padding=new Thickness(12,10,12,10),FontSize=13,SelectionBrush=(Brush)brush.ConvertFromString("#554763")!,SelectionOpacity=.65,VerticalContentAlignment=VerticalAlignment.Top};var textFrame=new Border{Margin=new Thickness(14,10,14,10),CornerRadius=new CornerRadius(6),ClipToBounds=true,Child=text};Grid.SetRow(textFrame,2);root.Children.Add(textFrame);
        var footer=new Border{Background=(Brush)brush.ConvertFromString("#16161D")!,BorderBrush=(Brush)brush.ConvertFromString("#2B2A34")!,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(14,10,14,10)};var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90,Style=(Style)FindResource("QuietButton")};var save=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=100,Margin=new Thickness(8,0,0,0),Background=(Brush)brush.ConvertFromString("#2B2535")!,BorderBrush=(Brush)brush.ConvertFromString("#655572")!,Foreground=(Brush)brush.ConvertFromString("#D6C0E2")!};cancel.Click+=(_,_)=>dialog.DialogResult=false;save.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(save);footer.Child=buttons;Grid.SetRow(footer,3);root.Children.Add(footer);dialog.Content=frame;dialog.PreviewKeyDown+=(_,args)=>{if(args.Key==Key.Escape){dialog.DialogResult=false;args.Handled=true;}};
        WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);
        return dialog.ShowDialog()==true?text.Text:null;
    }
    void ResponseProcessing_Click(object s,RoutedEventArgs e)
    {
        if(gen!=null||conversation)return;
        var brush=new BrushConverter();
        var dialog=new Window{Title=AppText.Pick("BrainBox — Обработка ответов","BrainBox — Response processing"),Owner=this,Width=480,Height=300,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.Transparent,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#C9C9C9")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"response-processing");
        var frame=new Border{Background=(System.Windows.Media.Brush)brush.ConvertFromString("#14141A")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#343240")!,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Background=(System.Windows.Media.Brush)brush.ConvertFromString("#111116")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#2A2935")!,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(14,0,8,0)};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.Children.Add(new TextBlock{Text=AppText.Pick("BrainBox — Обработка ответов","BrainBox — Response processing"),FontSize=16,FontWeight=FontWeights.Bold,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center});var close=new System.Windows.Controls.Button{Content="×",Width=30,MinWidth=30,Height=28,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,args)=>{if(args.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var options=new StackPanel{Margin=new Thickness(18,16,18,10)};Grid.SetRow(options,1);root.Children.Add(options);
        var markdown=new System.Windows.Controls.CheckBox{Content=AppText.Pick("Убирать Markdown","Strip Markdown"),IsChecked=appPreferences.ResponseProcessing.RemoveMarkdown,Margin=new Thickness(0,0,0,12)};
        var emoji=new System.Windows.Controls.CheckBox{Content=AppText.Pick("Убирать эмодзи","Strip emoji"),IsChecked=appPreferences.ResponseProcessing.RemoveEmoji,Margin=new Thickness(0,0,0,12)};
        var speech=new System.Windows.Controls.CheckBox{Content=AppText.Pick("Очищать текст для озвучивания","Clean text for speech"),IsChecked=appPreferences.ResponseProcessing.CleanTextForSpeech,Margin=new Thickness(0,0,0,12)};
        options.Children.Add(markdown);options.Children.Add(emoji);options.Children.Add(speech);options.Children.Add(new TextBlock{Text=AppText.Pick("Исходный ответ модели всегда сохраняется без изменений. Настройки влияют только на отображение и озвучивание.","The raw model response is always saved unchanged. Settings only affect display and text-to-speech."),Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#8F8F8F")!,FontSize=11,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)});
        var footer=new Border{Background=(System.Windows.Media.Brush)brush.ConvertFromString("#16161D")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#2B2A34")!,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(14,10,14,10)};Grid.SetRow(footer,2);root.Children.Add(footer);var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=90,Style=(Style)FindResource("QuietButton")};var save=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=100,Margin=new Thickness(8,0,0,0),Background=(System.Windows.Media.Brush)brush.ConvertFromString("#2B2535")!,BorderBrush=(System.Windows.Media.Brush)brush.ConvertFromString("#655572")!,Foreground=(System.Windows.Media.Brush)brush.ConvertFromString("#D6C0E2")!};cancel.Click+=(_,_)=>dialog.DialogResult=false;save.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(save);footer.Child=buttons;dialog.Content=frame;
        WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);
        if(dialog.ShowDialog()!=true)return;
        appPreferences.ResponseProcessing.RemoveMarkdown=markdown.IsChecked==true;appPreferences.ResponseProcessing.RemoveEmoji=emoji.IsChecked==true;appPreferences.ResponseProcessing.CleanTextForSpeech=speech.IsChecked==true;tts.CleanResponseText=appPreferences.ResponseProcessing.CleanTextForSpeech;SavePreferences();RenderCurrentChat();
    }

    async void SpeechSettings_Click(object s,RoutedEventArgs e)
    {
        if(gen!=null||conversation||recording){BrainBoxDialog.Show(this,AppText.Pick("Озвучка","Voice settings"),AppText.Pick("Настройки временно недоступны","Settings temporarily unavailable"),AppText.Pick("Настройки озвучки нельзя менять во время активного голосового сеанса.","Voice settings cannot be changed during an active voice session."),BrainBoxDialogKind.Warning);return;}
        var settings=tts.Preferences;var originalVoice=settings.Voice;var originalSpeed=settings.Speed;var originalPause=settings.PauseMilliseconds;var saved=false;
        IReadOnlyList<string> availableVoices;
        try{using var token=new CancellationTokenSource(TimeSpan.FromSeconds(30));availableVoices=await tts.GetAvailableVoicesAsync(token.Token);}
        catch(Exception ex){BrainBoxDialog.Show(this,AppText.Pick("Озвучка","Voice settings"),AppText.Pick("Не удалось загрузить голос Лиры","Failed to load Lira voice"),ex.Message,BrainBoxDialogKind.Error);return;}
        if(availableVoices.Count==0){BrainBoxDialog.Show(this,AppText.Pick("Озвучка","Voice settings"),AppText.Pick("Голос не найден","Voice not found"),AppText.Pick("Сервис Лиры не сообщил о готовности голоса.","Lira voice is not ready."),BrainBoxDialogKind.Warning);return;}
        if(!availableVoices.Contains(settings.Voice,StringComparer.OrdinalIgnoreCase))settings.Voice=TtsPreferences.DefaultVoice;
        var dialog=new Window{Title=AppText.Pick("BrainBox — Озвучка","BrainBox — Voice settings"),Owner=this,Width=460,Height=465,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#17171E")!,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#C8C8C8")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"voice-settings");
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(38)});root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});var titleBar=new Border{Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#111116")!,Padding=new Thickness(14,0,8,0)};var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var title=new TextBlock{Text="BrainBox",FontSize=16,FontWeight=FontWeights.Bold,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center};titleGrid.Children.Add(title);var close=new System.Windows.Controls.Button{Content="×",Width=30,MinWidth=30,Height=28,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0)};close.Click+=(_,_)=>dialog.Close();Grid.SetColumn(close,1);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};Grid.SetRow(titleBar,0);root.Children.Add(titleBar);var content=new Grid{Margin=new Thickness(14)};for(var i=0;i<8;i++)content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(content,1);root.Children.Add(content);
        var captureDevices=AudioDevices.Enumerate(DataFlow.Capture);var renderDevices=AudioDevices.Enumerate(DataFlow.Render);var selectingDevices=true;var devicePanel=new Grid{Margin=new Thickness(0,0,0,10)};devicePanel.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});devicePanel.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});var capturePanel=new StackPanel();capturePanel.Children.Add(new TextBlock{Text="Микрофон",Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#A0A0A0")!});var captureBox=new System.Windows.Controls.ComboBox{Margin=new Thickness(0,5,8,0),ItemsSource=captureDevices};captureBox.SelectedItem=captureDevices.FirstOrDefault(x=>x.Id==audioSettings.CaptureDeviceId)??captureDevices[0];capturePanel.Children.Add(captureBox);devicePanel.Children.Add(capturePanel);var renderPanel=new StackPanel();renderPanel.Children.Add(new TextBlock{Text="Динамики",Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#A0A0A0")!});var renderBox=new System.Windows.Controls.ComboBox{Margin=new Thickness(0,5,0,0),ItemsSource=renderDevices};renderBox.SelectedItem=renderDevices.FirstOrDefault(x=>x.Id==audioSettings.RenderDeviceId)??renderDevices[0];renderPanel.Children.Add(renderBox);Grid.SetColumn(renderPanel,1);devicePanel.Children.Add(renderPanel);Grid.SetRow(devicePanel,0);content.Children.Add(devicePanel);selectingDevices=false;void SaveDevices(){if(selectingDevices||captureBox.SelectedItem is not AudioDeviceOption capture||renderBox.SelectedItem is not AudioDeviceOption render)return;ApplyAudioDevices(capture,render);}captureBox.SelectionChanged+=(_,_)=>SaveDevices();renderBox.SelectionChanged+=(_,_)=>SaveDevices();
        var voiceLabel=new TextBlock{Text="Голос",Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#A0A0A0")!};Grid.SetRow(voiceLabel,1);content.Children.Add(voiceLabel);
        var voice=new System.Windows.Controls.ComboBox{Margin=new Thickness(0,5,0,8),ItemsSource=availableVoices.Select(VoiceOption.FromId).ToArray()};voice.SelectedItem=((IEnumerable<VoiceOption>)voice.ItemsSource).First(x=>x.Value.Equals(settings.Voice,StringComparison.OrdinalIgnoreCase));Grid.SetRow(voice,2);content.Children.Add(voice);
        var speedLabel=new TextBlock{Text="Скорость речи",Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#A0A0A0")!};Grid.SetRow(speedLabel,3);content.Children.Add(speedLabel);
        var speed=new System.Windows.Controls.ComboBox{Margin=new Thickness(0,5,0,8),ItemsSource=new[]{new SpeedOption(.6,"Очень медленно"),new SpeedOption(.8,"Медленно"),new SpeedOption(1.0,"Обычно"),new SpeedOption(1.25,"Быстро"),new SpeedOption(1.5,"Очень быстро")}};speed.SelectedItem=((IEnumerable<SpeedOption>)speed.ItemsSource).First(x=>x.Value==settings.Speed);Grid.SetRow(speed,4);content.Children.Add(speed);
        var controls=new StackPanel{Margin=new Thickness(0,2,0,0)};controls.Children.Add(new TextBlock{Text=AppText.Pick("Пауза между фразами","Pause between phrases"),Foreground=(Brush)new BrushConverter().ConvertFromString("#A0A0A0")!});var pause=new System.Windows.Controls.ComboBox{Margin=new Thickness(0,5,0,0),ItemsSource=new[]{new PauseOption(0,"Без паузы"),new PauseOption(120,"Короткая"),new PauseOption(250,"Обычная"),new PauseOption(500,"Длинная")}};pause.SelectedItem=((IEnumerable<PauseOption>)pause.ItemsSource).First(x=>x.Value==settings.PauseMilliseconds);controls.Children.Add(pause);Grid.SetRow(controls,5);content.Children.Add(controls);
        var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};var reset=new System.Windows.Controls.Button{Content="По умолчанию",MinWidth=105};var preview=new System.Windows.Controls.Button{Content="Прослушать",MinWidth=95,Margin=new Thickness(8,0,0,0)};var save=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=95,Margin=new Thickness(8,0,0,0)};buttons.Children.Add(reset);buttons.Children.Add(preview);buttons.Children.Add(save);Grid.SetRow(buttons,6);content.Children.Add(buttons);
        void ApplySelections(){settings.Voice=((VoiceOption)voice.SelectedItem).Value;settings.Speed=((SpeedOption)speed.SelectedItem).Value;settings.PauseMilliseconds=((PauseOption)pause.SelectedItem).Value;}
        reset.Click+=(_,_)=>{voice.SelectedItem=((IEnumerable<VoiceOption>)voice.ItemsSource).FirstOrDefault(x=>x.Value==TtsPreferences.DefaultVoice)??voice.Items[0];speed.SelectedIndex=2;pause.SelectedIndex=0;};
        preview.Click+=async(_,_)=>{ApplySelections();preview.IsEnabled=false;try{using var token=new CancellationTokenSource(TimeSpan.FromSeconds(30));await tts.SpeakAsync(new[]{"Здравствуйте. Это пример озвучки."},token.Token);}catch(Exception ex){BrainBoxDialog.Show(this,"Озвучка","Ошибка воспроизведения",ex.Message,BrainBoxDialogKind.Error);}finally{preview.IsEnabled=true;}};
        save.Click+=(_,_)=>{ApplySelections();settings.Save();saved=true;dialog.DialogResult=true;};dialog.Content=root;WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);dialog.ShowDialog();if(!saved){settings.Voice=originalVoice;settings.Speed=originalSpeed;settings.PauseMilliseconds=originalPause;}
    }
    sealed record SpeedOption(double Value,string Name){public override string ToString()=>Name;}
    sealed record VoiceOption(string Value,string Name)
    {
        public static VoiceOption FromId(string value)=>value.ToLowerInvariant() switch
        {
            "lira"=>new(value,AppText.Pick("Лира","Lira")), _=>new(value,"Lira")


        };
        public override string ToString()=>Name;
    }

    sealed record PauseOption(int Value,string Name){public override string ToString()=>Name;}
    internal ResourceDictionary CreateDialogResources()
    {
        var resources=new ResourceDictionary();
        resources.MergedDictionaries.Add(Resources);
        var darkComboStyles=(ResourceDictionary)System.Windows.Markup.XamlReader.Parse("""
            <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Style TargetType="ComboBox">
                <Setter Property="Height" Value="32"/>
                <Setter Property="Foreground" Value="#D0D0D0"/>
                <Setter Property="Background" Value="#20202A"/>
                <Setter Property="BorderBrush" Value="#383643"/>
                <Setter Property="BorderThickness" Value="1"/>
                <Setter Property="Padding" Value="9,3"/>
                <Setter Property="FontSize" Value="12"/>
                <Setter Property="Template">
                  <Setter.Value>
                    <ControlTemplate TargetType="ComboBox">
                      <Grid>
                        <ToggleButton x:Name="Toggle" Focusable="False" ClickMode="Press"
                                      Foreground="{TemplateBinding Foreground}"
                                      IsChecked="{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}">
                          <ToggleButton.Template>
                            <ControlTemplate TargetType="ToggleButton">
                              <Border x:Name="Chrome" Background="#20202A" BorderBrush="#383643"
                                      BorderThickness="1" CornerRadius="4">
                                <Grid>
                                  <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="30"/></Grid.ColumnDefinitions>
                                  <ContentPresenter Grid.Column="0" Margin="9,0,4,0" VerticalAlignment="Center"
                                                    TextElement.Foreground="{Binding Foreground,RelativeSource={RelativeSource AncestorType=ComboBox}}"
                                                    Content="{Binding SelectionBoxItem,RelativeSource={RelativeSource AncestorType=ComboBox}}"
                                                    ContentTemplate="{Binding SelectionBoxItemTemplate,RelativeSource={RelativeSource AncestorType=ComboBox}}"/>
                                  <Border Grid.Column="1" BorderBrush="#343240" BorderThickness="1,0,0,0">
                                    <Path Data="M 0 0 L 4 4 L 8 0" Stroke="#8F8F8F" StrokeThickness="1.4"
                                          HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                  </Border>
                                </Grid>
                              </Border>
                              <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Chrome" Property="Background" Value="#24242E"/><Setter TargetName="Chrome" Property="BorderBrush" Value="#4B4858"/></Trigger>
                                <Trigger Property="IsChecked" Value="True"><Setter TargetName="Chrome" Property="Background" Value="#1E1E26"/><Setter TargetName="Chrome" Property="BorderBrush" Value="#575066"/></Trigger>
                                <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Chrome" Property="Background" Value="#17171E"/><Setter TargetName="Chrome" Property="BorderBrush" Value="#2D2C37"/><Setter Property="Foreground" Value="#858585"/></Trigger>
                              </ControlTemplate.Triggers>
                            </ControlTemplate>
                          </ToggleButton.Template>
                        </ToggleButton>
                        <Popup x:Name="PART_Popup" Placement="Bottom" IsOpen="{TemplateBinding IsDropDownOpen}"
                               AllowsTransparency="True" Focusable="False" PopupAnimation="Fade">
                          <Border Background="#17171E" BorderBrush="#414050" BorderThickness="1" CornerRadius="5"
                                  Margin="0,3,0,0" MinWidth="{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}"
                                  MaxHeight="280" Padding="3">
                            <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled">
                              <ItemsPresenter/>
                            </ScrollViewer>
                          </Border>
                        </Popup>
                      </Grid>
                    </ControlTemplate>
                  </Setter.Value>
                </Setter>
              </Style>
              <Style TargetType="ComboBoxItem">
                <Setter Property="Foreground" Value="#C8C8C8"/>
                <Setter Property="Background" Value="Transparent"/>
                <Setter Property="Padding" Value="9,6"/>
                <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
                <Setter Property="Template">
                  <Setter.Value>
                    <ControlTemplate TargetType="ComboBoxItem">
                      <Border x:Name="ItemBorder" Background="{TemplateBinding Background}" CornerRadius="3"
                              Padding="{TemplateBinding Padding}">
                        <ContentPresenter TextElement.Foreground="{TemplateBinding Foreground}"/>
                      </Border>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="ItemBorder" Property="Background" Value="#292735"/><Setter Property="Foreground" Value="#D8D8D8"/></Trigger>
                        <Trigger Property="IsSelected" Value="True"><Setter TargetName="ItemBorder" Property="Background" Value="#302C3D"/><Setter Property="Foreground" Value="#D2D8DA"/></Trigger>
                        <Trigger Property="IsEnabled" Value="False"><Setter Property="Foreground" Value="#787878"/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Setter.Value>
                </Setter>
              </Style>
            </ResourceDictionary>
            """);
        resources.MergedDictionaries.Add(darkComboStyles);
        return resources;
    }
    string? PromptText(string title,string label,string initial)
    {
        var dialog=new Window{Title=title,Owner=this,Width=420,Height=210,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#17171E")!,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#C8C8C8")!,ShowInTaskbar=false,Resources=CreateDialogResources()};WindowPlacementSettings.AttachAuxiliary(dialog,"prompt-text");
        var root=new Grid{Margin=new Thickness(12)};root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});var caption=new TextBlock{Text=label,Margin=new Thickness(0,0,0,6)};root.Children.Add(caption);var input=new System.Windows.Controls.TextBox{Text=initial};Grid.SetRow(input,1);root.Children.Add(input);var buttons=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};var cancel=new System.Windows.Controls.Button{Content=AppText.Pick("Отмена","Cancel"),MinWidth=80};var ok=new System.Windows.Controls.Button{Content=AppText.Pick("Сохранить","Save"),MinWidth=90,Margin=new Thickness(8,0,0,0)};cancel.Click+=(_,_)=>dialog.DialogResult=false;ok.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(cancel);buttons.Children.Add(ok);Grid.SetRow(buttons,2);root.Children.Add(buttons);dialog.Content=root;BrainBoxAuxiliaryTheme.Apply(dialog);dialog.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};WindowPlacementSettings.FitWindowToMonitor(dialog,0.90,0.85);return dialog.ShowDialog()==true?input.Text:null;
    }
    void Browse_Click(object s,RoutedEventArgs e){var d=new Microsoft.Win32.OpenFileDialog{Filter="GGUF (*.gguf)|*.gguf|All files|*.*"};if(d.ShowDialog()==true){selectedModelPath=d.FileName;UpdateModelSelectionPanel();ModelSettingsButton.IsEnabled=true;if(loadedModelPath==null&&gen==null)SetModelPowerState(false,true);appPreferences.LastModelPath=d.FileName;SavePreferences();}}
    void ModelSettings_Click(object s,RoutedEventArgs e)
    {
        if(gen!=null||conversation||recording||selectedModelPath==null)return;var profile=modelProfiles.Get(selectedModelPath);var loaded=loadedModelPath!=null&&Path.GetFullPath(loadedModelPath).Equals(Path.GetFullPath(selectedModelPath),StringComparison.OrdinalIgnoreCase);contextPlans.TryGetValue(Path.GetFullPath(selectedModelPath),out var plan);var dialog=new ModelSettingsWindow(selectedModelPath,profile,loaded,plan){Owner=this};if(dialog.ShowDialog()!=true||dialog.Result==null)return;
        try{modelProfiles.Set(selectedModelPath,dialog.Result);if(loaded)server.UpdateGenerationSettings(dialog.Result);if(loaded&&dialog.RequiresReload){SetEngineStatus(AppText.Pick("Настройки сохранены — перезагрузите модель","Settings saved — reload model"));ModelSelectionPanel.ToolTip=$"{loadedModelPath}\n{AppText.Pick("Изменены параметры загрузки: выгрузите и загрузите модель снова.","Load parameters changed: unload and load the model again.")}";}}catch(Exception ex){BrainBoxDialog.Show(this,AppText.Pick("Настройки модели","Model settings"),AppText.Pick("Не удалось сохранить настройки","Failed to save settings"),ex.Message,BrainBoxDialogKind.Error);}
        UpdateContextStatus();
    }
    void ModelPower_Click(object s,RoutedEventArgs e){if(IsOpenAiSource()){if(loadedModelPath==null)LoadOpenAi_Click();else Unload_Click(s,e);return;}if(loadedModelPath==null)Load_Click(s,e);else Unload_Click(s,e);}
    async void LoadOpenAi_Click(){try{SetModelPowerState(false,false);LoadButton.Content=AppText.Pick("Подключение…","Connecting…");var model=SelectedOpenAiModel();await server.StartOpenAiAsync(model);loadedModelPath="openai:"+model;SetLoadedModel(loadedModelPath);SetThinkingPreference(false);ThinkingCheck.IsEnabled=false;SendButton.IsEnabled=true;SpeakButton.IsEnabled=true;SetModelPowerState(true);ConfigureOpenAiButton();SetEngineStatus(AppText.Pick("OpenAI API готов","OpenAI API ready"));}catch(Exception x){loadedModelPath=null;SetLoadedModel(null);ConfigureOpenAiButton();SetEngineStatus(AppText.Pick("Ошибка OpenAI API","OpenAI API error"));BrainBoxDialog.Show(this,"OpenAI API",AppText.Pick("Не удалось подключить модель","Could not connect the model"),x.Message,BrainBoxDialogKind.Error);}}
    async void Load_Click(object s,RoutedEventArgs e)
    {
        try
        {
            SetModelPowerState(false,false);
            LoadButton.Content=AppText.Pick("Загрузка…","Loading…");SpeakButton.IsEnabled=false;
            var selected=selectedModelPath??string.Empty;
            var files=GgufModelFiles.Resolve(selected);
            var model=files.FirstPath;
            var profile=modelProfiles.Get(model);
            SetEngineStatus(profile.AutomaticContext?AppText.Pick("Расчёт безопасного контекста…","Calculating safe context…"):AppText.Pick("Проверка памяти…","Checking memory…"));
            var plan=await ContextPlanner.CreateAsync(model,profile,AppContext.BaseDirectory);
            if(!plan.FitsBudget)
            {
                string reason=AppText.Pick("Расчётная потребность превышает безопасный бюджет. Возможны подкачка и зависание компьютера. При продолжении будут использованы заданные вами параметры контекста.\n\n",
                    "The estimated requirement exceeds the safe budget. Paging or system freezes are possible. Continuing uses your configured context size.\n\n");
                if(!BrainBoxDialog.Confirm(this,AppText.Pick("Память модели","Model memory"),
                    AppText.Pick("Превышен расчётный бюджет","Estimated budget exceeded"),reason+plan.Describe(),
                    AppText.Pick("Запустить","Launch"),AppText.Pick("Отмена","Cancel")))
                {
                    SetEngineStatus(AppText.Pick("Загрузка отменена","Loading cancelled"));
                    SetModelPowerState(false,true);
                    return;
                }
            }
            var runtimeProfile=profile.Copy();runtimeProfile.ContextSize=plan.ContextSize;
            contextPlans[Path.GetFullPath(model)]=plan;
            AudioDiagnostics.Log($"context plan: model={Path.GetFileName(model)}, selected={plan.ContextSize}, maximum={plan.ModelMaximum}, file_bytes={plan.FileBytes}, shards={plan.ShardCount}, estimator={plan.ModelMiB}+{plan.ContextMiB}+{plan.ComputeMiB} MiB, reserve={plan.ReserveMiB}, required={plan.RequiredMiB} MiB, budget={plan.BudgetMiB} MiB, available={plan.AvailableMiB} MiB, manual_override={!plan.FitsBudget}");
            AudioDiagnostics.Log($"context selection: reason={plan.Selection}, max_gib={plan.Policy.MaximumGiB}, reserve_gib={plan.Policy.ReserveGiB}, safety_percent={plan.Policy.SafetyPercent}, additional_gib={plan.Policy.AdditionalGiB}");
            await server.StartAsync(model,runtimeProfile);
            selectedModelPath=model;loadedModelPath=model;UpdateModelSelectionPanel();SetLoadedModel(model);
            ModelSelectionPanel.ToolTip=model+"\n"+plan.Describe();
            SetThinkingPreference(server.SupportsThinking&&profile.ThinkingEnabled);ThinkingCheck.IsEnabled=server.SupportsThinking;
            ThinkingCheck.ToolTip=server.SupportsThinking?AppText.Pick("Включить внутреннее рассуждение модели","Enable model internal reasoning"):AppText.Pick("Шаблон модели не поддерживает enable_thinking","Model template does not support enable_thinking");
            SendButton.IsEnabled=true;SpeakButton.IsEnabled=true;SetModelPowerState(true);appPreferences.LastModelPath=model;SavePreferences();
        }
        catch(Exception x)
        {
            SpeakButton.IsEnabled=false;loadedModelPath=null;SetLoadedModel(null);SetModelPowerState(false);
            SetEngineStatus(AppText.Pick("Ошибка загрузки","Load error"));AudioDiagnostics.Log($"model load/context planning failed: {x}");
            BrainBoxDialog.Show(this,AppText.Pick("Загрузка модели","Model loading"),AppText.Pick("Не удалось загрузить модель","Failed to load model"),x.Message,BrainBoxDialogKind.Error);
        }
    }
    async void Unload_Click(object s,RoutedEventArgs e){SetModelPowerState(true,false);LoadButton.Content=AppText.Pick("Выгрузка…","Unloading…");await StopConversationAsync();await server.StopAsync();loadedModelPath=null;SetLoadedModel(null);SetThinkingPreference(false);ThinkingCheck.IsEnabled=false;SendButton.IsEnabled=false;SpeakButton.IsEnabled=false;SetModelPowerState(false);SetEngineStatus(AppText.EngineNotLoaded);}
    async void Send_Click(object s,RoutedEventArgs e)
    {
        var text=PromptBox.Text.Trim();if(text==""||loadedModelPath==null)return;
        if(gen!=null)
        {
            if(laboratorySupplements==null||laboratoryChat!=currentChat)return;
            PromptBox.Clear();var supplementMessage=new ChatMessage("user",text);laboratorySupplements.Add(supplementMessage);currentChat.Messages.Add(supplementMessage);SaveChats();RefreshChatList();UpdateCopyChatAvailability();AddMessage(AppText.UserSender,text,"#7899B7",true);SetVoiceStatus(AppText.Pick("Дополнение принято","Note added"));return;
        }
        tts.Stop();var thinking=ThinkingCheck.IsChecked==true;var activeChat=currentChat;var modelPathForResponse=loadedModelPath;var laboratoryRequest=laboratory.Enabled;PromptBox.Clear();generationCancellationReason=null;gen=new();laboratorySupplements=laboratoryRequest?new LaboratorySupplementQueue():null;laboratoryChat=laboratoryRequest?activeChat:null;UpdateGenerationExclusiveControls();SendButton.IsEnabled=laboratoryRequest;SendButton.Content=laboratoryRequest?AppText.Pick("Дополнить задание","Add note"):AppText.Pick("Отправить","Send");PromptBox.IsEnabled=true;StopButton.IsEnabled=true;ThinkingCheck.IsEnabled=false;SetChatControls(false);
        var userMessage=new ChatMessage("user",text);activeChat.Messages.Add(userMessage);if(activeChat.Messages.Count(x=>x.role=="user")==1&&AppText.IsDefaultChatTitle(activeChat.Title))activeChat.Title=text.Length<=36?text:text[..36]+"…";SaveChats();RefreshChatList();UpdateCopyChatAvailability();
        var answer=new StringBuilder();var speech=new StringBuilder();ChatResult? chatResult=null;AddMessage(AppText.UserSender,text,"#7899B7",true);modelText=laboratoryRequest?null:AddMessage(AppText.ModelSender,"","#B58BDD",false);
        var displayQueue=new ConcurrentQueue<string>();var displayed=new StringBuilder();
        var displayTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(75)};
        void FlushDisplay(){var changed=false;while(displayQueue.TryDequeue(out var chunk)){displayed.Append(chunk);changed=true;}if(changed&&modelText!=null){modelText.Text=ResponseTextNormalizer.ForDisplay(displayed.ToString(),appPreferences.ResponseProcessing);ConversationBox.ScrollToEnd();}}
        displayTimer.Tick+=(_,_)=>FlushDisplay();displayTimer.Start();
        try
        {
            var messages=laboratoryRequest?InstructionComposer.FullDevelopmentHistory(activeChat.Messages,HistoryCheck.IsChecked==true,chatStore.SystemInstructions,activeChat.Instructions):await server.BuildContextAsync(activeChat.Messages,HistoryCheck.IsChecked==true,chatStore.SystemInstructions,activeChat.Instructions,gen.Token);
            var speechEnabled=VoiceCheck.IsChecked==true;
            if(speechEnabled){try{tts.CleanResponseText=appPreferences.ResponseProcessing.CleanTextForSpeech;await tts.StartAsync(gen.Token);tts.BeginSpeech(gen.Token);}catch(Exception error){speechEnabled=false;VoiceCheck.IsChecked=false;tts.Stop();AudioDiagnostics.Log($"Lira startup failed: {error.Message}");BrainBoxDialog.Show(this,AppText.Pick("Озвучка","Voice"),AppText.Pick("Озвучка недоступна","Voice unavailable"),error.Message,BrainBoxDialogKind.Warning);}}
            if(laboratoryRequest)
            {
                SetVoiceStatus(laboratory.ThinkingStatus);var laboratoryResponse=await laboratory.RunAsync(messages,gen.Token,laboratorySupplements,HistoryCheck.IsChecked==true?activeChat.Messages:null,activeChat.Id,userMessage.Id);answer.Append(laboratoryResponse);modelText??=AddMessage(AppText.ModelSender,"","#B58BDD",false);displayQueue.Enqueue(laboratoryResponse);if(speechEnabled)speech.Append(laboratoryResponse);
            }
            else
            {
                var chatResponse=await server.ChatAsync(messages,thinking,t=>{answer.Append(t);displayQueue.Enqueue(t);if(speechEnabled){speech.Append(t);FlushSpeech(speech);}},isReasoning=>Dispatcher.BeginInvoke(()=>{if(gen!=null)SetVoiceStatus(isReasoning?AppText.StatusReasoning:AppText.StatusGenerating);},DispatcherPriority.Background),gen.Token);chatResult=chatResponse;
            }
            displayTimer.Stop();FlushDisplay();
            if(speechEnabled&&speech.Length>0)tts.EnqueueSentence(speech.ToString().Trim());
            if(speechEnabled)tts.CompleteSpeech();
            if(!laboratoryRequest&&chatResult is { HasContent:false } result&&modelText!=null)modelText.Text=result.FinishReason=="length"&&result.HadReasoning?AppText.Pick("[Ответ не сформирован: модель израсходовала лимит токенов на размышление.]","[No response produced: the model spent the token limit on thinking.]"):AppText.Pick("[Модель завершила генерацию без текстового ответа.]","[The model finished generation without a text response.]");
        }
        catch(LaboratoryGenerationLimitException x){displayTimer.Stop();FlushDisplay();tts.Stop();LaboratoryDiagnostics.Log($"request ended by generation limit: {x.Message}");if(modelText!=null)modelText.Text+=$" [{AppText.Pick("лимит","limit")}: {x.Message}]";}
        catch(HttpRequestException x){displayTimer.Stop();FlushDisplay();tts.Stop();LaboratoryDiagnostics.Log($"request ended by server/network error: {x}");if(modelText!=null)modelText.Text+=$" [{AppText.Pick("ошибка сервера","server error")}: {x.Message}]";}
        catch(TaskCanceledException x) when(gen?.IsCancellationRequested!=true){displayTimer.Stop();FlushDisplay();tts.Stop();if(laboratoryRequest)LaboratoryDiagnostics.Log($"request timed out without application cancellation: {x}");if(modelText!=null)modelText.Text+=AppText.Pick(" [тайм-аут запроса]"," [request timed out]");}
        catch(OperationCanceledException x){displayTimer.Stop();FlushDisplay();tts.Stop();var reason=generationCancellationReason??AppText.Pick("запрос отменён приложением","request cancelled by application");if(laboratoryRequest)LaboratoryDiagnostics.Log($"request cancelled: reason={reason}, exception={x.GetType().Name}");if(modelText!=null)modelText.Text+=$" [{reason}]";}
        catch(Exception x){displayTimer.Stop();FlushDisplay();tts.Stop();if(laboratoryRequest)LaboratoryDiagnostics.Log($"request failed: {x}");if(modelText!=null)modelText.Text+=$" [{AppText.Pick("ошибка","error")}: {x.Message}]";else if(laboratoryRequest)AddMessage(AppText.ModelSender,AppText.Pick("Выполнение остановлено. ","Execution stopped. ")+x.Message,"#E08A80",false);}
        finally{displayTimer.Stop();FlushDisplay();if(answer.Length>0){var responseMessage=new ChatMessage("assistant",answer.ToString());activeChat.Messages.Add(responseMessage);if(laboratoryRequest&&laboratory.LastUsage is { ModelResponses:>0 } labUsage){var identity=ModelIdentity.FromPath(IsOpenAiSource()?"openai:"+SelectedOpenAiModel():(loadedModelPath??"model"));activeChat.Measurements.Add(new ModelResponseMeasurement{MessageId=responseMessage.Id,ModelKey=identity.Key,ModelName=identity.Name,ModelSize=identity.Size,Quantization=identity.Quantization,InputTokens=labUsage.InputTokens,OutputTokens=labUsage.OutputTokens,ContextTokens=labUsage.InputTokens,ContextWindow=server.ContextSize,GenerationSeconds=labUsage.GenerationSeconds});}else if(chatResult is { HasContent:true }&&modelPathForResponse!=null){var identity=ModelIdentity.FromPath(modelPathForResponse);activeChat.Measurements.Add(new ModelResponseMeasurement{MessageId=responseMessage.Id,ModelKey=identity.Key,ModelName=identity.Name,ModelSize=identity.Size,Quantization=identity.Quantization,InputTokens=chatResult.PromptTokens,OutputTokens=chatResult.CompletionTokens,ContextTokens=chatResult.PromptTokens,ContextWindow=server.ContextSize,TimeToFirstTokenSeconds=chatResult.TimeToFirstToken?.TotalSeconds,GenerationSeconds=chatResult.GenerationDuration?.TotalSeconds});}SaveChats();}modelText=null;laboratorySupplements=null;laboratoryChat=null;gen.Dispose();gen=null;UpdateGenerationExclusiveControls();ThinkingCheck.IsEnabled=server.SupportsThinking;SendButton.Content=AppText.Pick("Отправить","Send");SendButton.IsEnabled=loadedModelPath!=null;PromptBox.IsEnabled=loadedModelPath!=null;StopButton.IsEnabled=tts.IsPlaybackActive;if(!conversation){SetChatControls(true);SetVoiceStatus(tts.IsPlaybackActive?AppText.StatusSpeaking:IdleStatus());}generationDone?.TrySetResult();}
    }
    void PromptBox_PreviewKeyDown(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key!=Key.Enter||Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))return;e.Handled=true;if(SendButton.IsEnabled&&!string.IsNullOrWhiteSpace(PromptBox.Text))Send_Click(SendButton,new RoutedEventArgs());}
    void FlushSpeech(StringBuilder speech){while(ResponseTextNormalizer.TryTakeSpeechSegment(speech,out var segment))tts.EnqueueSentence(segment);}
    Emoji.Wpf.RichTextBox AddMessage(string sender,string text,string senderColor,bool fromUser,string? tokenSummary=null)
    {
        var chatFont=(System.Windows.Media.FontFamily)FindResource("ChatFont");
        var label=new TextBlock{Text=sender,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString(fromUser?"#78B6D5":loadedModelPath!=null?senderColor:"#A0A0A0")!,FontFamily=chatFont,FontWeight=FontWeights.SemiBold,FontSize=14,Margin=new Thickness(0,0,0,3)};
        var body=new Emoji.Wpf.RichTextBox{Text=text,IsReadOnly=true,AcceptsReturn=true,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#C8C8C8")!,Background=System.Windows.Media.Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),FontFamily=chatFont,FontSize=16,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};body.Document.LineHeight=17.4;
        var menu=new System.Windows.Controls.ContextMenu();var copy=new System.Windows.Controls.MenuItem{Header=AppText.Pick("Копировать сообщение","Copy message")};copy.Click+=(_,_)=>System.Windows.Clipboard.SetText(body.Text);menu.Items.Add(copy);body.ContextMenu=menu;
        var header=new Grid{Margin=new Thickness(0,0,0,3)};label.Margin=new Thickness(0);header.Children.Add(label);
        var copyButton=new System.Windows.Controls.Button{Content=AppText.Pick("⧉  Копировать","⧉  Copy"),Height=24,MinWidth=82,Padding=new Thickness(8,1,8,1),FontSize=11,ToolTip=AppText.Pick("Копировать сообщение","Copy message"),Style=(Style)FindResource("QuietButton")};copyButton.Click+=(_,_)=>CopyToClipboard(body.Text);
        var footer=new Grid{Margin=new Thickness(0,7,0,0)};footer.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});footer.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var tokenInfo=new TextBlock{Text=tokenSummary??string.Empty,Foreground=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString("#7E8B90")!,FontSize=10,VerticalAlignment=VerticalAlignment.Center};footer.Children.Add(tokenInfo);Grid.SetColumn(copyButton,1);footer.Children.Add(copyButton);body.Tag=tokenInfo;
        var panel=new Grid();panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});panel.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Grid.SetRow(header,0);Grid.SetRow(body,1);Grid.SetRow(footer,2);panel.Children.Add(header);panel.Children.Add(body);panel.Children.Add(footer);
        var card=new Border{Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString(fromUser?"#18181F":"#09090D")!,BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(5),Padding=new Thickness(10,7,10,8),MaxWidth=GetMessageCardMaxWidth(),Child=panel,HorizontalAlignment=fromUser?System.Windows.HorizontalAlignment.Right:System.Windows.HorizontalAlignment.Left};
        ConversationBox.Document.Blocks.Add(new BlockUIContainer(card){Margin=new Thickness(0,0,0,15)});ConversationBox.ScrollToEnd();return body;
    }
    void Stop_Click(object s,RoutedEventArgs e){if(conversation)stopCurrentConversationResponse=true;tts.Stop();if(gen!=null){generationCancellationReason=AppText.Pick("остановлено пользователем","stopped by user");gen.Cancel();}laboratory.StopProcesses();} void Clear_Click(object s,RoutedEventArgs e){if(gen!=null||conversation)return;currentChat.Messages.Clear();SaveChats();ConversationBox.Document.Blocks.Clear();UpdateCopyChatAvailability();}
    void SetEngineStatus(string text)=>LoadButton.ToolTip=text;
    string IdleStatus()=>loadedModelPath==null?AppText.StatusNoModel:laboratory.Enabled?AppText.StatusWaitingTask:AppText.StatusReady;
    void SetVoiceStatus(string text)
    {
        var display=AppText.TranslateStatus(text);
        var (background,border,dot,foreground)=display switch
        {
            "Нет модели" or "No model" => ("#1E1E26","#383643","#666666","#909090"),
            "Жду задание" or "Waiting for task" => ("#24232D","#574D61","#D4B764","#E0CA82"),
            "Ожидание" or "Idle" => ("#1E1E26","#403E4D","#777777","#A8A8A8"),
            "Модель планирует действие" or "Model is planning an action" => ("#24232D","#574D61","#D4B764","#E0CA82"),
            _ when display.EndsWith(" думает",StringComparison.Ordinal)||display.EndsWith(" thinking",StringComparison.Ordinal) => ("#25212E","#665176","#A181B7","#D8C7E4"),
            _ when display.StartsWith("Работа с файлами",StringComparison.Ordinal)||display.StartsWith("Разработка:",StringComparison.Ordinal)||display.StartsWith("Dev:",StringComparison.Ordinal)||display.StartsWith("Working with files",StringComparison.Ordinal) => ("#24232D","#574D61","#D4B764","#E0CA82"),
            "Вы говорите" or "Запись" or "Speaking" or "Recording" => ("#19272D","#4A788A","#78BCD3","#CBE5EE"),
            "Слушаю" or "Listening" => ("#182329","#3F6878","#70A9BC","#C2DCE5"),
            "Распознавание" or "Recognizing" => ("#1A252C","#476F82","#75AFC6","#C7DFE8"),
            "Модель размышляет" or "Model is thinking" => ("#25212E","#665176","#A181B7","#D8C7E4"),
            "Ксения отвечает" or "Генерирует ответ" or "Generating response" => ("#1F2029","#555B78","#8B91BE","#CBCDE3"),
            "Озвучивает ответ" or "Speaking response" => ("#292234","#76538A","#B487CF","#E0C9EB"),
            "Пусто" or "Empty" => ("#262626","#555555","#8A8A8A","#C8C8C8"),
            _ when display.StartsWith("Ошибка",StringComparison.Ordinal)||display.StartsWith("Error",StringComparison.Ordinal) => ("#2A2026","#75464A","#C47379","#E0BFC1"),
            _ => ("#1D2725","#476252","#70A383","#C5D7CB")
        };
        var converter=new BrushConverter();
        VoiceStatus.Text=display;VoiceStatusBorder.Background=(System.Windows.Media.Brush)converter.ConvertFromString(background)!;VoiceStatusBorder.BorderBrush=(System.Windows.Media.Brush)converter.ConvertFromString(border)!;VoiceStatusDot.Fill=(System.Windows.Media.Brush)converter.ConvertFromString(dot)!;VoiceStatus.Foreground=(System.Windows.Media.Brush)converter.ConvertFromString(foreground)!;
    }
    void SetConversationButton(bool active){SpeakButton.Content=active?AppText.Pick("Завершить разговор","End conversation"):AppText.Pick("Начать разговор","Start conversation");SpeakButton.Style=(Style)FindResource(active?"ConversationActiveButtonStyle":"ConversationIdleButtonStyle");}
    async Task StopConversationAsync(){if(!conversation)return;conversation=false;conversationCancel?.Cancel();whisper.Cancel();tts.Stop();tts.ResponseCueEnabled=false;gen?.Cancel();var task=conversationTask;if(task!=null)try{await task;}catch(OperationCanceledException){}}
    async void Conversation_Click(object s,RoutedEventArgs e){if(conversation){await StopConversationAsync();SetConversationButton(false);SetVoiceStatus(loadedModelPath==null?AppText.StatusNoModel:AppText.StatusReady);return;}if(loadedModelPath==null)return;stopCurrentConversationResponse=false;conversation=true;tts.ResponseCueEnabled=true;SetChatControls(false);VoiceCheck.IsChecked=true;SetConversationButton(true);conversationCancel=new();conversationTask=ConversationLoopAsync(conversationCancel.Token);await conversationTask;}
    Task? conversationTask;
    async Task ConversationLoopAsync(CancellationToken token){var announceListening=true;var stoppedForAudio=false;try{whisper.BeginConversationAudio();while(!token.IsCancellationRequested&&loadedModelPath!=null){SetVoiceStatus(AppText.StatusListening);if(announceListening)await audioCues.PlayAsync(AudioCue.Listening,token);var wav=await whisper.RecordUntilSilenceAsync(TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(30),token,s=>Dispatcher.Invoke(()=>SetVoiceStatus(s)));if(wav==null||loadedModelPath==null){announceListening=false;continue;}SetVoiceStatus(AppText.StatusCheckingSpeech);var text=await Task.Run(()=>whisper.StopAndTranscribeAsync(wav,token),token);if(string.IsNullOrWhiteSpace(text)||loadedModelPath==null){AudioDiagnostics.Log("voice segment discarded before conversation send");announceListening=false;continue;}SetVoiceStatus(AppText.StatusRecognized);await audioCues.PlayAsync(AudioCue.Recognizing,token);PromptBox.Text=text;generationDone=new(TaskCreationOptions.RunContinuationsAsynchronously);SetVoiceStatus(AppText.StatusGenerating);await audioCues.PlayAsync(AudioCue.Generating,token);if(loadedModelPath==null)break;Send_Click(this,new RoutedEventArgs());await generationDone.Task;generationDone=null;await tts.FinishSpeechAsync();token.ThrowIfCancellationRequested();if(!tts.SpeechWasPlayed&&!stopCurrentConversationResponse){AudioDiagnostics.Log("voice conversation stopped: response produced no playable TTS audio");stoppedForAudio=true;break;}if(stopCurrentConversationResponse)AudioDiagnostics.Log("current voice response stopped; conversation returns to listening");stopCurrentConversationResponse=false;await Task.Delay(TimeSpan.FromMilliseconds(850),token);announceListening=true;}}catch(OperationCanceledException){}catch(Exception x){SetVoiceStatus(AppText.Pick("Ошибка голосового режима","Voice mode error"));BrainBoxDialog.Show(this,AppText.Pick("Голосовой режим","Voice mode"),AppText.Pick("Ошибка голосового режима","Voice mode error"),x.Message,BrainBoxDialogKind.Error);}finally{whisper.EndConversationAudio();conversation=false;stopCurrentConversationResponse=false;tts.ResponseCueEnabled=false;SetChatControls(true);SetConversationButton(false);conversationCancel?.Dispose();conversationCancel=null;if(!closing)SetVoiceStatus(loadedModelPath==null?AppText.StatusNoModel:stoppedForAudio?AppText.Pick("Озвучивание прервано","Speech interrupted"):AppText.StatusReady);}}
    void SpeakDown_Click(object s,MouseButtonEventArgs e){if(recording)return;try{tts.Stop();recordingFile=whisper.StartRecording();recording=true;UpdateSpeechSettingsAvailability();SpeakButton.CaptureMouse();SetVoiceStatus(AppText.StatusRecording);e.Handled=true;}catch(Exception x){SetVoiceStatus(AppText.Pick("Ошибка микрофона","Microphone error"));BrainBoxDialog.Show(this,AppText.Pick("Микрофон","Microphone"),AppText.Pick("Не удалось начать запись","Failed to start recording"),x.Message,BrainBoxDialogKind.Error);}}
    async void SpeakUp_Click(object s,MouseButtonEventArgs e){if(recording){SpeakButton.ReleaseMouseCapture();await FinishRecordingAsync();e.Handled=true;}}
    async void SpeakLostCapture(object s,System.Windows.Input.MouseEventArgs e){if(recording)await FinishRecordingAsync();}
    async Task FinishRecordingAsync(){if(!recording||recordingFile==null)return;recording=false;UpdateSpeechSettingsAvailability();var file=recordingFile;recordingFile=null;SetVoiceStatus(AppText.StatusRecognizing);try{using var c=new CancellationTokenSource(TimeSpan.FromMinutes(2));var text=await Task.Run(()=>whisper.StopAndTranscribeAsync(file,c.Token));if(!string.IsNullOrWhiteSpace(text)){PromptBox.Text=text;SetVoiceStatus(AppText.StatusReady);Send_Click(this,new RoutedEventArgs());}else SetVoiceStatus(AppText.StatusEmpty);}catch(Exception x){SetVoiceStatus(AppText.Pick("Ошибка распознавания","Recognition error"));try{File.Delete(file);}catch{}BrainBoxDialog.Show(this,"Whisper",AppText.Pick("Ошибка распознавания","Recognition error"),x.Message,BrainBoxDialogKind.Error);}}
    void Window_StateChanged(object? s,EventArgs e){if(WindowState!=WindowState.Minimized)lastNonMinimizedState=WindowState;if(!closing&&WindowState==WindowState.Minimized){Hide();ShowInTaskbar=false;}}
    void MainMinimize_Click(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void MainMaximize_Click(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void MainClose_Click(object s,RoutedEventArgs e)=>Close();
    public void RestoreFromTray(){Show();ShowInTaskbar=true;WindowState=lastNonMinimizedState;Activate();Topmost=true;Topmost=false;Focus();}
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e){try{CaptureInternalLayout();windowPlacement.Save(this,WindowState==WindowState.Minimized?lastNonMinimizedState==WindowState.Maximized:null);}catch{}closing=true;conversationCancel?.Cancel();gen?.Cancel();whisper.Cancel();tts.Stop();tts.DisposeAsync().AsTask().GetAwaiter().GetResult();server.StopAsync().GetAwaiter().GetResult();tray.Visible=false;tray.Dispose();base.OnClosing(e);}
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd,int attr,ref int value,int size);void SetDarkTitleBar(){var h=new WindowInteropHelper(this).Handle;var v=1;DwmSetWindowAttribute(h,20,ref v,sizeof(int));}
}
