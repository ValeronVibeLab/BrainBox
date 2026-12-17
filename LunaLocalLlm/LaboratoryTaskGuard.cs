using System.Text.RegularExpressions;

namespace LunaLocalLlm;

public enum LaboratoryCompletionDecision
{
    Accept,
    RetryForMutation,
    NoChangeRequired,
    MutationFailed,
    MutationUnconfirmed,
    ExecutionDenied,
    TestsFailed,
    TestsUnconfirmed
}

public sealed class LaboratoryTaskGuard
{
    static readonly HashSet<string> MutatingTools=new(StringComparer.OrdinalIgnoreCase)
    {
        "write_file","replace_text","replace_file","apply_patch","copy_path","move_path","delete_directory","delete_file","move_file","create_directory"
    };

    static readonly Regex MutationRequest=new(
        @"\b(исправ\w*|измени\w*|изменить|внеси\w*|запиши\w*|создай\w*|удали\w*|перемести\w*|переименуй\w*|добавь\w*|замени\w*|обнови\w*|перепиши\w*|реализуй\w*|fix(?:es|ed|ing)?|change(?:s|d|ing)?|modify\w*|write\w*|create\w*|delete\w*|remove\w*|move\w*|rename\w*|replace\w*|update\w*)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    static readonly Regex ReadOnlyRequest=new(
        @"(ничего\s+не\s+измен|не\s+(?:изменяй|изменять|вноси|исправляй|создавай|удаляй)|без\s+изменени|только\s+(?:прочитай|чтение|проанализируй|анализ|объясни)|do\s+not\s+(?:change|modify|write|create|delete)|without\s+(?:changes|modifying)|read\s+only)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    static readonly Regex JustifiedNoChange=new(
        @"(изменени\w*\s+не\s+(?:требу|нуж)|нет\s+необходимости\s+(?:измен|исправ)|уже\s+(?:исправ|коррект|соответств|содержит|содержится|выполнен|выполнено|готов|готово|имеет|правильн\w*|есть)|ошиб(?:ок|ки)\s+не\s+(?:обнаруж|найден)|изменить\s+невозможно|не\s+удалось\s+(?:изменить|записать)|не\s+могу\s+(?:изменить|записать)|no\s+changes?\s+(?:are\s+)?(?:needed|required)|already\s+(?:correct|contains?|has|done|ready|exists)|cannot\s+(?:change|modify|write))",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    static readonly Regex TestRequest=new(@"(?:запусти\w*|выполни\w*|проверь\w*|прогони\w*|run|execute|verify)\s+(?:все\s+|all\s+|автоматическ\w*\s+)?(?:тест\w*|tests?\b|pytest\b|dotnet\s+test)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public bool RequiresTests {get;}
    public TestRunStatus? LatestTests {get;private set;}
    public bool RequiresMutation { get; }
    public bool UsedAnyTool { get; private set; }
    public bool UsedReadOnlyTool { get; private set; }
    public bool SuccessfulMutation { get; private set; }
    public bool FailedMutation { get; private set; }
    public bool CorrectionIssued { get; private set; }
    public bool ExecutionDenied { get; private set; }
    public string? LastMutationFailure { get; private set; }

    public LaboratoryTaskGuard(string latestUserRequest){RequiresMutation=DetectMutationRequest(latestUserRequest);RequiresTests=TestRequest.IsMatch(latestUserRequest);}

    public static bool DetectMutationRequest(string text)=>!string.IsNullOrWhiteSpace(text)&&!ReadOnlyRequest.IsMatch(text)&&MutationRequest.IsMatch(text);
    public static bool IsMutatingTool(string tool)=>MutatingTools.Contains(tool);

    public void RecordToolResult(string tool,bool isError,string result,LaboratoryToolOutcome? outcome=null,bool? stateChanged=null,TestRunSummary? tests=null)
    {
        UsedAnyTool=true;
        if(tests!=null&&tests.Status!=TestRunStatus.Unknown)LatestTests=tests.Status;
        if(outcome==LaboratoryToolOutcome.Denied){ExecutionDenied=true;return;}
        if(!IsMutatingTool(tool)){UsedReadOnlyTool=true;return;}
        if(isError){FailedMutation=true;LastMutationFailure=result;}
        else if(stateChanged==true||stateChanged==null&&outcome==LaboratoryToolOutcome.SuccessChanged)
        {SuccessfulMutation=true;LatestTests=null;}
    }

    public LaboratoryCompletionDecision EvaluateText(string content)
    {
        if(ExecutionDenied)return LaboratoryCompletionDecision.ExecutionDenied;
        if(RequiresTests&&LatestTests==TestRunStatus.Failed)return LaboratoryCompletionDecision.TestsFailed;
        if(RequiresTests&&LatestTests!=TestRunStatus.Passed)return LaboratoryCompletionDecision.TestsUnconfirmed;
        if(!RequiresMutation||SuccessfulMutation)return LaboratoryCompletionDecision.Accept;
        if(FailedMutation)return LaboratoryCompletionDecision.MutationFailed;
        if(JustifiedNoChange.IsMatch(content??string.Empty))return LaboratoryCompletionDecision.NoChangeRequired;
        if(!CorrectionIssued){CorrectionIssued=true;return LaboratoryCompletionDecision.RetryForMutation;}
        return LaboratoryCompletionDecision.MutationUnconfirmed;
    }

    public string FormatFactualResult(LaboratoryCompletionDecision decision,string modelText)
    {
        var fact=decision switch
        {
            LaboratoryCompletionDecision.TestsFailed=>"Тесты завершились с подтверждёнными ошибками.",
            LaboratoryCompletionDecision.TestsUnconfirmed=>"Успешное выполнение запрошенных тестов не подтверждено.",
            LaboratoryCompletionDecision.NoChangeRequired=>"Файлы проекта не изменялись: цель уже достигнута или модель обоснованно сообщила, что изменение невозможно либо не требуется.",
            LaboratoryCompletionDecision.MutationFailed=>$"Изменение файлов не выполнено: операция записи завершилась ошибкой{FailureSuffix()}.",
            LaboratoryCompletionDecision.ExecutionDenied=>"Пользователь отклонил запрошенный запуск процесса. BrainBox завершил задание без автоматического повтора отклонённого запуска.",
            _=>"Изменения файлов не подтверждены: успешных операций записи не было."
        };
        return string.IsNullOrWhiteSpace(modelText)?$"[{fact}]":$"[{fact}]\n\nАнализ модели:\n{modelText.Trim()}";
    }

    string FailureSuffix()=>string.IsNullOrWhiteSpace(LastMutationFailure)?string.Empty:$" — {LastMutationFailure.Trim()}";
}
