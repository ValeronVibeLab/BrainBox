using System.IO;
using System.Text.Json;
using System.Windows;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using Grid = System.Windows.Controls.Grid;
using StackPanel = System.Windows.Controls.StackPanel;
using DockPanel = System.Windows.Controls.DockPanel;
using TextBlock = System.Windows.Controls.TextBlock;

namespace LunaLocalLlm;

public sealed class AdaptiveMemoryRevisionsWindow : Window
{
    readonly ListBox files=new(){Width=160};
    readonly TextBox left=new(){IsReadOnly=true,AcceptsReturn=true,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
    readonly TextBox right=new(){IsReadOnly=true,AcceptsReturn=true,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto};
    readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LunaLocalLlm","Laboratory","AdaptiveMemory");
    public AdaptiveMemoryRevisionsWindow()
    {
        Title="Adaptive Memory — редакции";Width=1050;Height=650;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(170)});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var sidebar=new DockPanel();
        var refresh=new Button{Content="Обновить",Height=30};
        System.Windows.Controls.DockPanel.SetDock(refresh,System.Windows.Controls.Dock.Top);sidebar.Children.Add(refresh);sidebar.Children.Add(files);grid.Children.Add(sidebar);
        var a=new DockPanel();var b=new DockPanel();
        var at=new TextBlock{Text="Контекст / предыдущая редакция",Margin=new Thickness(5)};
        var bt=new TextBlock{Text="Новая редакция",Margin=new Thickness(5)};
        System.Windows.Controls.DockPanel.SetDock(at,System.Windows.Controls.Dock.Top);System.Windows.Controls.DockPanel.SetDock(bt,System.Windows.Controls.Dock.Top);
        a.Children.Add(at);a.Children.Add(left);b.Children.Add(bt);b.Children.Add(right);
        Grid.SetColumn(a,1);Grid.SetColumn(b,2);grid.Children.Add(a);grid.Children.Add(b);Content=grid;
        void Reload()
        {
            files.Items.Clear();
            if(!Directory.Exists(root))return;
            foreach(var dir in Directory.GetDirectories(root).OrderByDescending(Directory.GetLastWriteTimeUtc))
                foreach(var file in Directory.GetFiles(dir,"*.json*").Where(f=>Path.GetFileName(f).StartsWith("revision-")&&f.EndsWith(".json")).OrderBy(f=>f))
                    files.Items.Add(file);
        }
        files.SelectionChanged+=(_,_)=>{
            if(files.SelectedItem is not string path)return;
            try
            {
                var text=File.ReadAllText(path);
                if(path.EndsWith(".jsonl")){left.Text=text;right.Clear();return;}
                using var doc=JsonDocument.Parse(text);
                left.Text=doc.RootElement.GetProperty("previous").ToString();
                right.Text=doc.RootElement.GetProperty("memory").ToString();
            }catch(Exception error){left.Text=error.Message;right.Clear();}
        };
        refresh.Click+=(_,_)=>Reload();Reload();
    }
}
