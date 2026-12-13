namespace LunaLocalLlm;

/// <summary>
/// Decides whether a laboratory turn which reached the output limit may be
/// retried without risking a duplicate file operation.  The retry is only
/// valid before the first successful tool-call response of a turn.
/// </summary>
public static class LaboratoryToolRecovery
{
    public static bool ShouldRetry(string? finishReason, int toolCallCount, bool toolWasRequired, bool retryAlreadyUsed)
        => !retryAlreadyUsed
           && toolWasRequired
           && toolCallCount == 0
           && string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase);

    public const string ImmediateToolInstruction =
        "Немедленно сформируй корректный вызов одного из доступных инструментов для выполнения запроса. " +
        "Не пиши объяснений, исходного кода и итогового ответа до вызова инструмента.";

    public const string RetryFailureMessage =
        "Модель не смогла сформировать вызов инструмента. Генерация остановлена после повторной попытки. " +
        "Файловые операции не выполнялись в этом ходе.";
}
