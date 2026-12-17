using System.Windows;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using StackPanel=System.Windows.Controls.StackPanel;
using TextBlock=System.Windows.Controls.TextBlock;
using ScrollViewer=System.Windows.Controls.ScrollViewer;
using DockPanel=System.Windows.Controls.DockPanel;

namespace LunaLocalLlm;

internal sealed class ContextSettingsWindow : Window
{
    internal string? SelectedAction {get;private set;}
    internal bool InspectorEnabled=>inspector.IsChecked==true;
    readonly CheckBox inspector=new(){Content="Context Inspector",Margin=new Thickness(0,5,0,4)};
    public ContextSettingsWindow(AgentContextMode mode,bool inspect)
    {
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
        Heading("Выбранный режим");
        Description(mode switch{
            AgentContextMode.EvidenceBasedMemory=>"Подтверждённые факты из результатов операций, гипотезы и намерения модели.",
            AgentContextMode.Compacted=>"Последние действия и краткая память о предыдущих.",
            AgentContextMode.FullHistory=>"Вся история задачи до заполнения контекстного окна.",
            AgentContextMode.AdaptiveMemory=>"Периодически обновляемая рабочая память.",
            AgentContextMode.ActiveMemory=>"Модель самостоятельно ведёт записную книжку и ищет в истории.",
            AgentContextMode.ProjectStateMemory=>"Исходное и текущее состояние проекта.",
            AgentContextMode.StructuredStateMemory=>"Рабочая память по разделам и изменениям состояния.",
            _=>"Настраиваемая стратегия контекста и модули памяти."});
        if(mode==AgentContextMode.EvidenceBasedMemory){inspector.IsChecked=true;inspector.IsEnabled=false;Action("Интервал анализа","evidence");}
        if(mode==AgentContextMode.AdaptiveMemory){Action("Параметры Adaptive Memory","adaptive");Action("Пересмотреть память","review");Action("Редакции памяти","revisions");}
        if(mode==AgentContextMode.ActiveMemory){Action("Параметры самоанализа","active");}
        if(mode==AgentContextMode.ReflectiveAgent)Action("Настроить модули памяти","modules");
        Heading("Диагностика");inspector.IsChecked=mode==AgentContextMode.EvidenceBasedMemory||inspect;body.Children.Add(inspector);
        Description("Сохраняет фактические запросы и ответы в папке диагностики.");
        Action("Открыть папку контекста","folder");Action("Очистить снимки","clear");
        Heading("Общие параметры");Action("Лимиты агента","limits");Action("Обновить паспорт окружения","environment");
        BrainBoxAuxiliaryTheme.Apply(this,true);
    }
}

