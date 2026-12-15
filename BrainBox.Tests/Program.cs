using System.Text;
using LunaLocalLlm;

var tests = new (string Name, Action Body)[]
{
    ("Markdown", () => Equal("Заголовок\nжирный и курсив\nпункт\nссылка", Display("# Заголовок\n**жирный** и *курсив*\n- пункт\n[ссылка](https://example.org)"))),
    ("Emoji", () => Equal("Привет, мир!", Display("Привет, мир! 👋🏻✨"))),
    ("Russian", () => Equal("Ёжик живёт в лесу. Температура минус пять.", Display("Ёжик живёт в лесу. Температура минус пять."))),
    ("Math", () => Equal("f(x) = x**2 + 2*x − 1; a → b; ±∞", Display("f(x) = x**2 + 2*x − 1; a → b; ±∞"))),
    ("Code", () => Equal("Пример:\nif (a ** 2 >= b) {\n    return \"*ok* 😀\";\n}", Display("**Пример:**\n```csharp\nif (a ** 2 >= b) {\n    return \"*ok* 😀\";\n}\n```"))),
    ("Raw source", () => { const string raw="**Текст** 😀"; _=Display(raw); Equal("**Текст** 😀",raw); }),
    ("Streaming display", () =>
    {
        var raw=new StringBuilder();
        foreach(var chunk in new[]{"Это **важ","ный** [те","кст](https://x.test) 😀"})raw.Append(chunk);
        Equal("Это важный текст",Display(raw.ToString()));
    }),
    ("Streaming speech boundary", () =>
    {
        var raw=new StringBuilder("Смотрите [сайт](https://example.org/a.b). Далее");
        True(ResponseTextNormalizer.TryTakeSpeechSegment(raw,out var segment),"sentence not extracted");
        Equal("Смотрите [сайт](https://example.org/a.b).",segment);
        Equal(" Далее",raw.ToString());
    }),
    ("Speech cleanup", () => Equal("Заголовок. Текст ссылка",ResponseTextNormalizer.ForSpeech("## Заголовок 😀\n**Текст** https://example.org",true))),
    ("Speech disabled", () => Equal("**Текст** 😀",ResponseTextNormalizer.ForSpeech("**Текст** 😀",false))),
    ("TTS pipeline cleanup", () => Equal("Привет эй пи ай",TtsService.PrepareForSpeech("**Привет** 😀 API",true))),
    ("TTS pipeline disabled", () => Equal("**Привет** 😀",TtsService.PrepareForSpeech("**Привет** 😀",false))),
    ("Lira voice migration", () => {var value=System.Text.Json.JsonSerializer.Deserialize<TtsPreferences>("{\"Voice\":\"xenia\",\"Pitch\":\"high\",\"Speed\":1.25,\"PauseMilliseconds\":250}")!;Equal("lira",value.Voice);True(value.Speed==1.25&&value.PauseMilliseconds==250,"legacy speed/pause lost");True(!System.Text.Json.JsonSerializer.Serialize(value).Contains("Pitch"),"unsupported pitch still serialized");}),
    ("Lira only voice", () => {True(TtsPreferences.KnownVoices.SequenceEqual(new[]{"lira"}),"other voice remains");var value=new TtsPreferences{Voice="aidar"};Equal("lira",value.Voice);}),
    ("Long TTS fragments", () => {var source=string.Join(' ',Enumerable.Repeat("Длинный ответ 😀 без потери слов",80));var parts=TtsService.SplitSpeechText(source).ToArray();True(parts.Length>1&&parts.All(x=>x.Length<=450),"fragment limit");Equal(source,string.Join(' ',parts));}),
    ("TTS Unicode boundary", () => {var source=new string('я',449)+"😀"+new string('ю',500);var parts=TtsService.SplitSpeechText(source).ToArray();Equal(source,string.Concat(parts));True(parts.All(x=>!char.IsHighSurrogate(x[^1])&&!char.IsLowSurrogate(x[0])),"split surrogate");}),
    ("Whisper stdout and stderr drained", WhisperOutputStreams),
    ("Whisper cancellation kills child", WhisperCancellationKillsChild),
    ("Independent switches", () =>
    {
        var markdownOnly=new ResponseProcessingPreferences{RemoveMarkdown=true,RemoveEmoji=false};
        Equal("Текст 😀",ResponseTextNormalizer.ForDisplay("**Текст** 😀",markdownOnly));
        var emojiOnly=new ResponseProcessingPreferences{RemoveMarkdown=false,RemoveEmoji=true};
        Equal("**Текст**",ResponseTextNormalizer.ForDisplay("**Текст** 😀",emojiOnly));
        Equal("```text\nкод 😀\n```",ResponseTextNormalizer.ForDisplay("```text\nкод 😀\n```",emojiOnly));
    }),
    ("Laboratory history round-trip", LaboratoryHistoryRoundTrip),
    ("Laboratory damaged tail", LaboratoryDamagedTail),
    ("Laboratory interrupted recovery", LaboratoryInterruptedRecovery),
    ("Laboratory project isolation", LaboratoryProjectIsolation),
    ("Laboratory latest request grouping", LaboratoryLatestRequestGrouping),
    ("Laboratory process stdout", LaboratoryProcessStdout),
    ("Laboratory process syntax error", LaboratoryProcessSyntaxError),
    ("Laboratory process runtime error", LaboratoryProcessRuntimeError),
    ("Laboratory process timeout", LaboratoryProcessTimeout),
    ("Laboratory process cancellation", LaboratoryProcessCancellation),
    ("Laboratory process denied", LaboratoryProcessDenied),
    ("Laboratory full access bypasses approval", LaboratoryFullAccessBypassesApproval),
    ("Laboratory full access preference serialization", LaboratoryFullAccessPreferenceSerialization),
    ("Microsoft runtime version requirement", MicrosoftRuntimeVersionRequirement),
    ("Microsoft terms acceptance round-trip", MicrosoftTermsAcceptanceRoundTrip),
    ("Microsoft terms extraction", MicrosoftTermsExtraction),
    ("Laboratory process absolute executable blocked", LaboratoryAbsoluteExecutableBlocked)
    ,("Laboratory expanded files and paths", LaboratoryExpandedFiles)
    ,("Laboratory shell and background", LaboratoryShellBackground)
    ,("Laboratory PowerShell and environment", LaboratoryPowerShellEnvironment)
    ,("Laboratory workspace restriction combinations", LaboratoryWorkspaceRestrictionCombinations)
    ,("Laboratory development toolchains", LaboratoryDevelopmentToolchains)
    ,("Laboratory refreshed PATH tools", LaboratoryRefreshedPathTools)
    ,("Laboratory complete process output", LaboratoryCompleteProcessOutput)
    ,("Laboratory environment passport", LaboratoryEnvironmentPassportTest)
    ,("Laboratory progress warning", LaboratoryProgressWarning)
    ,("Laboratory process access combinations", LaboratoryProcessAccessCombinations)
    ,("Laboratory tool help and Python environment", LaboratoryToolHelpAndPythonEnvironment)
};

