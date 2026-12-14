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
        var brush=new BrushConverter();var accent=kind switch{BrainBoxDialogKind.Error=>"#D08A90",BrainBoxDialogKind.Warning=>"#D5B766",_=>"#B38DDD"};
        var (workWidth,workHeight)=WindowPlacementSettings.GetOwnerMonitorWorkSizeDip(owner);
        var dialog=new Window{Title=$"BrainBox — {title}",Owner=owner,Width=Math.Min(510,Math.Floor(workWidth*0.90)),SizeToContent=SizeToContent.Height,MinHeight=Math.Min(205,Math.Floor(workHeight*0.65)),MaxHeight=Math.Floor(workHeight*0.80),ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.Transparent,Foreground=(Brush)brush.ConvertFromString("#D0D0D0")!,ShowInTaskbar=false,FontFamily=System.Windows.Application.Current.TryFindResource("BrainBoxFont") as FontFamily??new FontFamily("Segoe UI")};
        var frame=new Border{Background=(Brush)brush.ConvertFromString("#14141A")!,BorderBrush=(Brush)brush.ConvertFromString("#343240")!,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),ClipToBounds=true};
        var root=new Grid();root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(43)});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});frame.Child=root;
        var titleBar=new Border{Background=(Brush)brush.ConvertFromString("#111116")!,BorderBrush=(Brush)brush.ConvertFromString("#2E2D38")!,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(13,0,8,0)};
        var titleGrid=new Grid();titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});titleGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var iconPath=Path.Combine(AppContext.BaseDirectory,"Assets","BrainBoxIcon.png");if(File.Exists(iconPath)){var icon=new Image{Source=new BitmapImage(new Uri(iconPath)),Width=22,Height=22,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};titleGrid.Children.Add(icon);}
        var caption=new TextBlock{Text=$"BrainBox — {title}",FontSize=15,FontWeight=FontWeights.Bold,Foreground=(Brush)brush.ConvertFromString("#B38DDD")!,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(caption,1);titleGrid.Children.Add(caption);
        var close=MakeButton("×",32,(Brush)brush.ConvertFromString("#C8C8C8")!,(Brush)brush.ConvertFromString("#1B1B23")!);close.Height=28;close.Padding=new Thickness(0);close.Click+=(_,_)=>dialog.DialogResult=false;Grid.SetColumn(close,2);titleGrid.Children.Add(close);titleBar.Child=titleGrid;titleBar.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)dialog.DragMove();};root.Children.Add(titleBar);
        var messageText=new TextBlock{Text=message,FontSize=13,Foreground=(Brush)brush.ConvertFromString("#C5C5C5")!,TextWrapping=TextWrapping.Wrap,LineHeight=19};
        var messageScroll=new ScrollViewer{Content=messageText,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(90,Math.Floor(workHeight*0.50))};
        var body=new StackPanel{Margin=new Thickness(18,17,18,16)};body.Children.Add(new TextBlock{Text=heading,FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=(Brush)brush.ConvertFromString(accent)!,Margin=new Thickness(0,0,0,10)});body.Children.Add(messageScroll);Grid.SetRow(body,1);root.Children.Add(body);
        var footer=new Border{Background=(Brush)brush.ConvertFromString("#18181F")!,BorderBrush=(Brush)brush.ConvertFromString("#2E2D38")!,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(14,10,14,10)};var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        if(cancel!=null){var cancelButton=MakeButton(cancel,92,(Brush)brush.ConvertFromString("#C4C4C4")!,(Brush)brush.ConvertFromString("#1D1D25")!);cancelButton.Click+=(_,_)=>dialog.DialogResult=false;buttons.Children.Add(cancelButton);}
        var acceptButton=MakeButton(accept,100,(Brush)brush.ConvertFromString("#EFEFEF")!,(Brush)brush.ConvertFromString(kind==BrainBoxDialogKind.Error?"#412A33":kind==BrainBoxDialogKind.Warning?"#352D23":"#30283C")!);acceptButton.Margin=new Thickness(8,0,0,0);acceptButton.Click+=(_,_)=>dialog.DialogResult=true;buttons.Children.Add(acceptButton);footer.Child=buttons;Grid.SetRow(footer,2);root.Children.Add(footer);
        dialog.Content=frame;dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){dialog.DialogResult=false;e.Handled=true;}};dialog.Loaded+=(_,_)=>acceptButton.Focus();return dialog.ShowDialog()==true;
    }

    static Button MakeButton(string text,double minimum,Brush foreground,Brush background)
    {
        var button=new Button{Content=text,MinWidth=minimum,Height=32,Padding=new Thickness(12,3,12,3),Foreground=foreground,Background=background,BorderThickness=new Thickness(0),FontSize=12,Cursor=System.Windows.Input.Cursors.Hand,FocusVisualStyle=null};
        var template=new ControlTemplate(typeof(Button));var border=new FrameworkElementFactory(typeof(Border));border.Name="Chrome";border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(System.Windows.Controls.Button.BackgroundProperty));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));border.SetValue(Border.PaddingProperty,new TemplateBindingExtension(System.Windows.Controls.Button.PaddingProperty));var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);presenter.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);border.AppendChild(presenter);template.VisualTree=border;button.Template=template;return button;
    }
}
