# BrainBox Core 0.3.1-beta

## English

Experimental Windows x64 portable beta. Includes local GGUF inference through llama.cpp, OpenAI API support, chat history, development mode with file tools, local Whisper speech recognition, and offline Piper synthesis with the Lira Voice 70k model. Voice conversation can listen, transcribe, send the prompt, speak the response, and resume listening.

The voice runtime resolves a short Windows path when available to avoid ONNX Runtime native-module load failures from deeply nested extraction folders.

GGUF language models are not included. OpenAI API use requires the user's own API key and Internet access. The Lira voice runtime requires Microsoft Visual C++ Redistributable x64 14.40.33810 or newer: <https://aka.ms/vc14/vc_redist.x64.exe>. The installer is not bundled. On first launch, the application presents the additional Microsoft terms included in the CPython license and requires explicit acceptance.

This is an experimental beta and may contain errors. The portable package has not been tested on a clean Windows installation. The license and redistribution rights for the Lira voice model remain unconfirmed; public distribution requires resolving this separately.

## Русский

Экспериментальная переносимая бета-версия для Windows x64. Включает локальный запуск GGUF через llama.cpp, поддержку OpenAI API, историю чатов, режим разработки с файловыми инструментами, локальное распознавание Whisper и автономный синтез Piper с моделью голоса Лиры 70k. Голосовой режим слушает пользователя, распознаёт речь, отправляет запрос, озвучивает ответ и возвращается к прослушиванию.

Для голосового модуля автоматически используется короткий путь Windows, если он доступен. Это устраняет ошибку загрузки ONNX Runtime при распаковке программы в глубоко вложенную папку.

Языковые GGUF-модели в комплект не входят. Для OpenAI API нужны собственный ключ и Интернет. Голосовой модуль требует Microsoft Visual C++ Redistributable x64 версии 14.40.33810 или новее: <https://aka.ms/vc14/vc_redist.x64.exe>. Установщик не включён. При первом запуске приложение показывает дополнительные условия Microsoft из лицензии CPython и требует явного согласия.

Это экспериментальная бета-версия, в которой возможны ошибки. Переносимый пакет не проверялся на чистой установке Windows. Лицензия модели голоса Лиры и права на её распространение пока не подтверждены; до публичной публикации этот вопрос нужно закрыть отдельно.
