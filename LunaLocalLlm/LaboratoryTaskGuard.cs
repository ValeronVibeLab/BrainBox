using System.Text.RegularExpressions;

namespace LunaLocalLlm;

public enum LaboratoryCompletionDecision
{
    Accept,
    RetryForMutation,
    NoChangeRequired,
    MutationFailed,
    MutationUnconfirmed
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
        @"(изменени\w*\s+не\s+(?:требу|нуж)|нет\s+необходимости\s+(?:измен|исправ)|уже\s+(?:исправ|коррект|соответств)|ошиб(?:ок|ки)\s+не\s+(?:обнаруж|найден)|изменить\s+невозможно|не\s+удалось\s+(?:изменить|записать)|не\s+могу\s+(?:изменить|записать)|no\s+changes?\s+(?:are\s+)?(?:needed|required)|already\s+correct|cannot\s+(?:change|modify|write))",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    public bool RequiresMutation { get; }
    public bool UsedAnyTool { get; private set; }
    public bool UsedReadOnlyTool { get; private set; }
    public bool SuccessfulMutation { get; private set; }
    public bool FailedMutation { get; private set; }
    public bool CorrectionIssued { get; private set; }
    public string? LastMutationFailure { get; private set; }

    public LaboratoryTaskGuard(string latestUserRequest)=>RequiresMutation=DetectMutationRequest(latestUserRequest);

    public static bool DetectMutationRequest(string text)=>!string.IsNullOrWhiteSpace(text)&&!ReadOnlyRequest.IsMatch(text)&&MutationRequest.IsMatch(text);
    public static bool IsMutatingTool(string tool)=>MutatingTools.Contains(tool);

    public void RecordToolResult(string tool,bool isError,string result)
    {
        UsedAnyTool=true;
        if(!IsMutatingTool(tool)){UsedReadOnlyTool=true;return;}
        if(isError){FailedMutation=true;LastMutationFailure=result;}
        else SuccessfulMutation=true;
    }

    public LaboratoryCompletionDecision EvaluateText(string content)
    {
        if(!RequiresMutation||SuccessfulMutation)return LaboratoryCompletionDecision.Accept;
        if(FailedMutation)return LaboratoryCompletionDecision.MutationFailed;
        if(JustifiedNoChange.IsMatch(content??string.Empty))return LaboratoryCompletionDecision.NoChangeRequired;
        if(UsedReadOnlyTool&&!CorrectionIssued){CorrectionIssued=true;return LaboratoryCompletionDecision.RetryForMutation;}
        return LaboratoryCompletionDecision.MutationUnconfirmed;
    }

    public string FormatFactualResult(LaboratoryCompletionDecision decision,string modelText)
    {
        var fact=decision switch
        {
            LaboratoryCompletionDecision.NoChangeRequired=>"Файлы проекта не изменялись: модель сообщила, что изменение невозможно или не требуется.",
            LaboratoryCompletionDecision.MutationFailed=>$"Изменение файлов не выполнено: операция записи завершилась ошибкой{FailureSuffix()}.",
            _=>"Изменения файлов не подтверждены: успешных операций записи не было."
        };
        return string.IsNullOrWhiteSpace(modelText)?$"[{fact}]":$"[{fact}]\n\nАнализ модели:\n{modelText.Trim()}";
    }

    string FailureSuffix()=>string.IsNullOrWhiteSpace(LastMutationFailure)?string.Empty:$" — {LastMutationFailure.Trim()}";
}
