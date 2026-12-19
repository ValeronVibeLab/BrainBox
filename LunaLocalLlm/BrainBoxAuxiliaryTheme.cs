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
    internal static ResourceDictionary CreateInputResources()=>new()
    {
        [typeof(System.Windows.Controls.ComboBox)]=ResourceStyle("BrainBoxComboBoxStyle"),
        [typeof(System.Windows.Controls.ComboBoxItem)]=ResourceStyle("BrainBoxComboBoxItemStyle"),
        [typeof(System.Windows.Controls.TextBox)]=ResourceStyle("BrainBoxTextBoxStyle")
    };
    internal static Style ResourceStyle(string key)=>(Style)System.Windows.Application.Current.FindResource(key);
    internal static Brush Color(string value)=>(Brush)new BrushConverter().ConvertFromString(value)!;
    internal static void Apply(Window window,bool resizable=false)
    {
        if(window.Content is not UIElement content)return;
        window.Content=null;
        window.WindowStyle=WindowStyle.None;
        window.ResizeMode=resizable?ResizeMode.CanResize:ResizeMode.NoResize;
        window.ShowInTaskbar=false;
        window.Background=BrainBoxPalette.Get("AuxiliaryBackground");window.Foreground=BrainBoxPalette.Get("AuxiliaryText");
        var resources=new ResourceDictionary();
        resources.MergedDictionaries.Add(window.Resources);
        resources.MergedDictionaries.Add(CreateInputResources());
        resources[typeof(System.Windows.Controls.Button)]=ResourceStyle("BrainBoxAuxButtonStyle");
        resources[typeof(System.Windows.Controls.CheckBox)]=ResourceStyle("BrainBoxOptionCheckStyle");
        window.Resources=resources;
        if(System.Windows.Application.Current.TryFindResource("BrainBoxFont") is System.Windows.Media.FontFamily font)window.FontFamily=font;
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=resizable?new Thickness(6):new Thickness(0),GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        var frame=new Border{Style=ResourceStyle("BrainBoxWindowFrameStyle"),Background=window.Background};
        var layout=new Grid();layout.RowDefinitions.Add(new(){Height=GridLength.Auto,MinHeight=UiLayout.HeaderHeight});layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});frame.Child=layout;
        var header=new Grid{Background=BrainBoxPalette.Get("AuxiliaryHeader")};header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        header.Children.Add(new TextBlock{Style=ResourceStyle("BrainBoxAuxTitleStyle"),TextWrapping=TextWrapping.Wrap,Text="BrainBox  ·  "+window.Title.Replace("BrainBox — ",""),Foreground=BrainBoxPalette.Get("AuxiliaryTitle"),Margin=new Thickness(UiLayout.HeaderPadding.Left,0,0,0)});
        header.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState!=System.Windows.Input.MouseButtonState.Pressed)return;if(e.ClickCount==2&&resizable)window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;else window.DragMove();};
        var close=new Button{Style=ResourceStyle("BrainBoxCloseButtonStyle"),Content="×",Width=UiLayout.CloseWidth,MinWidth=UiLayout.CloseWidth,Height=UiLayout.CloseHeight,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};
        close.Click+=(_,_)=>window.Close();Grid.SetColumn(close,1);header.Children.Add(close);layout.Children.Add(header);
        Grid.SetRow(content,1);layout.Children.Add(content);window.Content=frame;
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){window.Close();e.Handled=true;}};
    }
}

