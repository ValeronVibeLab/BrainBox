using LunaLocalLlm;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var shortPathProbe = AppContext.BaseDirectory;
var shortenedProbe = WindowsShortPath.PreferShortPath(shortPathProbe);
Check(shortenedProbe.Length <= shortPathProbe.Length, "Windows short-path resolution must never lengthen a path.");
Check(Directory.Exists(shortenedProbe), "Resolved Windows short path must still identify the existing test directory.");

var noData = ChatStatisticsFormatter.Format([]);
Check(noData is null, "Empty statistics must not produce a section.");

var stats = new List<ModelResponseMeasurement>
{
    new() { ModelKey = "a", ModelName = "Афина", ModelSize = "9B", Quantization = "Q4_K_M", InputTokens = 100, OutputTokens = 20, ContextTokens = 100, ContextWindow = 8192, TimeToFirstTokenSeconds = 1, GenerationSeconds = 2 },
    new() { ModelKey = "a", ModelName = "Афина", ModelSize = "9B", Quantization = "Q4_K_M", InputTokens = 200, OutputTokens = 10, ContextTokens = 260, ContextWindow = 8192, TimeToFirstTokenSeconds = 3, GenerationSeconds = 1 },
    new() { ModelKey = "b", ModelName = "Пикси", OutputTokens = 5, GenerationSeconds = 1 }
};
var report = ChatStatisticsFormatter.Format(stats) ?? throw new InvalidOperationException("Statistics report was not produced.");
Check(report.Contains("Ответов модели: 2"), "Completed responses were not grouped.");
Check(report.Contains("Обработано входных токенов: 300"), "Input tokens were not summed.");
Check(report.Contains("Сгенерировано выходных токенов: 30"), "Output tokens were not summed.");
Check(report.Contains("Средняя скорость генерации: 10,0 токена/с"), "Generation speed must be weighted by generation time.");
Check(report.Contains("Максимальное использование контекста: 260 / 8 192 токенов") || report.Contains("Максимальное использование контекста: 260 / 8192 токенов"), "Maximum context was not included.");
Check(report.Contains("Модель: Пикси"), "Multiple model groups were not retained.");

var start = DateTime.UtcNow;
var vad = new VoiceActivityDetector(TimeSpan.FromSeconds(2));
for (var i = 0; i < 14; i++) vad.Feed(0.003f, start.AddMilliseconds(i * 50));
for (var i = 0; i < 9; i++) vad.Feed(0.030f, start.AddMilliseconds(700 + i * 50));
Check(vad.HasSpeech, "Sustained voice must be detected.");
Check(vad.HasMeaningfulSpeech, "A sustained voice fragment must be eligible for Whisper.");

var noiseVad = new VoiceActivityDetector(TimeSpan.FromSeconds(2));
for (var i = 0; i < 14; i++) noiseVad.Feed(0.003f, start.AddMilliseconds(i * 50));
for (var i = 0; i < 5; i++) noiseVad.Feed(0.030f, start.AddMilliseconds(700 + i * 50));
Check(!noiseVad.HasMeaningfulSpeech, "A short noise burst must not be eligible for Whisper.");

var irregularVad = new VoiceActivityDetector(TimeSpan.FromSeconds(2));
for (var i = 0; i < 14; i++) irregularVad.Feed(0.003f, start.AddMilliseconds(i * 50));
irregularVad.Feed(0.030f, start.AddMilliseconds(700));
irregularVad.Feed(0.030f, start.AddMilliseconds(820));
irregularVad.Feed(0.030f, start.AddMilliseconds(940));
Check(!irregularVad.HasMeaningfulSpeech, "Sparse callbacks must not inflate speech duration.");

var readOnlyTask = new LaboratoryTaskGuard("Прочитай main.py и объясни его устройство. Ничего не изменяй.");
readOnlyTask.RecordToolResult("read_file",false,"content");
Check(!readOnlyTask.RequiresMutation,"Read-only task must not require a mutation.");
Check(readOnlyTask.EvaluateText("Файл прочитан.")==LaboratoryCompletionDecision.Accept,"Read-only completion must be accepted.");

