using System.Text.Json;
using LunaLocalLlm;

internal static class RealReflectiveCheck
{
    public static async Task Run()
    {
        string root=Path.Combine(Path.GetTempPath(),"BrainBox-RealReflective-"+Guid.NewGuid().ToString("N"));
        string ws=Path.Combine(root,"workspace");Directory.CreateDirectory(ws);
        for(int i=1;i<=5;i++)File.WriteAllText(Path.Combine(ws,$"sample{i}.txt"),$"Value {i}");
        ContextInspector.TestDirectory=Path.Combine(root,"inspector");ContextInspector.Enabled=true;
        var engine=new HybridModelEngine();await engine.StartOpenAiAsync("gpt-6-luna");
        var agent=new LaboratoryAgent(engine,new LaboratoryWorkspace(ws,Path.Combine(root,"operations")))
            {ContextMode=AgentContextMode.ReflectiveAgent,ReflectiveInterval=5,ReflectiveArchiveRoot=Path.Combine(root,"archive"),CurrentModelName="gpt-6-luna",MemoryModules=ReflectiveChecks.LegacyReflectiveOptions()};
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
        await agent.RunAsync([new ChatMessage("user","Read sample1.txt through sample5.txt using five separate read_file calls, one per response. Verify the five values and report their sum. Do not modify files.")],timeout.Token);
        var lines=Directory.GetFiles(Path.Combine(root,"archive"),"history.jsonl",SearchOption.AllDirectories).SelectMany(File.ReadAllLines).Select(x=>JsonDocument.Parse(x).RootElement.Clone()).ToArray();
        int plans=lines.Count(x=>x.GetProperty("kind").GetString()=="plan-version");
        int operations=lines.Count(x=>x.GetProperty("kind").GetString()=="operation-evidence");
        Console.WriteLine($"REAL result: plans={plans}, work_operations={operations}, archive={root}");
        if(plans<2||operations<5)throw new Exception("First periodic review was not reached.");
    }
}
