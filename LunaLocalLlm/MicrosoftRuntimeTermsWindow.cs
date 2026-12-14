using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using CheckBox = System.Windows.Controls.CheckBox;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace LunaLocalLlm;

internal sealed class MicrosoftRuntimeTermsWindow : Window
{
    public MicrosoftRuntimeTermsWindow(string terms)
    {
        Title = "BrainBox — Microsoft component terms";
        Width = 650;
        Height = Math.Min(560, Math.Max(360, SystemParameters.WorkArea.Height - 32));
        MinWidth = 500;
        MinHeight = Math.Min(420, Height);
        MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 32);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Background = Brushes.Transparent;
        AllowsTransparency = true;
        ShowInTaskbar = true;
        FontFamily = Application.Current.TryFindResource("BrainBoxFont") as FontFamily ?? new FontFamily("Segoe UI");
        Foreground = Brush("#D0D0D0");

        var frame = new Border { Background = Brush("#14141A"), BorderBrush = Brush("#343240"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), ClipToBounds = true };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.Child = layout;

        var titleBar = new Border { Background = Brush("#111116"), BorderBrush = Brush("#2E2D38"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 0, 8, 0) };
        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleGrid.Children.Add(new TextBlock { Text = AppText.Pick("Условия компонентов Microsoft", "Microsoft component terms"), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brush("#B38DDD"), VerticalAlignment = VerticalAlignment.Center });
        var close = MakeButton("×", 34);
        close.Click += (_, _) => DialogResult = false;
        Grid.SetColumn(close, 1);
        titleGrid.Children.Add(close);
        titleBar.Child = titleGrid;
        titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        layout.Children.Add(titleBar);

        var body = new Grid { Margin = new Thickness(18, 15, 18, 12) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var introduction = new TextBlock
        {
            Text = AppText.Pick("В составе BrainBox поставляется CPython для голосового синтеза. Ниже приведены дополнительные условия Microsoft, включённые в лицензию этого Windows-runtime.", "BrainBox includes CPython for voice synthesis. The additional Microsoft terms below are reproduced from the license shipped with this Windows runtime."),
            TextWrapping = TextWrapping.Wrap, Foreground = Brush("#C8C8CC"), FontSize = 13, Margin = new Thickness(0, 0, 0, 12)
        };
        body.Children.Add(introduction);
        var termsText = new TextBox { Text = terms, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalContentAlignment = VerticalAlignment.Top, Background = Brush("#101015"), Foreground = Brush("#D0D0D0"), BorderBrush = Brush("#383643"), BorderThickness = new Thickness(1), Padding = new Thickness(10), FontSize = 12, MinHeight = 100 };
        Grid.SetRow(termsText, 1);
        body.Children.Add(termsText);
        var agree = new CheckBox { Content = new TextBlock { Text = AppText.Pick("Я ознакомился(-ась) и принимаю приведённые выше дополнительные условия.", "I have read and agree to the additional terms shown above."), TextWrapping = TextWrapping.Wrap }, Foreground = Brush("#E0E0E0"), Margin = new Thickness(0, 14, 0, 0), FontSize = 12 };
        Grid.SetRow(agree, 2);
        body.Children.Add(agree);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        var footer = new Border { Background = Brush("#18181F"), BorderBrush = Brush("#2E2D38"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 10, 14, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var exit = MakeButton(AppText.Pick("Выход", "Exit"), 92);
        exit.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(exit);
        var accept = MakeButton(AppText.Pick("Принять и продолжить", "Accept and continue"), 154);
        accept.Margin = new Thickness(8, 0, 0, 0);
        accept.IsEnabled = false;
        accept.Click += (_, _) => DialogResult = true;
        agree.Checked += (_, _) => accept.IsEnabled = true;
        agree.Unchecked += (_, _) => accept.IsEnabled = false;
        buttons.Children.Add(accept);
        footer.Child = buttons;
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = frame;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };
        Loaded += (_, _) => agree.Focus();
    }

    static Brush Brush(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
    static Button MakeButton(string text, double width)
    {
        var button = new Button { Content = text, MinWidth = width, Height = 32, Padding = new Thickness(12, 3, 12, 3), Foreground = Brush("#EFEFEF"), Background = Brush("#30283C"), BorderThickness = new Thickness(0), FontSize = 12, Cursor = Cursors.Hand, FocusVisualStyle = null };
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        button.Template = template;
        return button;
    }
}