if(Environment.GetEnvironmentVariable("BRAINBOX_INTEGRATION_TESTS")=="1")
    tests=[..tests,("Laboratory autonomous environment integration",LaboratoryAutonomousEnvironmentIntegration)];

var failed=0;
foreach(var test in tests)
{
    try{test.Body();Console.WriteLine($"PASS {test.Name}");}
    catch(Exception ex){failed++;Console.Error.WriteLine($"FAIL {test.Name}: {ex.Message}");}
}
Console.WriteLine($"{tests.Length-failed}/{tests.Length} tests passed");
return failed==0?0:1;

static string Display(string value)=>ResponseTextNormalizer.ForDisplay(value,new());
static void Equal(string expected,string actual){if(!string.Equals(expected,actual,StringComparison.Ordinal))throw new InvalidOperationException($"expected <{expected}> actual <{actual}>");}
static void True(bool value,string message){if(!value)throw new InvalidOperationException(message);}

static void MicrosoftRuntimeVersionRequirement()
{
    True(MicrosoftRuntimeRequirement.IsCompatibleVersion(new Version(14,44,35211,0)),"A supported newer runtime was rejected");
    True(MicrosoftRuntimeRequirement.IsCompatibleVersion(new Version(14,50,0,0)),"The current v14 runtime was rejected");
    True(!MicrosoftRuntimeRequirement.IsCompatibleVersion(new Version(14,39,99999,0)),"An older runtime was accepted");
    True(!MicrosoftRuntimeRequirement.IsCompatibleVersion(null),"An unversioned runtime was accepted");
    var missingDirectory=Path.Combine(Path.GetTempPath(),"BrainBox-MissingRuntime-"+Guid.NewGuid().ToString("N"));
    True(!MicrosoftRuntimeRequirement.IsCompatibleSystemRuntime(missingDirectory),"A missing system runtime was reported as installed");
}

