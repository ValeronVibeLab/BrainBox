# BrainBox Core 0.3.1-beta — Lira Voice

Extract the entire folder and run LunaLocalLlm.exe. Lira 70k is the only TTS voice. The package includes a private Python 3.14 runtime, Piper CPU, ONNX Runtime, the voice and Whisper recognition. No separate Python or GPU toolkit is required.

Распакуйте папку целиком и запустите LunaLocalLlm.exe. Лира 70k — единственный голос озвучки. В комплекте автономные Python/Piper/ONNX Runtime и Whisper. Отдельно устанавливать Python не нужно. Версия 0.3.1 также включает автоматический разговор через микрофон для подключённых моделей OpenAI API.

Voice settings / Озвучка: choose microphone/speakers, speech speed and pause. Pitch control is unavailable for this voice and has been removed. The Voice checkbox enables spoken responses. Start conversation uses the microphone and resumes listening after speech completes. Stop cancels generation, queued speech and playback.

In voice conversation, Stop response cancels only the current reply and returns to listening. End conversation cancels the full session.

Настройки голоса: микрофон, динамики, скорость и пауза. Регулировка высоты удалена: модель её не поддерживает. «Голос» включает озвучку ответов; «Начать разговор» — диалог через микрофон. «Остановить ответ» отменяет генерацию и очередь речи.

Local GGUF models are not bundled. OpenAI API requires your own OPENAI_API_KEY and Internet access; voice synthesis itself is local and offline. The Lira voice runtime requires Microsoft Visual C++ Redistributable x64 version 14.40 or newer. The installer is not bundled. Download it from Microsoft's official page: https://aka.ms/vc14/vc_redist.x64.exe. BrainBox checks for this dependency at startup and explains how to install it; text chat remains available if it is missing.

The bundled CPython runtime contains Microsoft Distributable Code. On first launch, BrainBox displays the additional Windows terms included in VoiceRuntime/runtime/LICENSE.txt. You must check the agreement box to continue. Acceptance is saved for the current Windows user; declining exits BrainBox. The full license remains in the package.

BrainBox uses a short Windows path for the bundled voice runtime when the filesystem provides one. If short paths are unavailable and voice startup reports that the folder path is too long, move the extracted BrainBox folder closer to the drive root, for example `C:\BrainBox`.

Локальные GGUF и ключ API в комплект не входят. API требует Интернет, но синтез Лиры работает локально. Для голосового модуля требуется Microsoft Visual C++ Redistributable x64 версии 14.40 или новее. Установщик не включён. Загрузите его с официальной страницы Microsoft: https://aka.ms/vc14/vc_redist.x64.exe. BrainBox проверяет зависимость при запуске и объясняет, как её установить; текстовый чат остаётся доступен, если Runtime отсутствует.

Автономный CPython содержит распространяемый код Microsoft. При первом запуске BrainBox показывает дополнительные условия Windows из VoiceRuntime/runtime/LICENSE.txt. Для продолжения нужно поставить отметку о согласии. Решение сохраняется для текущего пользователя Windows; при отказе BrainBox закрывается. Полный текст лицензии остаётся в комплекте.

Если файловая система поддерживает короткие имена Windows, BrainBox автоматически использует короткий путь для голосового модуля. Если короткие имена недоступны и появляется сообщение о слишком длинном пути, переместите распакованную папку ближе к корню диска, например `C:\BrainBox`.

User settings and chat history remain in %LOCALAPPDATA%\LunaLocalLlm and are shared between BrainBox builds. The voice requires an ASCII-compatible path for eSpeak on Windows; use an ASCII-only extraction path if Windows short paths are unavailable. This is a candidate for the public beta and has not been published.

Данные сохраняются вне папки программы и общие с другими сборками BrainBox. Если eSpeak не принимает путь с кириллицей и короткие имена Windows отключены, распакуйте в каталог с латинскими буквами. При отмене распознавания Whisper процесс распознавания завершается, временная запись удаляется.

See THIRD_PARTY_NOTICES.md, VOICE_LICENSES.md and licenses/ for component terms. MODEL_CARD.md records known Lira provenance; its redistribution rights remain unconfirmed. This package is not cleared for public release until those rights are established. This separate candidate does not change the preserved 0.2.1-beta checkpoint.

Corresponding Piper/eSpeak source is prepared separately as BrainBox-ThirdParty-Sources.zip and is distributed alongside the application archive when released.
