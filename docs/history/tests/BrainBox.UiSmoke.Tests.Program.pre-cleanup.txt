using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using LunaLocalLlm;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var type=typeof(LaboratoryAgent).Assembly.GetType("LunaLocalLlm.ContextSettingsWindow",true)!;
        foreach(var mode in Enum.GetValues<AgentContextMode>())
        {
            var window=(Window)Activator.CreateInstance(type,mode,true)!;
            var enabled=(bool)type.GetProperty("InspectorEnabled",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
            Check(enabled,"Inspector initial state");
            Check(window.WindowStyle==WindowStyle.None&&WindowChrome.GetWindowChrome(window)!=null,"Context theme");
            var labels=Descendants(window).OfType<Button>().Select(b=>b.Content?.ToString()).ToArray();
            Check(labels.Contains("Открыть папку контекста"),"Context folder action");
            Check(labels.Contains("Настроить модули памяти")== (mode==AgentContextMode.ReflectiveAgent),"Mode-specific settings");
            window.Close();
        }
        foreach(var window in new Window[]{new ActiveReviewSettingsWindow(new()),new AdaptiveMemorySettingsWindow(new()),new AdaptiveMemoryRevisionsWindow(),new AgentExecutionWindow(new()),new MemoryModulesWindow(new())})
        {
            Check(window.WindowStyle==WindowStyle.None,"Auxiliary window theme: "+window.Title);
            window.Close();
        }
        Console.WriteLine("PASS: 7 context modes, folder actions and 5 auxiliary windows constructed on STA.");
        app.Shutdown();
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach(var descendant in Descendants(child))yield return descendant;
        }
    }
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
}