static void MicrosoftTermsAcceptanceRoundTrip()
{
    var path=Path.Combine(Path.GetTempPath(),"BrainBox-Consent-"+Guid.NewGuid().ToString("N"),"terms.json");
    try
    {
        True(!MicrosoftRuntimeTermsAcceptance.HasAccepted(path),"Consent should be absent before acceptance");
        True(MicrosoftRuntimeTermsAcceptance.RecordAcceptance(path),"Consent record could not be saved");
        True(MicrosoftRuntimeTermsAcceptance.HasAccepted(path),"Saved consent was not restored");
        File.WriteAllText(path,"broken json");
        True(!MicrosoftRuntimeTermsAcceptance.HasAccepted(path),"Corrupt consent must require acceptance again");
    }
    finally { try { Directory.Delete(Path.GetDirectoryName(path)!,true); } catch { } }
}

static void MicrosoftTermsExtraction()
{
    var source="""
        Other license text.

        Additional Conditions for this Windows binary build
        ---------------------------------------------------
        If you further distribute programs that include the Microsoft Distributable Code, you must require distributors and external end users to agree to terms that protect the Microsoft Distributable Code at least as much as Microsoft's own requirements.

        Redistribution of the Windows binary build of the Python interpreter complies, provided that you do not alter notices.
        These restrictions apply only to that code, not to Python itself or any programs running on the Python interpreter. Libraries are governed by other licenses as marked.

        --------------------------------------------------------------------------
        Following license text.
        """;
    var extracted=MicrosoftRuntimeTermsAcceptance.ExtractTerms(source);
    True(extracted.Contains("external end users to agree to terms"),"User agreement condition was omitted");
    True(extracted.Contains("These restrictions apply only"),"Scope and restrictions were omitted");
    True(!extracted.Contains("Following license text"),"Unrelated license text was included");
    var bundledLicense=Environment.GetEnvironmentVariable("BRAINBOX_TEST_CPYTHON_LICENSE");
    if(!string.IsNullOrWhiteSpace(bundledLicense))
    {
        var actual=MicrosoftRuntimeTermsAcceptance.ExtractTerms(File.ReadAllText(bundledLicense));
        True(actual.Contains("external end users to agree to terms"),"Bundled CPython end-user agreement condition was omitted");
        True(actual.Contains("malicious, deceptive or")&&actual.Contains("unlawful programs."),"Bundled CPython restrictions were not all presented");
    }
}

static void WhisperOutputStreams()
{
    using var process=new System.Diagnostics.Process{StartInfo=new System.Diagnostics.ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
    process.StartInfo.ArgumentList.Add("/c");process.StartInfo.ArgumentList.Add("echo transcript & echo diagnostic 1>&2");
    True(process.Start(),"process did not start");var output=WhisperService.ReadProcessOutputAsync(process,CancellationToken.None).GetAwaiter().GetResult();
    Equal("transcript",output.Trim());True(process.ExitCode==0,"Whisper command exited unsuccessfully");
}

static void WhisperCancellationKillsChild()
{
    using var process=new System.Diagnostics.Process{StartInfo=new System.Diagnostics.ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}};
    process.StartInfo.ArgumentList.Add("/c");process.StartInfo.ArgumentList.Add("ping 127.0.0.1 -n 30 > nul & echo late");
    True(process.Start(),"process did not start");using var cancellation=new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
    try{WhisperService.ReadProcessOutputAsync(process,cancellation.Token).GetAwaiter().GetResult();throw new InvalidOperationException("cancellation was ignored");}
    catch(OperationCanceledException){True(process.HasExited,"child process survived cancellation");}
}