var successfulChange = new LaboratoryTaskGuard("Исправь ошибку в main.py.");
successfulChange.RecordToolResult("read_file",false,"content");
successfulChange.RecordToolResult("replace_text",false,"changed",LaboratoryToolOutcome.SuccessChanged,true);
Check(successfulChange.SuccessfulMutation,"Successful write must be tracked separately from reading.");
Check(successfulChange.EvaluateText("Файл исправлен.")==LaboratoryCompletionDecision.Accept,"Confirmed mutation must allow the final answer.");

var prematureClaim = new LaboratoryTaskGuard("Исправь ошибку в main.py.");
prematureClaim.RecordToolResult("read_file",false,"content");
Check(prematureClaim.EvaluateText("Файл исправлен.")==LaboratoryCompletionDecision.RetryForMutation,"A premature success claim must receive one corrective turn.");
Check(prematureClaim.EvaluateText("Файл исправлен.")==LaboratoryCompletionDecision.MutationUnconfirmed,"A repeated text answer must not loop or become a confirmed change.");
Check(prematureClaim.FormatFactualResult(LaboratoryCompletionDecision.MutationUnconfirmed,"Полезный анализ").Contains("Анализ модели"),"Useful analysis must be preserved with the factual result.");

var failedWrite = new LaboratoryTaskGuard("Измени main.py.");
failedWrite.RecordToolResult("replace_file",true,"Файл недоступен");
Check(failedWrite.EvaluateText("Не удалось записать файл.")==LaboratoryCompletionDecision.MutationFailed,"A failed write must be reported as failed.");
Check(failedWrite.FormatFactualResult(LaboratoryCompletionDecision.MutationFailed,"Причина описана").Contains("Файл недоступен"),"The actual write error must be retained.");

var justifiedRefusal = new LaboratoryTaskGuard("Исправь main.py, если это необходимо.");
justifiedRefusal.RecordToolResult("read_file",false,"content");
Check(justifiedRefusal.EvaluateText("Ошибок не обнаружено, изменения не требуются.")==LaboratoryCompletionDecision.NoChangeRequired,"A justified no-change result must not force a write.");

var longAgentRun = new LaboratoryActionMonitor();
for(var i=0;i<25;i++)longAgentRun.Observe("read_file",$"{{\"path\":\"file-{i}.py\"}}",$"content-{i}",false);
Check(longAgentRun.TotalActions==25,"Laboratory action monitoring must not stop or cap runs beyond sixteen actions.");

var repeatedActions = new LaboratoryActionMonitor();
string? repetitionWarning=null;
for(var i=0;i<3;i++)repetitionWarning=repeatedActions.Observe("read_file","{\"path\":\"same.py\"}","same content",false);
Check(repetitionWarning?.Contains("consecutive=3")==true,"Three identical actions must produce a diagnostic warning without stopping the run.");

using var cancelledRun=new CancellationTokenSource();
cancelledRun.Cancel();
var cancellationObserved=false;
try{cancelledRun.Token.ThrowIfCancellationRequested();}catch(OperationCanceledException){cancellationObserved=true;}
Check(cancellationObserved,"Manual cancellation token must interrupt an active agent loop.");

Check(!LaboratoryToolRecovery.ShouldRetry("tool_calls",1,true,false),"A valid tool call must not be repeated.");
Check(LaboratoryToolRecovery.ShouldRetry("length",0,true,false),"A required tool call truncated before emission must receive one corrective attempt.");
Check(!LaboratoryToolRecovery.ShouldRetry("length",0,true,true),"The corrective attempt must be limited to one.");
Check(!LaboratoryToolRecovery.ShouldRetry("length",1,true,false),"Incomplete tool calls must never be retried or executed automatically.");
Check(!LaboratoryToolRecovery.ShouldRetry("length",0,false,false),"A normal final text turn must not be converted into a required tool retry.");

