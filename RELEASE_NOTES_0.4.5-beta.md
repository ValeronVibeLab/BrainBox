# BrainBox Core 0.4.5-beta

## Русский

- Full History восстанавливает группы вызовов инструментов и результаты между заданиями одного чата, в том числе после перезапуска.
- Автоподбор контекста учитывает доступную RAM. Настраиваются предел бюджета, свободный резерв, процент запаса и дополнительный резерв. Индикатор показывает размер и режим определения контекста.
- `memory_read` не повторяет идентичные `description` и `detailed_analysis`. Различающиеся значения и архив сохраняются.
- Новые профили используют автоматический подбор с бюджетом без фиксированного предела, резервом 8 ГиБ, запасом 5% и дополнительным резервом 1 ГиБ. Полный системный доступ выключен.

Запуск Qwen3-Coder-Next Q3_K_L с контекстом 262144 проверен на 64 ГБ DDR4 без GPU. Стабильность при полном заполнении окна не подтверждена.

## English

- Full History restores tool calls and results across tasks in the same chat, including after a restart.
- Automatic context planning considers available RAM. Budget cap, free reserve, safety percentage and additional reserve are configurable. The indicator shows context size and selection mode.
- `memory_read` omits identical duplicate `description` and `detailed_analysis` values. Distinct values and archives are retained.
- New profiles use automatic planning with no fixed cap, an 8 GiB free reserve, 5% safety margin and 1 GiB additional reserve. Full system access is off.

Qwen3-Coder-Next Q3_K_L was loaded with a 262144-token context on 64 GB DDR4 without a GPU. Stability with the entire window filled remains unverified.
