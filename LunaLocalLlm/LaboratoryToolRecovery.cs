namespace LunaLocalLlm;

/// <summary>
/// Decides whether a laboratory turn which reached the output limit may be
/// retried once before any tool call has been returned.
/// </summary>
public static class LaboratoryToolRecovery
{
    public static bool ShouldRetry(string? finishReason, int toolCallCount, bool toolExpected, bool retryAlreadyUsed)
        => !retryAlreadyUsed
           && toolExpected
           && toolCallCount == 0
           && string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase);

    public const string ImmediateToolInstruction =
        "Продолжи запрос немедленно. Если для ответа нужен инструмент, сформируй корректный вызов; если инструмент не нужен, дай краткий итоговый ответ. " +
        "Не заявляй об изменении файлов без успешного результата инструмента.";

    public const string RetryFailureMessage =
        "Модель не смогла сформировать вызов инструмента. Генерация остановлена после повторной попытки. " +
        "Файловые операции не выполнялись в этом ходе.";
}
