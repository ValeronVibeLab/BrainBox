using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBlock = System.Windows.Controls.TextBlock;
using ScrollViewer = System.Windows.Controls.ScrollViewer;
using Button = System.Windows.Controls.Button;

namespace LunaLocalLlm;

public sealed class MemoryModulesWindow : Window
{
    public MemoryModuleOptions Options {get;private set;}
    readonly Dictionary<string,CheckBox> boxes=[];
    readonly ComboBox strategy=new();
    readonly TextBox interval=new(){Width=70};
    readonly TextBox recent=new(){Width=70};
    readonly TextBlock errors=new(){Foreground=System.Windows.Media.Brushes.OrangeRed,TextWrapping=TextWrapping.Wrap};
    public MemoryModulesWindow(MemoryModuleOptions options)
    {
        Options=JsonSerializer.Deserialize<MemoryModuleOptions>(JsonSerializer.Serialize(options))??new();
        Title="BrainBox — Модули памяти";Width=670;Height=760;MinWidth=520;MinHeight=480;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;WindowStyle=WindowStyle.None;ShowInTaskbar=false;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this,new System.Windows.Shell.WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        Background=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#17171E")!;
        Foreground=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#C8C8C8")!;
        if(System.Windows.Application.Current.MainWindow is MainWindow main){Resources=main.CreateDialogResources();FontFamily=main.FontFamily;}
        var frame=new Border{Background=Background,BorderBrush=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#44424F")!,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7)};
        var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(46)});layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(56)});frame.Child=layout;Content=frame;
        var header=new Grid{Background=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#111116")!};header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});header.MouseLeftButtonDown+=(_,_)=>DragMove();
        header.Children.Add(new TextBlock{Text="BrainBox  ·  Модули памяти",FontSize=17,FontWeight=FontWeights.SemiBold,Foreground=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(18,0,0,0)});
        var close=new Button{Content="×",Width=38,Height=30,Margin=new Thickness(0,0,10,0)};close.Click+=(_,_)=>Close();Grid.SetColumn(close,1);header.Children.Add(close);layout.Children.Add(header);
        var body=new StackPanel{Margin=new Thickness(20,12,20,16)};
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=body};Grid.SetRow(scroll,1);layout.Children.Add(scroll);
        body.Children.Add(new TextBlock{Text="Зависимости: поиск → архив; разделы → рабочая память; состояния → разделы; самоанализ → рабочая память и первоначальный анализ; автоматическое завершение → критерии и проверка результатов.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)});
        body.Children.Add(new TextBlock{Text="Стратегия контекста",FontSize=17,Margin=new Thickness(0,0,0,8)});
        foreach(var value in Enum.GetValues<ContextStrategy>())strategy.Items.Add(value);
        strategy.SelectedItem=Options.Context;body.Children.Add(strategy);
        AddNumber(body,"Последние N итераций",recent,Options.RecentIterations);
        AddNumber(body,"Интервал анализа",interval,Options.AnalysisInterval);
        AddSection(body,"История и рабочая память");
        Add(body,"HistoryArchive",Options.HistoryArchive,"Архив полной истории","Сохраняет сообщения, вызовы и полные результаты для проверки и поиска.");
        Add(body,"HistorySearch",Options.HistorySearch,"Поиск по истории","Находит предыдущие операции и возвращает их результаты по запросу модели.");
        Add(body,"WorkingMemory",Options.WorkingMemory,"Рабочая память","Позволяет модели читать и изменять сведения, необходимые для продолжения задачи.");
        Add(body,"StructuredMemory",Options.StructuredMemory,"Разделы памяти","Группирует сведения по назначению в едином хранилище.");
        Add(body,"StateTracking",Options.StateTracking,"Исходное и текущее состояние","Помогает отличать первоначальные сведения от изменений в ходе работы.");
        AddSection(body,"Анализ и управление задачей");
        Add(body,"InitialAnalysis",Options.InitialAnalysis,"Первоначальный анализ","Модель формирует рабочее представление перед первым действием.");
        Add(body,"PeriodicAnalysis",Options.PeriodicAnalysis,"Периодический анализ","После заданного числа рабочих итераций обновляет рабочее представление.");
        Add(body,"AnalysisAfterError",Options.AnalysisAfterError,"Анализ после ошибки","Запускает пересмотр после неудачной рабочей операции.");
        Add(body,"AnalysisOnRepetition",Options.AnalysisOnRepetition,"Анализ при повторении","Пересматривает действия, когда обнаружен повтор без продвижения.");
        Add(body,"AnalysisBeforeCompletion",Options.AnalysisBeforeCompletion,"Анализ перед ответом","Проверяет состояние задачи перед итоговым ответом.");
        Add(body,"TaskProgress",Options.TaskProgress,"Прогресс задачи","Хранит подзадачи, их состояние и проверенные результаты.");
        Add(body,"CompletionCriteria",Options.CompletionCriteria,"Критерии завершения","Хранит условия, по которым модель оценивает выполнение задачи.");
        Add(body,"VerifyEvidence",Options.VerifyEvidence,"Проверка результатов","Проверяет ссылки критериев на успешно выполненные операции.");
        Add(body,"AutomaticCompletion",Options.AutomaticCompletion,"Автоматическое завершение","Завершает цикл после подтверждения всех обязательных критериев.");
        Add(body,"RepetitionControl",Options.RepetitionControl,"Обнаружение повторений","Отмечает повторные вызовы и результаты для диагностики.");
        Add(body,"ContextInspector",Options.ContextInspector,"Context Inspector","Записывает точные запросы и ответы модели в диагностический архив.");
        AddSection(body,"Разделы рабочей памяти");
        foreach(var item in Options.Sections.OrderBy(x=>x.Key))Add(body,"section:"+item.Key,item.Value,item.Key,SectionDescription(item.Key));
        body.Children.Add(errors);
        var footer=new Border{BorderBrush=(System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#30303A")!,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(16,8,16,8)};
        var actions=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
        var reset=new Button{Content="Сбросить к значениям по умолчанию",Margin=new Thickness(0,0,8,0)};reset.Click+=(_,_)=>ResetToDefaults();actions.Children.Add(reset);
        var cancel=new Button{Content="Отмена",Margin=new Thickness(0,0,8,0)};cancel.Click+=(_,_)=>Close();actions.Children.Add(cancel);
        var save=new Button{Content="Сохранить",MinWidth=108};save.Click+=(_,_)=>Save();actions.Children.Add(save);
        footer.Child=actions;Grid.SetRow(footer,2);layout.Children.Add(footer);
    }
    static void AddSection(Panel panel,string title)=>panel.Children.Add(new TextBlock{Text=title,FontSize=16,Margin=new Thickness(0,18,0,7)});
    static void AddNumber(Panel panel,string title,TextBox input,int value){panel.Children.Add(new TextBlock{Text=title,Margin=new Thickness(0,9,0,3)});input.Text=value.ToString();panel.Children.Add(input);}
    void Add(Panel panel,string key,bool value,string label,string description)
    {
        var box=new CheckBox{Content=label,IsChecked=value,Margin=new Thickness(0,4,0,4),ToolTip=description};
        ToolTipService.SetInitialShowDelay(box,1000);
        boxes[key]=box;panel.Children.Add(box);
    }
    static string SectionDescription(string key)=>key switch
    {
        "Knowledge"=>"Подтверждённые сведения и выводы, полезные для следующих действий.",
        "Project"=>"Назначение проекта, компоненты и связи между ними.",
        "Filesystem"=>"Известные пути и назначение значимых файлов.",
        "Environment"=>"Рабочее окружение, интерпретаторы и ограничения.",
        "Tools"=>"Проверенные способы использования доступных инструментов.",
        "Dependencies"=>"Заявленные и фактически обнаруженные зависимости.",
        "Progress"=>"Подзадачи, их статусы и результаты.",
        "Experience"=>"Успешные и неудачные подходы с условиями применения.",
        "Completion Criteria"=>"Условия завершения и подтверждающие результаты.",
        "Next Action"=>"Ближайшее действие и его ожидаемый результат.",
        _=>"Дополнительные сведения, которые модель решила сохранить."
    };
    void ResetToDefaults()
    {
        var defaults=new MemoryModuleOptions();
        strategy.SelectedItem=defaults.Context;
        recent.Text=defaults.RecentIterations.ToString();
        interval.Text=defaults.AnalysisInterval.ToString();
        foreach(var property in typeof(MemoryModuleOptions).GetProperties().Where(p=>p.PropertyType==typeof(bool)))
            boxes[property.Name].IsChecked=(bool)property.GetValue(defaults)!;
        foreach(var section in defaults.Sections)boxes["section:"+section.Key].IsChecked=section.Value;
        errors.Text="Значения по умолчанию восстановлены. Нажмите «Сохранить», чтобы применить их к следующей задаче.";
    }
    void Save()
    {
        if(!int.TryParse(interval.Text,out int intervalValue)||!int.TryParse(recent.Text,out int recentValue)){errors.Text="Укажите числовые интервалы.";return;}
        var next=new MemoryModuleOptions{Context=(ContextStrategy)strategy.SelectedItem!,RecentIterations=recentValue,AnalysisInterval=intervalValue};
        foreach(var property in typeof(MemoryModuleOptions).GetProperties().Where(p=>p.PropertyType==typeof(bool)))
            property.SetValue(next,boxes[property.Name].IsChecked==true);
        next.Sections=Options.Sections.Keys.ToDictionary(k=>k,k=>boxes["section:"+k].IsChecked==true,StringComparer.OrdinalIgnoreCase);
        var issues=next.Validate();if(issues.Count>0){errors.Text=string.Join("\n",issues);return;}
        Options=next;DialogResult=true;
    }
}