static void LaboratoryHistoryRoundTrip()
{
    WithLaboratory((root,history)=>
    {
        var correlation=Guid.NewGuid();var large=new string('Ж',1200);var first=new LaboratoryWorkspace(root,history);
        first.RecordOperation(new LaboratoryOperation{CorrelationId=correlation,Actor="Модель",ModelName="Афина · 9B",Tool="write_file",Status="Requested",Target="main.py",Parameters="{\"content\":\"полный текст\"}",Result="Запрос"});
        first.RecordOperation(new LaboratoryOperation{CorrelationId=correlation,Actor="BrainBox",ModelName="Афина · 9B",Tool="write_file",Status="Succeeded",Target="main.py",Parameters="{\"content\":\"полный текст\"}",Result=large,After=large});
        var restored=new LaboratoryWorkspace(root,history);True(restored.Operations.Count==2,"history count");True(restored.Operations[0].CorrelationId==correlation,"correlation id");Equal("Афина · 9B",restored.Operations[0].ModelName);Equal(large,restored.Operations[1].Result);Equal(large,restored.Operations[1].After!);True(restored.Operations[1].Sequence>restored.Operations[0].Sequence,"sequence order");
    });
}

static void LaboratoryDamagedTail()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);workspace.RecordOperation(new LaboratoryOperation{CorrelationId=Guid.NewGuid(),Actor="BrainBox",ModelName="Модель",Tool="list_files",Status="Succeeded",Result="OK"});
        var store=new LaboratoryHistoryStore(new DirectoryInfo(root).Name,root,history);File.AppendAllText(store.OperationsPath,"{повреждённая последняя строка\n");
        var restored=new LaboratoryWorkspace(root,history);True(restored.Operations.Count==1,"valid history was not restored");True(!string.IsNullOrWhiteSpace(restored.HistoryWarning),"corruption warning missing");
    });
}

static void LaboratoryInterruptedRecovery()
{
    WithLaboratory((root,history)=>
    {
        var correlation=Guid.NewGuid();var first=new LaboratoryWorkspace(root,history);first.RecordOperation(new LaboratoryOperation{CorrelationId=correlation,Actor="Модель",ModelName="Ministral",Tool="write_file",Status="Requested",Target="a.py",Result="Запрос"});
        var restored=new LaboratoryWorkspace(root,history);True(restored.Operations.Count==2,"interrupted record missing");Equal("Interrupted",restored.Operations[1].Status);True(restored.Operations[1].CorrelationId==correlation,"interrupted correlation");
        var restoredAgain=new LaboratoryWorkspace(root,history);True(restoredAgain.Operations.Count==2,"interrupted record duplicated");
    });
}

static void LaboratoryProjectIsolation()
{
    var basePath=Path.Combine(Path.GetTempPath(),"BrainBox-HistoryTests-"+Guid.NewGuid().ToString("N"));var history=Path.Combine(basePath,"History");var rootA=Path.Combine(basePath,"Projects","A");var rootB=Path.Combine(basePath,"Projects","B");
    try
    {
        var a=new LaboratoryWorkspace(rootA,history);var b=new LaboratoryWorkspace(rootB,history);a.RecordOperation(new LaboratoryOperation{CorrelationId=Guid.NewGuid(),Actor="BrainBox",ModelName="A",Tool="list_files",Status="Succeeded",Result="A"});b.RecordOperation(new LaboratoryOperation{CorrelationId=Guid.NewGuid(),Actor="BrainBox",ModelName="B",Tool="list_files",Status="Succeeded",Result="B"});
        var restoredA=new LaboratoryWorkspace(rootA,history);var restoredB=new LaboratoryWorkspace(rootB,history);True(restoredA.Operations.Count==1&&restoredB.Operations.Count==1,"project histories mixed");Equal("A",restoredA.Operations[0].Result);Equal("B",restoredB.Operations[0].Result);
    }
    finally{try{Directory.Delete(basePath,true);}catch{}}
}

static void LaboratoryLatestRequestGrouping()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var firstRequest=Guid.NewGuid();var secondRequest=Guid.NewGuid();var secondCorrelation=Guid.NewGuid();
        workspace.RecordOperation(new LaboratoryOperation{RequestId=firstRequest,CorrelationId=Guid.NewGuid(),Actor="BrainBox",ModelName="A",Tool="read_file",Status="Succeeded",Result="first"});
        workspace.RecordOperation(new LaboratoryOperation{RequestId=secondRequest,CorrelationId=secondCorrelation,Actor="Модель",ModelName="A",Tool="write_file",Status="Requested",Result="Запрос"});
        workspace.RecordOperation(new LaboratoryOperation{RequestId=secondRequest,CorrelationId=secondCorrelation,Actor="BrainBox",ModelName="A",Tool="write_file",Status="Succeeded",Result="second"});
        var latest=workspace.LatestRequestOperations();True(latest.Count==2,"latest request operation count");True(latest.All(x=>x.RequestId==secondRequest),"operations from different requests were mixed");
        var restored=new LaboratoryWorkspace(root,history);var restoredLatest=restored.LatestRequestOperations();True(restoredLatest.Count==2,"latest request grouping was not restored");True(restoredLatest.All(x=>x.RequestId==secondRequest),"restored request id mismatch");
    });
}

