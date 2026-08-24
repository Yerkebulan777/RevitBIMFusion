# Выравнивание конфигураций ProjectParametersExportModule

## Цель

Собирать `ProjectParametersExportModule` с той же конфигурацией и целевой платформой, что и основной проект RevitBIMFusion.

## Причина

Модуль используется главным проектом, но отсутствует в `RevitBIMFusion.sln`. Остальные модули добавлены в решение и имеют сопоставления всех конфигураций `Debug/Release.R19…R26`. Отсутствие этих сопоставлений позволяет Visual Studio выбрать fallback-конфигурацию `Debug`, который задаёт `net8.0-windows7.0`, даже когда хост собирается для .NET Framework 4.7.

## Решение

- Добавить `ProjectParametersExportModule/ProjectParametersExportModule.csproj` в папку решения `Modules`.
- Создать для модуля те же сопоставления конфигураций, что у `VerticalReinforcementModule`.
- Не менять `Directory.Build.props`, ссылки проектов, исходный код или состав ribbon-команд.

## Проверка

- Убедиться через MSBuild, что модуль получает `net47` для `Debug.R19`, `net48` для `Debug.R23` и `net8.0-windows7.0` для `Debug.R26`.
- Собрать конфигурацию `Debug.R26`.

