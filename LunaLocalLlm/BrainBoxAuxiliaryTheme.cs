using System.Windows;
using System.Windows.Media;
using Brush=System.Windows.Media.Brush;
using System.Windows.Shell;
using Button=System.Windows.Controls.Button;
using Grid=System.Windows.Controls.Grid;
using Border=System.Windows.Controls.Border;
using TextBlock=System.Windows.Controls.TextBlock;

namespace LunaLocalLlm;

internal static class BrainBoxAuxiliaryTheme
{
    internal static Brush Color(string value)=>(Brush)new BrushConverter().ConvertFromString(value)!;
    internal static void Apply(Window window,bool resizable=false)
    {
        if(window.Content is not UIElement content)return;
        window.Content=null;
        window.WindowStyle=WindowStyle.None;
        window.ResizeMode=resizable?ResizeMode.CanResize:ResizeMode.NoResize;
        window.ShowInTaskbar=false;
        window.Background=Color("#17171E");window.Foreground=Color("#C8C8C8");
        if(System.Windows.Application.Current?.MainWindow is MainWindow main){window.Resources=main.CreateDialogResources();window.FontFamily=main.FontFamily;}
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=resizable?new Thickness(6):new Thickness(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        var frame=new Border{BorderBrush=Color("#44424F"),BorderThickness=new Thickness(1),Background=window.Background};
        var layout=new Grid();layout.RowDefinitions.Add(new(){Height=new GridLength(46)});layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});frame.Child=layout;
        var header=new Grid{Background=Color("#111116")};header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        header.Children.Add(new TextBlock{Text="BrainBox  ·  "+window.Title.Replace("BrainBox — ",""),Foreground=Color("#B38DDD"),FontSize=16,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,0,0)});
        header.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState!=System.Windows.Input.MouseButtonState.Pressed)return;if(e.ClickCount==2&&resizable)window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;else window.DragMove();};
        var close=new Button{Content="×",Width=36,MinWidth=36,Height=28,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};
        close.Click+=(_,_)=>window.Close();Grid.SetColumn(close,1);header.Children.Add(close);layout.Children.Add(header);
        Grid.SetRow(content,1);layout.Children.Add(content);window.Content=frame;
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){window.Close();e.Handled=true;}};
    }
}