static void LaboratoryProcessStdout()=>WithProcessRunner((runner,root)=>
{
    var result=Run(runner,"""{"executable":"python","arguments":["-c","print('Привет из процесса')"],"timeout_seconds":10}""");
    True(!result.IsError,"successful process marked as error");True(result.Text.Contains("EXIT_CODE: 0"),"exit code missing");True(result.Text.Contains("Привет из процесса"),"stdout missing");Equal("Succeeded",result.Status!);
});

static void LaboratoryProcessSyntaxError()=>WithProcessRunner((runner,root)=>
{
    File.WriteAllText(Path.Combine(root,"bad.py"),"def broken(:\n    pass\n");var result=Run(runner,"""{"executable":"python","arguments":["-m","py_compile","bad.py"],"timeout_seconds":10}""");
    True(result.IsError,"syntax error was accepted");True(result.Text.Contains("SyntaxError"),"syntax diagnostics missing");True(result.Text.Contains("EXIT_CODE:"),"exit code missing");
});

static void LaboratoryProcessRuntimeError()=>WithProcessRunner((runner,root)=>
{
    File.WriteAllText(Path.Combine(root,"boom.py"),"raise RuntimeError('boom')\n");var result=Run(runner,"""{"executable":"python","arguments":["boom.py"],"timeout_seconds":10}""");
    True(result.IsError,"runtime exception was accepted");True(result.Text.Contains("RuntimeError: boom"),"stderr missing");
});

static void LaboratoryProcessTimeout()=>WithProcessRunner((runner,root)=>
{
    var result=Run(runner,"""{"executable":"python","arguments":["-c","import time; time.sleep(30)"],"timeout_seconds":1}""");
    Equal("TimedOut",result.Status!);True(result.IsError,"timeout was accepted");True(result.Text.Contains("TIMEOUT:"),"timeout diagnostics missing");
});

static void LaboratoryProcessCancellation()=>WithProcessRunner((runner,root)=>
{
    using var cancellation=new CancellationTokenSource(TimeSpan.FromMilliseconds(300));var result=Run(runner,"""{"executable":"python","arguments":["-c","import time; time.sleep(30)"],"timeout_seconds":30}""",cancellation.Token);
    Equal("Cancelled",result.Status!);True(result.Text.Contains("CANCELLED:"),"cancellation diagnostics missing");
});

static void LaboratoryProcessDenied()=>WithProcessRunner((runner,root)=>
{
    using var document=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","print('must not run')"]}""");var result=runner.RunAsync(document.RootElement,(_,_)=>Task.FromResult(false),CancellationToken.None).GetAwaiter().GetResult();Equal("Denied",result.Status!);True(result.IsError,"denial was accepted");
});

static void LaboratoryFullAccessBypassesApproval()=>WithProcessRunner((runner,root)=>
{
    using var document=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","print('full-access-ok')"]}""");var approvalCalled=false;var result=runner.RunAsync(document.RootElement,(_,_)=>{approvalCalled=true;return Task.FromResult(false);},CancellationToken.None,true).GetAwaiter().GetResult();True(!approvalCalled,"approval callback was called in full access mode");True(!result.IsError,"full access process failed");True(result.Text.Contains("full-access-ok"),"full access stdout missing");
});

static void LaboratoryFullAccessPreferenceSerialization()
{
    var source=new AppPreferences{LaboratoryFullAccessEnabled=true};var json=System.Text.Json.JsonSerializer.Serialize(source);var restored=System.Text.Json.JsonSerializer.Deserialize<AppPreferences>(json)??throw new InvalidOperationException("preference deserialize failed");True(restored.LaboratoryFullAccessEnabled,"full access preference was not restored");
}

