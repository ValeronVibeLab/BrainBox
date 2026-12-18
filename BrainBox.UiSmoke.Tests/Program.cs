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
        foreach(var inspect in new[]{true,false})
        {
            var window=(Window)Activator.CreateInstance(type,inspect,new AgentModuleSettings())!;
            var enabled=(bool)type.GetProperty("InspectorEnabled",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(window)!;
            Check(enabled==inspect,"Inspector initial state");
            Check(window.WindowStyle==WindowStyle.None&&WindowChrome.GetWindowChrome(window)!=null,"Context theme");
            var labels=Descendants(window).OfType<Button>().Select(b=>b.Content?.ToString()).ToArray();
            Check(labels.Contains("Открыть папку контекста"),"Context folder action");
            Check(labels.Contains("Лимиты агента"),"Agent limits action");
            window.Close();
        }
        foreach(var window in new Window[]{new AgentExecutionWindow(new())})
        {
            Check(window.WindowStyle==WindowStyle.None,"Auxiliary window theme: "+window.Title);
            window.Close();
        }
        Console.WriteLine("PASS: current context settings, folder action and agent limits window constructed on STA.");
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

