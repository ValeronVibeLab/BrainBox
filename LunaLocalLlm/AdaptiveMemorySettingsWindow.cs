using System.Windows;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using TextBlock = System.Windows.Controls.TextBlock;
using Button = System.Windows.Controls.Button;
using StackPanel = System.Windows.Controls.StackPanel;

namespace LunaLocalLlm;

public sealed class AdaptiveMemorySettingsWindow : Window
{
    readonly CheckBox enabled=new(){Content="Включить экспериментальный режим"};
    readonly TextBox period=new(){Width=100};
    readonly TextBox budget=new(){Width=100};
    public AdaptiveMemoryOptions Options {get; private set;}
    public AdaptiveMemorySettingsWindow(AdaptiveMemoryOptions options)
    {
        Options=options.Normalize();
        Title="Adaptive Memory";Width=390;Height=300;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel{Margin=new Thickness(16)};
        enabled.IsChecked=Options.Enabled;period.Text=Options.Period.ToString();budget.Text=Options.Budget.ToString();
        
        panel.Children.Add(new TextBlock{Text="Период (групп вызовов)",Margin=new Thickness(0,10,0,2)});
        panel.Children.Add(period);
        panel.Children.Add(new TextBlock{Text="Бюджет памяти (токенов)",Margin=new Thickness(0,8,0,2)});
        panel.Children.Add(budget);
        var save=new Button{Content="Сохранить",Margin=new Thickness(0,12,0,0),HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
        save.Click+=(_,_)=>{
            if(!int.TryParse(period.Text,out var p)||p<1||p>100||!int.TryParse(budget.Text,out var b)||b<256||b>32768)
            {BrainBoxDialog.Show(this,Title,"Проверьте параметры","Период 1–100, бюджет 256–32768.",BrainBoxDialogKind.Warning);return;}
            Options=new(true,p,b);DialogResult=true;
        };
        panel.Children.Add(save);Content=panel;BrainBoxAuxiliaryTheme.Apply(this);
    }
}