static void LaboratoryAbsoluteExecutableBlocked()=>WithProcessRunner((runner,root)=>
{
    using var document=System.Text.Json.JsonDocument.Parse("""{"executable":"C:\\\\Windows\\\\System32\\\\cmd.exe","arguments":[]}""");var blocked=false;try{_=runner.RunAsync(document.RootElement,(_,_)=>Task.FromResult(true),CancellationToken.None).GetAwaiter().GetResult();}catch(InvalidOperationException){blocked=true;}True(blocked,"absolute executable path was accepted");
});

static LaboratoryToolResult Run(LaboratoryProcessRunner runner,string json,CancellationToken token=default)
{
    using var document=System.Text.Json.JsonDocument.Parse(json);return runner.RunAsync(document.RootElement,(_,_)=>Task.FromResult(true),token).GetAwaiter().GetResult();
}

static void WithProcessRunner(Action<LaboratoryProcessRunner,string> test)
{
    var root=Path.Combine(Path.GetTempPath(),"BrainBox-ProcessTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);try{test(new LaboratoryProcessRunner(root),root);}finally{try{Directory.Delete(root,true);}catch{}}
}

static void LaboratoryExpandedFiles()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);
        System.Text.Json.JsonElement Args(string json)=>System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
        True(!workspace.Execute("write_file",Args("{\"path\":\"a.txt\",\"content\":\"alpha\\nbeta\"}")).IsError,"write failed");
        True(workspace.Execute("read_lines",Args("{\"path\":\"a.txt\",\"start_line\":2}")).Text.Contains("beta"),"range read failed");
        True(!workspace.Execute("copy_path",Args("{\"source_path\":\"a.txt\",\"destination_path\":\"b.txt\"}")).IsError,"copy failed");
        True(!workspace.Execute("apply_patch",Args("{\"path\":\"b.txt\",\"old_text\":\"beta\",\"new_text\":\"gamma\"}")).IsError,"patch failed");
        True(workspace.Execute("compare_files",Args("{\"left_path\":\"a.txt\",\"right_path\":\"b.txt\"}")).Text.Contains("gamma"),"compare failed");
        True(!workspace.Execute("move_path",Args("{\"source_path\":\"b.txt\",\"destination_path\":\"c.txt\"}")).IsError,"move failed");
        True(workspace.Execute("read_file",Args("{\"path\":\"c.txt\"}")).Text.Contains("gamma"),"moved content missing");
    });
}

static void LaboratoryShellBackground()
{
    WithProcessRunner((runner,root)=>
    {
        using var shell=System.Text.Json.JsonDocument.Parse("{\"executable\":\"cmd.exe\",\"arguments\":[\"/d\",\"/s\",\"/c\",\"echo ready | findstr ready\"],\"timeout_seconds\":5}");
        var result=runner.RunAsync(shell.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(!result.IsError&&result.Text.Contains("ready"),"shell pipeline failed");
        using var background=System.Text.Json.JsonDocument.Parse("{\"executable\":\"cmd.exe\",\"arguments\":[\"/d\",\"/s\",\"/c\",\"ping -n 20 127.0.0.1 >nul\"],\"background\":true}");
        var started=runner.RunAsync(background.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(started.Status=="Running","background did not start");
        var pid=int.Parse(started.Text.Split("pid=")[1]);using var control=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{pid}));
        True(runner.Status(control.RootElement).Text.Contains("Running"),"background status missing");
        True(!runner.Output(control.RootElement).IsError,"background output unavailable");
        True(!runner.StopAsync(control.RootElement).GetAwaiter().GetResult().IsError,"background stop failed");
    });
}

static void LaboratoryPowerShellEnvironment()
{
    WithProcessRunner((runner,root)=>
    {
        var payload=new {executable="powershell.exe",arguments=new[]{"-NoProfile","-Command","$input | ForEach-Object { $_ + ':' + $env:BRAINBOX_TEST_VALUE }"},stdin="hello\n",environment=new Dictionary<string,string>{{"BRAINBOX_TEST_VALUE","ready"}},timeout_seconds=15};
        using var args=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(payload));
        var result=runner.RunAsync(args.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(!result.IsError&&result.Text.Contains("hello:ready"),"PowerShell stdin/environment failed: "+result.Text);
    });
}

