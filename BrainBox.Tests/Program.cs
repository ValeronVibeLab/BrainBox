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
};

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

static void WithLaboratory(Action<string,string> test)
{
    var basePath=Path.Combine(Path.GetTempPath(),"BrainBox-HistoryTests-"+Guid.NewGuid().ToString("N"));var root=Path.Combine(basePath,"Projects","Default");var history=Path.Combine(basePath,"History");
    try{test(root,history);}finally{try{Directory.Delete(basePath,true);}catch{}}
}
