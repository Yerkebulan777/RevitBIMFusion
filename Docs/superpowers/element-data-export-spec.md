# Element Data Export Specification

> **Superseded** by [`Docs/superpowers/specs/2026-07-03-element-data-export-md-design.md`](specs/2026-07-03-element-data-export-md-design.md).
> The SQLite-based design below was never adopted for `ExportType.Data` output —
> the shipped implementation is an aggregated Markdown report grouped by
> `(category, type)`, not a per-element/per-parameter SQLite dump. Kept for
> historical context on the original TODO #14 requirements.

**TODO #14 — Выгрузка информации по всем элементам для статистического анализа**

## Цель

Собрать «снимок» модели Revit один раз и анализировать его вне Revit-процесса. Избежать тяжёлых запросов внутри Revit-процесса для аналитики, отчётов и поиска аномалий.

## Формат выгрузки

**SQLite** (через `Microsoft.Data.Sqlite`).

Обоснование:
- Единый файл, не требует сервера.
- Индексируемые запросы — эффективнее CSV/JSON для агрегаций.
- Поддерживается на всех TFM (`net47`, `net48`, `net8.0-windows`).
- Familiar tooling (DBeaver, SQLite CLI, Python sqlite3).

## Состав полей

### Таблица `elements`

| Колонка | Тип | Описание |
|---------|-----|----------|
| `element_id` | INTEGER | Revit ElementId |
| `unique_id` | TEXT | Revit UniqueId (стабильный между сессиями) |
| `category_name` | TEXT | Имя категории (BuiltInCategory) |
| `family_name` | TEXT | Имя семейства (если есть) |
| `type_name` | TEXT | Имя типа |
| `name` | TEXT | Element.Name |
| `level_name` | TEXT | Имя уровня привязки |
| `workset_name` | TEXT | Имя рабочего набора |
| `phase_created` | TEXT | Имя фазы создания |
| `phase_demolished` | TEXT | Имя фазы сноса |
| `volume` | REAL | Геометрический объём (м³) |
| `area` | REAL | Площадь поверхности (м²) |
| `bounding_box_volume` | REAL | Объём габаритного контейнера |
| `location_x` | REAL | X координаты точки вставки |
| `location_y` | REAL | Y координаты точки вставки |
| `location_z` | REAL | Z координаты точки вставки |
| `is_visible` | INTEGER | Видим ли элемент во всех видах |
| `is_editable` | INTEGER | Доступен ли для редактирования |

### Таблица `parameters`

| Колонка | Тип | Описание |
|---------|-----|----------|
| `element_unique_id` | TEXT | FK → elements.unique_id |
| `param_name` | TEXT | Имя параметра |
| `param_value` | TEXT | Значение (stringified) |
| `storage_type` | TEXT | Integer / Double / String / ElementId |
| `is_instance` | INTEGER | Экземплярный или типовой |
| `is_read_only` | INTEGER | Только для чтения |

### Таблица `metadata`

| Колонка | Тип | Описание |
|---------|-----|----------|
| `key` | TEXT | Ключ метаданных |
| `value` | TEXT | Значение |

Например: `('export_version', '1.0')`, `('export_time', '2026-07-03T12:00:00Z')`, `('revit_version', '2026')`.

## Способ выгрузки

### Инкрементальный режим

- Сравниваем `LastWriteTimeUtc` `.rvt` с временем последнего снепшота.
- Если файл не менялся — пропускаем.
- Если менялся — полная перезапись (инкремент по UniqueId сложен из-за возможного удаления элементов).

### Точка интеграции

- После экспорта (PDF/DWG/NWC), если команда включает опцию `"exportDataForAnalysis": "true"`.
- Или как отдельная команда `"DATA"` в TaskFile.

### Прототип команды

```csharp
public sealed class ElementDataExporter
{
    private const string ExportVersion = "1.0";

    public void Export(Document doc, string outputPath, ILogger logger)
    {
        string connectionString = $"Data Source={outputPath}";

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        InitializeSchema(connection);
        WriteMetadata(connection, doc);
        WriteElements(connection, doc, logger);
        WriteParameters(connection, doc, logger);
    }

    private static void InitializeSchema(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS elements (
                element_id INTEGER,
                unique_id TEXT PRIMARY KEY,
                category_name TEXT, family_name TEXT, type_name TEXT,
                name TEXT, level_name TEXT, workset_name TEXT,
                phase_created TEXT, phase_demolished TEXT,
                volume REAL, area REAL, bounding_box_volume REAL,
                location_x REAL, location_y REAL, location_z REAL,
                is_visible INTEGER, is_editable INTEGER
            );
            CREATE TABLE IF NOT EXISTS parameters (
                element_unique_id TEXT,
                param_name TEXT, param_value TEXT,
                storage_type TEXT, is_instance INTEGER, is_read_only INTEGER,
                FOREIGN KEY (element_unique_id) REFERENCES elements(unique_id)
            );
            CREATE TABLE IF NOT EXISTS metadata (
                key TEXT PRIMARY KEY, value TEXT
            );
            """;
        cmd.ExecuteNonQuery();
    }
}
```

## План внедрения

1. Добавить пакет `Microsoft.Data.Sqlite` (полифилл через PolySharp для net4x).
2. Реализовать `ElementDataExporter` с полным циклом записи.
3. Интегрировать в `ExportCoordinator` как новый `ExportType.Data`.
4. Написать модульные тесты (SQLite in-memory).
5. Оценить время выгрузки для модели с 100k+ элементов.

## Ограничения

- Полная перезапись при каждом экспорте (не инкремент).
- SQLite не поддерживает параллельную запись — не запускать одновременно.
- Объём: для модели с 100k элементов и 20 параметрами каждый ≈ 2M строк в `parameters` — ~200 MB.