static void LaboratoryWorkspaceRestrictionCombinations()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);var outside=Path.Combine(Path.GetDirectoryName(root)!,"outside.txt");
        using var args=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{path=outside,content="test"}));
        foreach(var fullAccess in new[]{false,true})
        {
            workspace.RestrictToWorkspace=true;True(workspace.Execute("write_file",args.RootElement).IsError,"restricted absolute path allowed");
            workspace.RestrictToWorkspace=false;
            if(!File.Exists(outside))True(!workspace.Execute("write_file",args.RootElement).IsError,"unrestricted absolute path blocked");
            True(File.ReadAllText(outside)=="test","outside content wrong");
        }
    });
}

static void LaboratoryDevelopmentToolchains()
{
    WithProcessRunner((runner,root)=>
    {
        foreach(var (executable,arguments,expected) in new[]{
            ("python",new[]{"-c","print('python-ready')"},"python-ready"),
            ("node",new[]{"-e","console.log('node-ready')"},"node-ready"),
            ("dotnet",new[]{"--version"},".")})
        {
            using var json=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable,arguments,timeout_seconds=30}));
            var result=runner.RunAsync(json.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
            True(!result.IsError&&result.Text.Contains(expected),$"{executable} failed: {result.Text}");
        }
    });
}

static void LaboratoryRefreshedPathTools()
{
    WithProcessRunner((runner,root)=>
    {
        foreach(var executable in new[]{"uv","node","npm","pip","git","curl","dotnet"})
        {
            var args=executable=="curl"?new[]{"--version"}:new[]{"--version"};
            using var json=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable,arguments=args,timeout_seconds=30}));
            var result=runner.RunAsync(json.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
            True(!result.IsError,$"{executable} unavailable through laboratory: {result.Text}");
        }
    });
}

