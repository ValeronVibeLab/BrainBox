namespace LunaLocalLlm;

internal static class AppText
{
    public static string Language { get; set; } = "ru";
    public static bool IsEnglish => string.Equals(Language, "en", StringComparison.OrdinalIgnoreCase);

    public static string Pick(string ru, string en) => IsEnglish ? en : ru;

    public static string DefaultChatTitle => Pick("Новый чат", "New chat");
    public static bool IsDefaultChatTitle(string? title) =>
        string.Equals(title, "Новый чат", StringComparison.Ordinal) ||
        string.Equals(title, "New chat", StringComparison.Ordinal);

    public static string UserSender => Pick("Вы:", "You:");
    public static string ModelSender => Pick("Модель:", "Model:");
    public static string DefaultModelLabel => Pick("Модель", "Model");
    public static string NotLoaded => Pick("Не загружена", "Not loaded");
    public static string EngineNotLoaded => Pick("Не загружено", "Not loaded");

    public static string StatusNoModel => Pick("Нет модели", "No model");
    public static string StatusWaitingTask => Pick("Жду задание", "Waiting for task");
    public static string StatusReady => Pick("Готово", "Ready");
    public static string StatusIdle => Pick("Ожидание", "Idle");
    public static string StatusPlanning => Pick("Модель планирует действие", "Model is planning an action");
    public static string StatusReasoning => Pick("Модель размышляет", "Model is thinking");
    public static string StatusGenerating => Pick("Генерирует ответ", "Generating response");
    public static string StatusSpeaking => Pick("Озвучивает ответ", "Speaking response");
    public static string StatusListening => Pick("Слушаю", "Listening");
    public static string StatusUserSpeaking => Pick("Вы говорите", "Speaking");
    public static string StatusRecording => Pick("Запись", "Recording");
    public static string StatusRecognizing => Pick("Распознавание", "Recognizing");
    public static string StatusCheckingSpeech => Pick("Проверяю речь", "Checking speech");
    public static string StatusRecognized => Pick("Распознано", "Recognized");
    public static string StatusEmpty => Pick("Пусто", "Empty");

    public static string TranslateStatus(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return StatusNoModel;
        return text switch
        {
            "Нет модели" or "No model" => StatusNoModel,
            "Жду задание" or "Waiting for task" => StatusWaitingTask,
            "Готово" or "Ready" => StatusReady,
            "Ожидание" or "Idle" => StatusIdle,
            "Модель планирует действие" or "Model is planning an action" => StatusPlanning,
            "Модель размышляет" or "Model is thinking" => StatusReasoning,
            "Генерирует ответ" or "Generating response" => StatusGenerating,
            "Озвучивает ответ" or "Speaking response" => StatusSpeaking,
            "Слушаю" or "Listening" => StatusListening,
            "Вы говорите" or "Speaking" => StatusUserSpeaking,
            "Запись" or "Recording" => StatusRecording,
            "Распознавание" or "Recognizing" => StatusRecognizing,
            "Проверяю речь" or "Checking speech" => StatusCheckingSpeech,
            "Распознано" or "Recognized" => StatusRecognized,
            "Пусто" or "Empty" => StatusEmpty,
            "Дополнение принято" or "Note added" => Pick("Дополнение принято", "Note added"),
            "Ошибка голосового режима" or "Voice mode error" => Pick("Ошибка голосового режима", "Voice mode error"),
            "Озвучивание прервано" or "Speech interrupted" => Pick("Озвучивание прервано", "Speech interrupted"),
            "Ошибка микрофона" or "Microphone error" => Pick("Ошибка микрофона", "Microphone error"),
            "Ошибка распознавания" or "Recognition error" => Pick("Ошибка распознавания", "Recognition error"),
            _ => text
        };
    }
}
