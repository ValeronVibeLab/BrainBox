using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using FontFamily = System.Windows.Media.FontFamily;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace LunaLocalLlm;

public enum BrainBoxDialogKind { Information, Warning, Error }

public static class BrainBoxDialog
{
    public static void Show(Window? owner,string title,string heading,string message,BrainBoxDialogKind kind=BrainBoxDialogKind.Information)
        =>ShowCore(owner,title,heading,message,AppText.Pick("Понятно","OK"),null,kind);

    public static bool Confirm(Window? owner,string title,string heading,string message,string? accept=null,string? cancel=null,BrainBoxDialogKind kind=BrainBoxDialogKind.Warning)
        =>ShowCore(owner,title,heading,message,accept??AppText.Pick("Продолжить","Continue"),cancel??AppText.Pick("Отмена","Cancel"),kind);

    static bool ShowCore(Window? owner,string title,string heading,string message,string accept,string? cancel,BrainBoxDialogKind kind)
    {
        var accent=kind switch{BrainBoxDialogKind.Error=>"DialogError",BrainBoxDialogKind.Warning=>"DialogWarning",_=>"DialogInfo"};
        var (workWidth,workHeight)=WindowPlacementSettings.GetOwnerMonitorWorkSizeDip(owner);
        var dialog=new Window{Title=$"BrainBox — {title}",Owner=owner,Width=Math.Min(cancel==null?510:620,Math.Floor(workWidth*0.90)),SizeToContent=SizeToContent.Height,MinHeight=Math.Min(205,Math.Floor(workHeight*0.65)),MaxHeight=Math.Floor(workHeight*0.94),ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.Transparent,Foreground=BrainBoxPalette.Get("DialogWindowText"),ShowInTaskbar=false,FontFamily=System.Windows.Application.Current.TryFindResource("BrainBoxFont") as FontFamily??new FontFamily("Segoe UI")};
        var frame=new Border{Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxWindowFrameStyle"),Background=BrainBoxPalette.Get("DialogBackground"),BorderBrush=BrainBoxPalette.Get("DialogBorder"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=UiLayout.HeaderRow});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxTitleBarStyle"),Background=BrainBoxPalette.Get("DialogHeader"),BorderBrush=BrainBoxPalette.Get("DialogSeparator"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(13,0,8,0)};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var iconPath=Path.Combine(AppContext.BaseDirectory,"Assets","BrainBoxIcon.png");if(File.Exists(iconPath)){var icon=new Image{Source=new BitmapImage(new Uri(iconPath)),Width=22,Height=22,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};titleGrid.Children.Add(icon);}
        var caption=new TextBlock{Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxWindowTitleStyle"),Text=$"BrainBox — {title}",TextWrapping=TextWrapping.NoWrap,FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Strong,Foreground=BrainBoxPalette.Get("DialogInfo"),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(caption,1);titleGrid.Children.Add(caption);
        var close=MakeButton("×",32,BrainBoxPalette.Get("AuxiliaryText"),BrainBoxPalette.Get("DialogCloseBackground"));close.Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxCloseButtonStyle");close.Width=32;close.MinWidth=32;close.Height=28;close.Padding=new Thickness(0);close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,2);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var messageText=new TextBlock{Text=message,FontSize=UiTypography.Label,Foreground=BrainBoxPalette.Get("DialogText"),TextWrapping=TextWrapping.Wrap,LineHeight=19};
        var messageScroll=new ScrollViewer{Content=messageText,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(90,Math.Floor(workHeight*0.60))};
        var body=new StackPanel{Margin=UiLayout.DialogPadding};body.Children.Add(new TextBlock{Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxSectionTitleStyle"),Text=heading,TextWrapping=TextWrapping.Wrap,FontSize=UiTypography.SectionTitle,FontWeight=UiTypography.Emphasis,Foreground=BrainBoxPalette.Get(accent),Margin=new Thickness(0,0,0,10)});body.Children.Add(messageScroll);Grid.SetRow(body,1);root.Children.Add(body);
        var footer=new Border{Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxDialogFooterStyle"),Background=BrainBoxPalette.Get("DialogFooter"),BorderBrush=BrainBoxPalette.Get("DialogSeparator"),BorderThickness=new Thickness(0,1,0,0),Padding=UiLayout.FooterPadding};var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        if(cancel!=null){var cancelButton=MakeButton(cancel,112,BrainBoxPalette.Get("DialogCancelText"),BrainBoxPalette.Get("DialogCancelBackground"));cancelButton.Click+=(_,_)=>dialog.DialogResult=false;buttons.Children.Add(cancelButton);}
        var acceptButton=MakeButton(accept,cancel==null?104:176,BrainBoxPalette.Get("DialogAcceptText"),BrainBoxPalette.Get(kind==BrainBoxDialogKind.Error?"DialogErrorButton":kind==BrainBoxDialogKind.Warning?"DialogWarningButton":"DialogInfoButton"));acceptButton.Margin=new Thickness(8,0,0,0);acceptButton.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(acceptButton);footer.Child=buttons;Grid.SetRow(footer,2);root.Children.Add(footer);
        dialog.Content=frame;dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){dialog.DialogResult=false;e.Handled=true;}};dialog.Loaded+=(_,_)=>buttons.Children[0].Focus();return dialog.ShowDialog()==true;
    }

    static Button MakeButton(string text,double minimum,Brush foreground,Brush background)
    {
        var button=new Button{Content=text,MinWidth=minimum,Height=UiLayout.ButtonHeight,Padding=UiLayout.ButtonPadding,Foreground=foreground,Background=background,BorderThickness=new Thickness(0),FontSize=UiTypography.Control,Cursor=System.Windows.Input.Cursors.Hand,Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxButtonBaseStyle")};
        return button;
    }
}
