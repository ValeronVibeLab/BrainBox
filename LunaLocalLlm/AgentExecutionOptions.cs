using System.Windows;
using System.Windows.Controls;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace LunaLocalLlm;

public sealed record AgentExecutionOptions(int MaxIterations=100,int MaxSeconds=1800,int MaxRepeats=12,int PreparationTimeoutSeconds=30);

public sealed class AgentExecutionWindow : Window
{
    readonly TextBox iterations=new(),seconds=new(),repeats=new(),preparation=new();
    public AgentExecutionOptions Options {get;private set;}
    public AgentExecutionWindow(AgentExecutionOptions options)
    {
        Options=options;Title="Лимиты агента";Width=420;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;
        var panel=new StackPanel{Margin=new Thickness(18)};Content=panel;
        void Field(string label,TextBox box,int value){panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,8,0,3)});box.Text=value.ToString();panel.Children.Add(box);}
        Field("Рабочие итерации (0 — без лимита)",iterations,options.MaxIterations);
        Field("Время задачи, секунд (0 — без лимита)",seconds,options.MaxSeconds);
        Field("Повторения (0 — без лимита, минимум 4)",repeats,options.MaxRepeats);
        Field("Тайм-аут подготовки запроса, секунд",preparation,options.PreparationTimeoutSeconds);
        var save=new Button{Content="Сохранить",Margin=new Thickness(0,14,0,0),Padding=new Thickness(8,5,8,5)};
        save.Click+=(_,_)=>{
            if(!int.TryParse(iterations.Text,out int i)||i<0||!int.TryParse(seconds.Text,out int s)||s<0||s>86400||!int.TryParse(repeats.Text,out int r)||r!=0&&r<4||!int.TryParse(preparation.Text,out int p)||p<1||p>600)
            {BrainBoxDialog.Show(this,Title,"Проверьте параметры","Проверьте значения лимитов.",BrainBoxDialogKind.Warning);return;}
            Options=new(i,s,r,p);DialogResult=true;
        };panel.Children.Add(save);BrainBoxAuxiliaryTheme.Apply(this);
    }
}