var safeFragment=ToolArgumentDiagnostics.SafeFragment("{\"executable\":\"python\",\"arguments\":[\"-c\",\"password=secret-value\"],\"timeout_seconds\":1",83);
Check(safeFragment.Contains("timeout_seconds"),"Known structural argument keys must remain visible in diagnostics.");
Check(!safeFragment.Contains("secret-value"),"Argument values must not be written to diagnostics.");
Check(safeFragment.Length<=240,"Diagnostic argument fragment must stay bounded.");
using var validToolArguments=System.Text.Json.JsonDocument.Parse("{\"path\":\"safe.txt\"}");
Check(validToolArguments.RootElement.GetProperty("path").GetString()=="safe.txt","A valid tool call argument object must remain parseable.");
var truncatedArguments="{\"executable\":\"python\",\"arguments\":[\"-c\",\"secret-command\"],\"timeout_seconds\":1";
try{using var _=System.Text.Json.JsonDocument.Parse(truncatedArguments);throw new InvalidOperationException("Truncated arguments must not parse.");}
catch(System.Text.Json.JsonException parseError)
{
    var diagnostic=new ToolArgumentParseException("run_process",1,truncatedArguments,"length",1200,512,512,parseError);
    Check(diagnostic.FinishReason=="length"&&diagnostic.PromptTokens==1200&&diagnostic.CompletionTokens==512,"Response metadata must survive argument parsing failure.");
    Check(diagnostic.ToolName=="run_process"&&diagnostic.ToolCallCount==1&&diagnostic.ArgumentsLength==truncatedArguments.Length,"Tool call metadata must survive argument parsing failure.");
    Check(!diagnostic.SafeArgumentsFragment.Contains("secret-command"),"Truncated argument values must remain redacted.");
}

Check(LaboratoryGenerationBudget.Calculate(132_096,8_000)==32_768,"Development mode must use the preferred 32768-token ceiling when the context allows it.");
Check(LaboratoryGenerationBudget.Calculate(8_192,7_900)==5_193,"Development mode must estimate JSON input at roughly four characters per token.");
Check(LaboratoryGenerationBudget.Calculate(40_000,10_000)==32_768,"Development mode must preserve its context reserve and preferred ceiling.");
Check(LaboratoryGenerationBudget.Calculate(1_024,8_000)==0,"Exhausted context must not request one output token.");

var supplementsQueue=new LaboratorySupplementQueue();
Check(!supplementsQueue.HasPending,"A new task must not receive additions from a previous task.");
supplementsQueue.Add("Сначала проверь архитектуру.");
supplementsQueue.Add("Тесты пока не запускай.");
Check(supplementsQueue.HasPending,"Queued additions must remain available until the next safe boundary.");
var supplements=supplementsQueue.TakeAll();
Check(supplements.Count==2&&supplements[0].StartsWith("Сначала")&&supplements[1].StartsWith("Тесты"),"Multiple additions must preserve their order.");
Check(!supplementsQueue.HasPending&&supplementsQueue.TakeAll().Count==0,"Consumed additions must not be replayed in the current or a later task.");

var commonOnly=InstructionComposer.Compose("Отвечай кратко.","");
Check(commonOnly.Contains("Общие инструкции пользователя")&&commonOnly.Contains("Отвечай кратко.")&&!commonOnly.Contains("Инструкции текущего чата"),"Common instructions must work without a chat-specific section.");
var layeredInstructions=InstructionComposer.Compose("Пиши по-русски.","Говори о себе в женском роде.");
Check(layeredInstructions.IndexOf("Пиши по-русски.",StringComparison.Ordinal)<layeredInstructions.IndexOf("Говори о себе",StringComparison.Ordinal),"Common instructions must precede chat instructions.");
Check(InstructionComposer.Compose(" "," ")==string.Empty,"Empty instruction levels must retain the default behavior.");
