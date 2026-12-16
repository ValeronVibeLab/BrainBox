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
        Title="Модули памяти и агента";Width=620;Height=740;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var body=new StackPanel{Margin=new Thickness(18)};
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=body};Content=scroll;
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
        var save=new Button{Content="Сохранить",Margin=new Thickness(0,14,0,0),HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
        save.Click+=(_,_)=>Save();body.Children.Add(save);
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
