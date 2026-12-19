using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SaveFileDialog=Microsoft.Win32.SaveFileDialog;
using ComboBox=System.Windows.Controls.ComboBox;
using TabControl=System.Windows.Controls.TabControl;
using CheckBox=System.Windows.Controls.CheckBox;
using TextBox=System.Windows.Controls.TextBox;
using ProgressBar=System.Windows.Controls.ProgressBar;
using Button=System.Windows.Controls.Button;
using TextBlock=System.Windows.Controls.TextBlock;
using Point=System.Windows.Point;
using Brushes=System.Windows.Media.Brushes;
using Canvas=System.Windows.Controls.Canvas;

namespace LunaLocalLlm;

internal sealed class MonitoringWindow : Window
{
    readonly ComboBox chats=new(){MinWidth=120,Margin=new Thickness(4)};
    readonly ComboBox tasks=new(){MinWidth=260,Margin=new Thickness(4)};
    readonly ComboBox requests=new(){MinWidth=180,Margin=new Thickness(4)};
    readonly TabControl tabs=new(){Margin=new Thickness(8),Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxTabControlStyle")};
    readonly TextBlock mode=new(){VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
    SelectionChangedEventHandler? requestHandler;
    readonly CheckBox snapshots=new(){Margin=new Thickness(8,4,8,4)};
    readonly List<TaskMetrics> items;
    TaskMetrics? selected;
    static string L(string ru,string en)=>AppText.Pick(ru,en);
    sealed record RequestChoice(int Number,ModelMetric Metric)
    {
        public string Label=>$"{Number}. {Metric.Phase}";
        public override string ToString()=>Label;
    }
    sealed record ChatChoice(Guid Id)
    {
        public override string ToString()=>Id==Guid.Empty?"—":Id.ToString("N")[..8];
    }
    sealed record TaskChoice(TaskMetrics Metric)
    {
        public string Label=>$"{Metric.Start.LocalDateTime:g} · {Metric.Model} · {Metric.Status}";
        public override string ToString()=>Label;
    }
    public MonitoringWindow(TaskMetrics? live,Func<TaskMetrics?>? current=null)
    {
        Title=L("Мониторинг","Monitoring");Width=920;Height=690;MinWidth=620;MinHeight=420;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        items=TaskMonitor.Load().ToList();
        if(live!=null){items.RemoveAll(x=>x.TaskId==live.TaskId);items.Insert(0,live);}
        var root=new DockPanel{Margin=UiLayout.PanelPadding};Content=root;
        var top=new Grid();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        for(int i=0;i<3;i++)top.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var filters=new Grid();
        foreach(int weight in new[]{1,2,1})filters.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weight,GridUnitType.Star)});
        chats.MinWidth=140;tasks.MinWidth=220;requests.MinWidth=160;
        chats.ToolTip=L("Чат","Chat"); tasks.ToolTip=L("Задание","Task");requests.ToolTip=L("Запрос","Request");
        Grid.SetColumn(tasks,1);Grid.SetColumn(requests,2);
        filters.Children.Add(chats);filters.Children.Add(tasks);filters.Children.Add(requests);
        tasks.DisplayMemberPath="Label";top.Children.Add(filters);
        var actions=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal};
        top.Children.Add(actions);
        void Reflow()
        {
            bool narrow=top.ActualWidth<840;
            Grid.SetColumnSpan(filters,narrow?2:1);
            Grid.SetColumn(actions,narrow?0:1);Grid.SetRow(actions,narrow?1:0);
        }
        top.SizeChanged+=(_,_)=>Reflow();Reflow();
        var secondary=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal};
        Grid.SetRow(secondary,2);Grid.SetColumnSpan(secondary,2);top.Children.Add(secondary);
        var export=new Button{Content=L("Экспорт MD + JSON","Export MD + JSON"),Margin=new Thickness(4)};
        export.Click+=(_,_)=>Export();export.Width=156;actions.Children.Add(export);
        snapshots.Content=L("Включить полные запросы и ответы","Include full requests and responses");
        snapshots.ToolTip=L("Могут содержать конфиденциальный текст файлов и запросов.","May contain sensitive file and request content.");secondary.Children.Add(snapshots);secondary.Children.Add(mode);
        var refresh=new Button{Content=L("Обновить","Refresh"),Margin=new Thickness(4)};
        refresh.Click+=(_,_)=>{
            var oldTask=selected?.TaskId;
            var oldRequest=(requests.SelectedItem as RequestChoice)?.Metric.Id;
            var oldTab=tabs.SelectedIndex;
            var latest=current?.Invoke();items.Clear();items.AddRange(TaskMonitor.Load());
            if(latest!=null){items.RemoveAll(x=>x.TaskId==latest.TaskId);items.Insert(0,latest);}
            BindChats((chats.SelectedItem as ChatChoice)?.Id);
            if(tasks.Items.OfType<TaskChoice>().FirstOrDefault(t=>t.Metric.TaskId==oldTask) is {} previous)tasks.SelectedItem=previous;
            if(requests.Items.OfType<RequestChoice>().FirstOrDefault(t=>t.Metric.Id==oldRequest) is {} request)requests.SelectedItem=request;
            if(oldTab>=0&&oldTab<tabs.Items.Count)tabs.SelectedIndex=oldTab;
        };
        refresh.Width=104;actions.Children.Add(refresh);
        root.Children.Add(tabs);
        tasks.SelectionChanged+=(_,_)=>Render((tasks.SelectedItem as TaskChoice)?.Metric);
        chats.SelectionChanged+=(_,_)=>BindTasks();
        BindChats(live?.ChatId);
        if(items.Count==0)Render(null);
        BrainBoxAuxiliaryTheme.Apply(this,true);
        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/LunaLocalLlm;component/MonitoringStyles.xaml",UriKind.Relative)});
    }
    void BindChats(Guid? preferred)
    {
        var choices=items.Select(x=>x.ChatId).Distinct().Select(id=>new ChatChoice(id)).ToArray();
        chats.ItemsSource=null;chats.ItemsSource=choices;
        chats.SelectedItem=choices.FirstOrDefault(c=>c.Id==preferred)??choices.FirstOrDefault();
        if(choices.Length==0){tasks.ItemsSource=null;Render(null);}
    }
    void BindTasks()
    {
        var id=(chats.SelectedItem as ChatChoice)?.Id;
        tasks.ItemsSource=null;
        tasks.ItemsSource=items.Where(x=>x.ChatId==id).Select(x=>new TaskChoice(x)).ToArray();
        if(tasks.Items.Count>0)tasks.SelectedIndex=0;else Render(null);
    }
    void Export()
    {
        if(selected==null)return;
        if(snapshots.IsChecked==true&&!BrainBoxDialog.Confirm(this,Title,
            L("Полные запросы и ответы","Full requests and responses"),
            L("Экспорт может содержать конфиденциальный текст файлов и запросов. Продолжить?","The export may contain sensitive file and request content. Continue?")))return;
        var dialog=new SaveFileDialog{Filter="Markdown + JSON|*.md",FileName="BrainBox-"+selected.TaskId.ToString("N")};
        if(dialog.ShowDialog(this)!=true)return;
        try{MonitoringExport.Save(selected,dialog.FileName,snapshots.IsChecked==true);}
        catch(Exception e){BrainBoxDialog.Show(this,Title,L("Ошибка экспорта","Export failed"),e.Message,BrainBoxDialogKind.Error);}
    }
    sealed record MetricLabel(string Label,string Value);
    static string F(double? n)=>n?.ToString("F2")??"—";
    static string N(object? n)=>n?.ToString()??"—";
    static TextBox Text(string text)=>new(){Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=BrainBoxPalette.Get("SurfaceBrush17171E"),Foreground=BrainBoxPalette.Get("TextBrushD0D0D0"),BorderThickness=new Thickness(0),Padding=new Thickness(8)};
    void Render(TaskMetrics? m)
    {
        selected=m;tabs.Items.Clear();
        if(requestHandler!=null)requests.SelectionChanged-=requestHandler;
        requests.ItemsSource=null;
        if(m==null)
        {
            mode.Text=L("Нет данных","No data");
            tabs.Items.Add(new TabItem{Header=L("Сводка","Summary"),Width=104,Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxTabItemStyle"),
                Content=Text(L("Нет измерений. Запустите задачу в режиме разработки. Для сохранения подробных снимков включите Context Inspector.","No measurements. Start a development task. Enable Context Inspector to save detailed snapshots."))});
            return;
        }
        mode.Text=(m.Status=="running"?L("Срез","Snapshot"):L("Архив","Archive"))+" · "+m.Start.ToLocalTime().ToString("g");
        int[] widths=[104,88,112,112,76,108,136,96];
        void Tab(string title,UIElement content)=>tabs.Items.Add(new TabItem{Header=title,Content=content,Width=widths[tabs.Items.Count],Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxTabItemStyle")});
        string peak=m.Resources.Select(r=>r.ModelWorking).Max()?.ToString("N0")??"—";
        var summaryPanel=new DockPanel();
        var bars=new StackPanel{Margin=UiLayout.PanelPadding};
        DockPanel.SetDock(bars,Dock.Top);summaryPanel.Children.Add(bars);
        void Bar(string label,double? fraction)
        {
            bars.Children.Add(new ContentControl{Content=new MetricLabel(label,fraction.HasValue?(fraction.Value*100).ToString("F1")+"%":"—"),ContentTemplate=(DataTemplate)System.Windows.Application.Current.FindResource("BrainBoxMetricTemplate")});
            if(fraction.HasValue)
                bars.Children.Add(new ProgressBar{Minimum=0,Maximum=1,Value=Math.Clamp(fraction.Value,0,1),Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxProgressStyle")});
        }
        Bar(L("Пиковое заполнение контекста","Peak context usage"),m.PeakInput is int peakInput&&m.Window>0?(double)peakInput/m.Window:null);
        Bar(L("Доля prefill во времени задачи","Prefill share of task time"),m.PrefillMs is double prefill&&m.DurationMs>0?prefill/m.DurationMs:null);
        Bar(L("Доля decode во времени задачи","Decode share of task time"),m.DecodeMs is double decode&&m.DurationMs>0?decode/m.DurationMs:null);
        summaryPanel.Children.Add(Text(
            $"{L("Задание","Task")}: {m.TaskId}\n{L("Модель","Model")}: {m.Model}\n"+
            $"{L("Время задачи","Task duration")}: {F(m.DurationMs/1000)} s\n"+
            $"{L("Запросы модели","Model requests")}: {m.Models.Count} · {L("Инструменты","Tools")}: {m.ToolOperationCount}\n"+
            $"Input total: {N(m.InputSum)} · Output total: {N(m.OutputSum)}\n"+
            $"Last input: {N(m.LastInput)} · Peak input: {N(m.PeakInput)} / {m.Window}\n"+
            $"Decode: {F(m.DecodeSpeed)} tok/s · KV reuse: {F(m.CacheRate())}%\n"+
            $"KV reuse ({L("без первого","excluding first")}): {F(m.CacheRate(true))}%\n"+
            $"Observed model WS: {peak} B · Dropped: {m.Dropped}\n"+
            $"{L("Время инструментов","Tool execution time")}: {F(m.Tools.Sum(t=>t.ExecutionMs)/1000)} s · {L("Доставка","Delivery")}: {F(m.Tools.Sum(t=>t.DeliveryMs)/1000)} s\n"+
            L("Пики памяти измерены с интервалом 2 с.","Memory peaks are sampled every 2 s.")));
        Tab(L("Сводка","Summary"),summaryPanel);
        var cycle=new DockPanel();var head=new WrapPanel();DockPanel.SetDock(head,Dock.Top);cycle.Children.Add(head);
        
        requests.ItemsSource=null;requests.ItemsSource=m.Models.Select((r,i)=>new RequestChoice(i+1,r)).ToArray();requests.DisplayMemberPath="Label";
        var details=Text("");cycle.Children.Add(details);
        var open=new Button{Content=L("Запрос и ответ","Request and response"),Margin=new Thickness(4)};
        open.Width=184;head.Children.Add(open);
        void Detail()
        {
            if(requests.SelectedItem is not RequestChoice choice)return;
            var r=choice.Metric;
            details.Text=$"#{choice.Number} · {r.Phase} · {r.Id}\nInput: {N(r.Timing?.Input)} · Cached: {N(r.Timing?.Cached)} · Processed: {N(r.Timing?.Processed)}\n"+
                $"Output: {N(r.Timing?.Output)} · Prefill: {F(r.Timing?.PrefillMs)} ms · Decode: {F(r.Timing?.DecodeMs)} ms · HTTP: {F(r.HttpMs)} ms\nPrefill: {F(r.Timing?.Processed is int n && r.Timing.PrefillMs is >0 ? n*1000.0/r.Timing.PrefillMs : null)} tok/s · Decode: {F(r.Timing?.Output is int o && r.Timing.DecodeMs is >0 ? o*1000.0/r.Timing.DecodeMs : null)} tok/s\n"+
                string.Join("\n",m.Tools.Where(t=>t.Start>=r.Start&&t.Start<(m.Models.SkipWhile(x=>x.Id!=r.Id).Skip(1).FirstOrDefault()?.Start??DateTimeOffset.MaxValue)).Take(20).Select(t=>$"{t.Name}: {t.Status}"));
            open.IsEnabled=r.Snapshot!=null&&Directory.Exists(r.Snapshot);
            if(!open.IsEnabled)details.Text+="\n"+L("Снимок недоступен","Snapshot unavailable");
        }
        requestHandler=(_,_)=>Detail();requests.SelectionChanged+=requestHandler;
        open.Click+=(_,_)=>{if(requests.SelectedItem is not RequestChoice choice||choice.Metric.Snapshot==null)return;
            var r=choice.Metric;
            var bodies=new TabControl{Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxTabControlStyle")};
            foreach(var name in new[]{"request.json","response.json"})
            {
                string body;
                try{body=File.ReadAllText(System.IO.Path.Combine(r.Snapshot,name));}catch(Exception ex){body=ex.Message;}
                bodies.Items.Add(new TabItem{Header=name=="request.json"?L("Запрос","Request"):L("Ответ","Response"),Width=128,
                    Style=BrainBoxAuxiliaryTheme.ResourceStyle("BrainBoxTabItemStyle"),Content=Text(body)});
            }
            var raw=new Window{Title=L("Запрос и ответ","Request and response"),Owner=this,Width=850,Height=600,MinWidth=560,MinHeight=360,Content=bodies};
            BrainBoxAuxiliaryTheme.Apply(raw,true);raw.Show();};
        if(m.Models.Count>0){requests.SelectedIndex=0;Detail();}else open.IsEnabled=false;
        Tab(L("Цикл","Cycle"),cycle);
        Tab(L("Контекст","Context"),Text(string.Join("\n",m.Models.Select((r,i)=>$"{i+1}. {r.Phase}: {N(r.Timing?.Input)} / {r.Window} · max {N(r.MaxTokens)}"+
            (r.Composition is { } c?$"\nJSON chars: system {c.SystemChars}, tools {c.ToolSchemaChars}, user {c.UserChars}, assistant {c.AssistantChars}, calls {c.CallChars}, results {c.ResultChars}, memory {c.MemoryChars}":"")))));
        Tab(L("Скорость","Speed"),Text($"Prefill: {F(m.PrefillMs)} ms\nDecode: {F(m.DecodeMs)} ms · {F(m.DecodeSpeed)} tok/s\n"+
            string.Join("\n",m.Models.Select(r=>$"{r.Phase}: HTTP {F(r.HttpMs)} ms"))));
        Tab(L("KV-кэш","KV cache"),Text($"All: {F(m.CacheRate())}%\nExcluding first: {F(m.CacheRate(true))}%\n"+
            string.Join("\n",m.Models.Select(r=>$"{r.Phase}: cached {N(r.Timing?.Cached)}, processed {N(r.Timing?.Processed)}"))));
        Tab(L("Ресурсы","Resources"),ResourceChart(m));
        Tab(L("Инструменты","Tools"),Text(string.Join("\n",m.Tools.Select(t=>$"{t.Start:HH:mm:ss} {t.Name} {t.Target} · {t.Status} · prep {F(t.PreparationMs)} ms · exec {F(t.ExecutionMs)} ms (exact={t.ExecutionExact}) · approval {F(t.ApprovalMs)} ms · delivery {F(t.DeliveryMs)} ms · repeat={t.Repeated} · partial={t.Partial}"))));
        Tab(L("Журнал","Log"),Text(string.Join("\n",m.Phases.Select(p=>$"{p.Start:HH:mm:ss} {p.Name}: {F(p.Ms)} ms"))+$"\nDropped: {m.Dropped}"));
    }
    static UIElement ResourceChart(TaskMetrics m)
    {
        var panel=new DockPanel();
        var selector=new ComboBox{Width=216,HorizontalAlignment=System.Windows.HorizontalAlignment.Left,Margin=new Thickness(8),ItemsSource=new[]{
            L("Память модели (Working Set)","Model working set"),L("Private Bytes модели","Model private bytes"),
            L("Память BrainBox","BrainBox working set"),L("Private Bytes BrainBox","BrainBox private bytes"),
            L("Доступная RAM","Available RAM"),L("Занятая RAM","Used RAM"),L("CPU системы","System CPU"),
            L("CPU модели","Model CPU"),L("CPU BrainBox","BrainBox CPU")},SelectedIndex=0};
        DockPanel.SetDock(selector,Dock.Top);panel.Children.Add(selector);
        var caption=new TextBlock{Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxGraphCaptionStyle")};DockPanel.SetDock(caption,Dock.Top);panel.Children.Add(caption);
        var canvas=new Canvas{Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxGraphSurfaceStyle")};panel.Children.Add(canvas);
        void Draw()
        {
            canvas.Children.Clear();
            int choice=selector.SelectedIndex;
            double? Value(ResourcePoint r)=>choice switch{
                0=>r.ModelWorking,1=>r.ModelPrivate,2=>r.AppWorking,3=>r.AppPrivate,4=>r.Available,
                5=>r.Total-r.Available,6=>r.SystemCpu,7=>r.ModelCpu,8=>r.AppCpu,_=>null};
            var points=m.Resources.Select(r=>(r.Time,Value:Value(r))).Where(r=>r.Value.HasValue).ToArray();
            if(points.Length<2){caption.Text=L("Недостаточно отсчётов","Insufficient samples");return;}
            double max=choice>=6?100:Math.Max(1,points.Max(r=>r.Value!.Value));
            caption.Text=$"{L("Наблюдаемый максимум","Observed maximum")}: "+
                (choice>=6?$"{points.Max(r=>r.Value!.Value):F1}%":$"{points.Max(r=>r.Value!.Value)/1073741824:F2} GiB");
            double inset=UiLayout.GraphInset;
            double width=Math.Max(1,canvas.ActualWidth-2*inset),height=Math.Max(1,canvas.ActualHeight-2*inset);
            double duration=Math.Max(1,m.DurationMs);
            double X(DateTimeOffset t)=>inset+Math.Clamp((t-m.Start).TotalMilliseconds/duration,0,1)*width;
            Polyline? line=null;
            foreach(var r in m.Resources)
            {
                if(Value(r) is not double v){line=null;continue;}
                if(line==null)
                {
                    line=new Polyline{Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxGraphLineStyle")};
                    canvas.Children.Add(line);
                }
                line.Points.Add(new Point(X(r.Time),inset+height*(1-v/max)));
            }
            caption.Text+=$"   ·   0 – {duration/1000:F1} s   ·   {points.Length}/{m.Resources.Count}";
            foreach(var r in m.Models)canvas.Children.Add(new Line{X1=X(r.Start),X2=X(r.Start),Y1=0,Y2=height+inset,Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxGraphRequestMarkerStyle")});
            foreach(var t in m.Tools)canvas.Children.Add(new Line{X1=X(t.Start),X2=X(t.Start),Y1=height,Y2=height+inset,Style=(Style)System.Windows.Application.Current.FindResource("BrainBoxGraphToolMarkerStyle")});
        }
        canvas.SizeChanged+=(_,_)=>Draw();selector.SelectionChanged+=(_,_)=>Draw();return panel;
    }
}
