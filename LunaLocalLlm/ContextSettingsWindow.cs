using System.Windows;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using StackPanel=System.Windows.Controls.StackPanel;
using TextBlock=System.Windows.Controls.TextBlock;
using ScrollViewer=System.Windows.Controls.ScrollViewer;
using DockPanel=System.Windows.Controls.DockPanel;
using TextBox=System.Windows.Controls.TextBox;

namespace LunaLocalLlm;

internal sealed class ContextSettingsWindow : Window
{
    internal string? SelectedAction {get;private set;}
    internal bool InspectorEnabled=>inspector.IsChecked==true;
    internal AgentModuleSettings Modules {get;private set;}
    readonly CheckBox inspector=new(){Content="Context Inspector",Margin=new Thickness(0,5,0,4)};
    public ContextSettingsWindow(bool inspect,AgentModuleSettings? modules=null)
    {
        modules??=new();
        Modules=new(){InitialAnalysis=modules.InitialAnalysis,PeriodicAnalysis=modules.PeriodicAnalysis,AnalysisInterval=modules.AnalysisInterval,TaskObservation=modules.TaskObservation,ToolRecovery=modules.ToolRecovery,EvidenceObservation=modules.EvidenceObservation};
        Title="Контекст и диагностика";Width=490;Height=570;MinWidth=400;MinHeight=400;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel{Margin=new Thickness(18,12,18,14)};Content=root;
        var footer=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
        DockPanel.SetDock(footer,System.Windows.Controls.Dock.Bottom);root.Children.Add(footer);
        var cancel=new Button{Content="Отмена",MinWidth=85,Margin=new Thickness(4)};cancel.Click+=(_,_)=>Close();footer.Children.Add(cancel);
        var save=new Button{Content="Готово",MinWidth=85,Margin=new Thickness(4)};save.Click+=(_,_)=>{SelectedAction="save";DialogResult=true;};footer.Children.Add(save);
        var body=new StackPanel();root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto});
        void Heading(string text)=>body.Children.Add(new TextBlock{Text=text,FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=BrainBoxAuxiliaryTheme.Color("#B38DDD"),Margin=new Thickness(0,10,0,5)});
        void Description(string text)=>body.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),Foreground=BrainBoxAuxiliaryTheme.Color("#BEBEBE")});
        void Action(string title,string key)
        {
            var button=new Button{Content=title,HorizontalAlignment=System.Windows.HorizontalAlignment.Stretch,Margin=new Thickness(0,3,0,3)};
            button.Click+=(_,_)=>{SelectedAction=key;DialogResult=true;};body.Children.Add(button);
        }
        Heading("Режим работы");Description("Модульный агент · Full History. Первоначальный и периодический анализ настраиваются отдельно.");
        Heading("Модули агента");
        CheckBox Option(string label,bool value,Action<bool> change)
        {
            var box=new CheckBox{Content=label,IsChecked=value,Margin=new Thickness(0,4,0,4)};
            box.Checked+=(_,_)=>change(true);box.Unchecked+=(_,_)=>change(false);
            body.Children.Add(box);return box;
        }
        Option("Первоначальный анализ",Modules.InitialAnalysis,v=>Modules.InitialAnalysis=v);
        var periodic=Option("Периодический анализ",Modules.PeriodicAnalysis,v=>Modules.PeriodicAnalysis=v);
        var interval=new TextBox{Text=Modules.AnalysisInterval.ToString(),IsEnabled=Modules.PeriodicAnalysis,Margin=new Thickness(0,3,0,5)};
        body.Children.Add(new TextBlock{Text="Интервал групп вызовов"});body.Children.Add(interval);
        periodic.Checked+=(_,_)=>interval.IsEnabled=true;periodic.Unchecked+=(_,_)=>interval.IsEnabled=false;
        interval.TextChanged+=(_,_)=>{if(int.TryParse(interval.Text,out int n)&&n>=1&&n<=1000)Modules.AnalysisInterval=n;};
        Option("Наблюдение выполнения задачи",Modules.TaskObservation,v=>Modules.TaskObservation=v);
        Option("Восстановление обрыва генерации",Modules.ToolRecovery,v=>Modules.ToolRecovery=v);
        Option("Сбор подтверждённых фактов",Modules.EvidenceObservation,v=>Modules.EvidenceObservation=v);
        Heading("Диагностика");inspector.IsChecked=inspect;body.Children.Add(inspector);
        Description("Сохраняет фактические запросы и ответы в папке диагностики.");
        Action("Открыть папку контекста","folder");Action("Очистить снимки","clear");
        Heading("Общие параметры");Action("Лимиты агента","limits");Action("Обновить паспорт окружения","environment");
        BrainBoxAuxiliaryTheme.Apply(this,true);
    }
}

