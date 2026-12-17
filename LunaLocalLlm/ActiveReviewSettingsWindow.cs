using System.Windows;
using CheckBox=System.Windows.Controls.CheckBox;
using TextBox=System.Windows.Controls.TextBox;
using TextBlock=System.Windows.Controls.TextBlock;
using StackPanel=System.Windows.Controls.StackPanel;
using Button=System.Windows.Controls.Button;

namespace LunaLocalLlm;

public sealed class ActiveReviewSettingsWindow : Window
{
    public ActiveReviewOptions Options {get;private set;}
    public ActiveReviewSettingsWindow(ActiveReviewOptions options,bool fixedEnabled=false)
    {
        Options=options.Normalize();
        Title="Active Memory Review";Width=390;Height=255;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel{Margin=new Thickness(16)};
        var enabled=new CheckBox{Content="Периодический самоанализ",IsChecked=Options.Enabled,IsEnabled=!fixedEnabled};
        var interval=new TextBox{Text=Options.Interval.ToString(),Width=90,HorizontalAlignment=System.Windows.HorizontalAlignment.Left};
        panel.Children.Add(enabled);
        panel.Children.Add(new TextBlock{Text="Интервал рабочих операций",Margin=new Thickness(0,12,0,3)});
        panel.Children.Add(interval);
        var save=new Button{Content="Сохранить",Margin=new Thickness(0,12,0,0),HorizontalAlignment=System.Windows.HorizontalAlignment.Right};
        save.Click+=(_,_)=>{
            if(!int.TryParse(interval.Text,out int n)||n<1||n>100){BrainBoxDialog.Show(this,Title,"Проверьте интервал","Укажите интервал от 1 до 100.",BrainBoxDialogKind.Warning);return;}
            Options=new(enabled.IsChecked==true,n);DialogResult=true;
        };
        panel.Children.Add(save);Content=panel;BrainBoxAuxiliaryTheme.Apply(this);
    }
}
