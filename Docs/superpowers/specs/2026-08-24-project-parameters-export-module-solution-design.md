# Выравнивание конфигураций ProjectParametersExportModule

## Цель

Собирать `ProjectParametersExportModule` с той же версионной конфигурацией и целевой платформой, что и основной проект RevitBIMFusion.

## Причина

Модуль используется главным проектом, но отсутствует в `RevitBIMFusion.sln`. Версионные конфигурации `Debug/Release.R19…R26` выбирают совместимый TFM через `Directory.Build.props`. Обычные `Debug` и `Release` не относятся к конкретной версии Revit и не поддерживаются для этого модуля.

## Решение

- Добавить `ProjectParametersExportModule/ProjectParametersExportModule.csproj` в папку решения `Modules`.
- Создать для модуля сопоставления только `Debug/Release.R19…R26` для платформ решения `Any CPU`, `x64` и `x86`; все они собирают модуль как `Any CPU`.
- Не создавать сопоставления обычных `Debug` и `Release`.
- Не менять `Directory.Build.props`, ссылки проектов, исходный код или состав ribbon-команд.

## Проверка

- Убедиться через MSBuild, что модуль получает `net47` для `Debug.R19`, `net48` для `Debug.R23` и `net8.0-windows7.0` для `Debug.R26`.
- Собрать конфигурацию `Debug.R26`.
