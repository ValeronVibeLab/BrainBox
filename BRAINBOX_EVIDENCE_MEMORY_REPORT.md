# Evidence-Based Memory

Основа: codex/brainbox-reflective-fullhistory-fix, a347f7b9. Отдельная ветка codex/brainbox-evidence-memory.

## Реализация
EvidenceMemory ведёт неизменяемые моделью наблюдения из структурированных результатов операций. Записи содержат источник, номер операции, объект, тип, значение и статус. Конфликтующие состояния пути и версии Python помечаются needs_verification. Успех процесса, изменение состояния и статус тестов записываются отдельно. Проверка Python использует результат существующего вызова check; установка сама по себе не доказывает наличие пакета.

Гипотезы и намерения редактируются через существующие memory_read/write. Запись факта допускает только точное совпадение ID и значения уже подтверждённого наблюдения. Произвольный текст не создаёт факт. Анализ использует существующий цикл Reflective Agent, ту же модель, обновляет только гипотезы и намерения и допускает удаление отсутствующих записей. После анализа сохраняется Full History. Inspector получает запросы анализа, состояние, изменения и отклонения.

## Пресет
FullHistory; HistoryArchive, HistorySearch, WorkingMemory, VerifyEvidence, PeriodicAnalysis, ContextInspector включены. Интервал 5 групп рабочих вызовов, меняется в параметрах пресета. InitialAnalysis, AnalysisAfterError, AnalysisOnRepetition, AnalysisBeforeCompletion, AutomaticCompletion, StructuredMemory, StateTracking, TaskProgress, CompletionCriteria и RepetitionControl выключены. Дополнительные режимы памяти не активируются. Общий монитор и ограничения агента сохраняют прежнее поведение.

## Файлы
EvidenceMemory.cs, EvidenceMemoryPreset.cs, Laboratory.cs, LaboratoryExecutionContext.cs, ReflectivePlan.cs, MemoryModuleOptions.cs, AgentContextMode.cs, AppPreferences.cs, LaboratoryPanel.xaml и .cs, ContextSettingsWindow.cs, ActiveReviewSettingsWindow.cs, MainWindow.xaml.cs. Тесты EvidenceChecks.cs и запуск в Program.cs.

## Проверки
Release build и полный существующий ContextInspector regression suite успешно прошли. Новые проверки охватывают фабрикацию фактов, конфликт состояний, FAILED при exit 0, сохранность фактов при пересмотре, удаление гипотез, реальные файловые операции во временном каталоге, период в пять групп и Full History после анализа. Интеграционные ответы модели имитированы HTTP-обработчиком. Реальная модель не запускалась.

## Ограничения
Проверка фактов основана на белом списке структурированных полей, а не на семантической проверке произвольных утверждений. Неизвестные результаты не подтверждаются. Установка пакета подтверждается только последующим существующим check; произвольные команды не интерпретируются как доказательство установки. Конфликт наблюдений требует проверки, автоматического разрешения нет. История фактов и полный контекст растут с задачей и ограничены окном модели. Архив содержит данные операций и может содержать чувствительные сведения.