static void LaboratoryCompleteProcessOutput()
{
    WithProcessRunner((runner,root)=>
    {
        using var request=System.Text.Json.JsonDocument.Parse("""{"executable":"python","arguments":["-c","print('BEGIN'); print('x' * 100000); print('END')"],"timeout_seconds":30}""");
        var result=runner.RunAsync(request.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        True(!result.IsError,"long process failed");
        var line=result.Text.Split('\n').First(x=>x.StartsWith("STDOUT_FILE: "));
        var path=line["STDOUT_FILE: ".Length..].Trim();
        True(File.Exists(path),"full output file missing");
        var full=File.ReadAllText(path);
        True(full.StartsWith("BEGIN")&&full.Contains("END")&&full.Length>100000,"full output was truncated");
        True(result.Text.Contains("middle omitted")&&result.Text.Contains("END"),"preview lost end of output");
        File.Delete(path);
        var errorLine=result.Text.Split('\n').First(x=>x.StartsWith("STDERR_FILE: "));
        File.Delete(errorLine["STDERR_FILE: ".Length..].Trim());
    });
}

static void LaboratoryEnvironmentPassportTest()
{
    var passport=LaboratoryEnvironmentPassport.CreateAsync(CancellationToken.None).GetAwaiter().GetResult();
    True(passport.Text.Contains("python:")&&passport.Text.Contains("uv:")&&passport.Text.Contains("cmd:"),"environment inventory incomplete");
    True(passport.Text.Contains("Python 3.12")||passport.Text.Contains("3.12"),"managed Python not listed");
}

static void LaboratoryProgressWarning()
{
    var monitor=new LaboratoryActionMonitor();
    True(monitor.Observe("run_process","attempt A","ERROR: build failed",true)==null,"first failure warned");
    True(monitor.Observe("process_status","pid 1","STATUS: Running",false)==null,"polling warned");
    True(monitor.Observe("run_process","attempt B","ERROR: build failed",true)==null,"second failure warned");
    True(monitor.Observe("run_process","attempt C","ERROR: build failed",true)!=null,"repeat failure not detected");
    True(monitor.Observe("write_file","file A","OK",false)==null,"success warned");
    True(monitor.Observe("run_process","attempt D","ERROR: build failed",true)==null,"progress did not reset warning");
}

static void LaboratoryProcessAccessCombinations()
{
    WithProcessRunner((runner,root)=>
    {
        using var request=System.Text.Json.JsonDocument.Parse("""{"executable":"cmd.exe","arguments":["/d","/c","echo access-ready"],"timeout_seconds":10}""");
        foreach(var restricted in new[]{true,false})
        foreach(var fullAccess in new[]{true,false})
        {
            var approvalCalls=0;
            LaboratoryToolResult? result=null;
            try{result=runner.RunAsync(request.RootElement,(_,_)=>{approvalCalls++;return Task.FromResult(true);},CancellationToken.None,fullAccess,restricted).GetAwaiter().GetResult();}
            catch(InvalidOperationException) when(restricted){}
            if(restricted){True(result==null,"restricted CMD unexpectedly ran");True(approvalCalls==0,"blocked program requested approval");}
            else{True(result!=null&&!result.IsError&&result.Text.Contains("access-ready"),"unrestricted CMD failed");True(approvalCalls==(fullAccess?0:1),"approval state mismatch");}
        }
    });
}

static void LaboratoryToolHelpAndPythonEnvironment()
{
    WithLaboratory((root,history)=>
    {
        var workspace=new LaboratoryWorkspace(root,history);
        LaboratoryToolResult Execute(string name,string json)
        {using var args=System.Text.Json.JsonDocument.Parse(json);return workspace.Execute(name,args.RootElement);}
        var discover=Execute("python_environment","""{"action":"discover"}""");
        True(!discover.IsError&&discover.Text.Contains("3.12"),"managed Python discovery failed: "+discover.Text);
        var help=Execute("tool_help","""{"executable":"uv","topic":"venv"}""");
        True(!help.IsError&&help.Text.Contains("--python"),"uv help missing expected options");
        var create=Execute("python_environment","""{"action":"create","python_version":"3.12"}""");
        True(!create.IsError&&File.Exists(Path.Combine(root,".venv","Scripts","python.exe")),"project venv was not created: "+create.Text);
        var install=Execute("python_environment","""{"action":"install","packages":["colorama"]}""");
        True(!install.IsError,"dependency installation failed: "+install.Text);
        var run=Execute("python_environment","""{"action":"run","arguments":["-c","import sys, colorama; print(sys.executable); print('environment-ok')"]}""");
        True(!run.IsError&&run.Text.Contains("environment-ok")&&run.Text.Contains(Path.Combine(root,".venv")),"project interpreter was not used: "+run.Text);
    });
}

static void LaboratoryAutonomousEnvironmentIntegration()
{
    WithProcessRunner((runner,root)=>
    {
        LaboratoryToolResult Run(string executable,string[] arguments,int timeout=600)
        {
            using var json=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new{executable,arguments,timeout_seconds=timeout}));
            return runner.RunAsync(json.RootElement,null,CancellationToken.None,true,false).GetAwaiter().GetResult();
        }
        void Success(string label,LaboratoryToolResult result)=>True(!result.IsError,$"{label}: {result.Text}");
        Success("uv python install",Run("uv",["python","install","3.12"]));
        Success("uv venv",Run("uv",["venv","--python","3.12",".venv"]));
        var interpreter=Path.Combine(root,".venv","Scripts","python.exe");
        Success("uv pip install",Run("uv",["pip","install","--python",interpreter,"colorama"]));
        Success("import external library",Run(interpreter,["-c","import colorama; print('isolated-ready')"]));
        var failed=Run("uv",["pip","install","--python",interpreter,"brainbox-nonexistent-package-123456789","--offline"],30);
        True(failed.IsError&&failed.Text.Contains("EXIT_CODE:"),"dependency failure was not diagnosed");
        var downloaded=Path.Combine(root,"downloaded-license.txt");
        Success("curl download",Run("curl",["-L","--fail","-o",downloaded,"https://raw.githubusercontent.com/astral-sh/uv/main/LICENSE-MIT"],60));
        True(File.Exists(downloaded)&&new FileInfo(downloaded).Length>0,"downloaded file missing");
        var zip=Path.Combine(root,"sample.zip");
        using(var archive=System.IO.Compression.ZipFile.Open(zip,System.IO.Compression.ZipArchiveMode.Create))
        {var entry=archive.CreateEntry("sample.txt");using var writer=new StreamWriter(entry.Open());writer.Write("archive-ready");}
        Success("tar extract",Run("tar",["-xf",zip]));
        True(File.ReadAllText(Path.Combine(root,"sample.txt"))=="archive-ready","archive content incorrect");
    });
}

static void WithLaboratory(Action<string,string> test)
{
    var basePath=Path.Combine(Path.GetTempPath(),"BrainBox-HistoryTests-"+Guid.NewGuid().ToString("N"));var root=Path.Combine(basePath,"Projects","Default");var history=Path.Combine(basePath,"History");
    try{test(root,history);}finally{try{Directory.Delete(basePath,true);}catch{}}
}
