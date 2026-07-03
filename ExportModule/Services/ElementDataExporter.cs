using Autodesk.Revit.DB;
using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ExportModule.Services;

/// <summary>Экспортирует снимок модели Revit в SQLite для статистического анализа.</summary>
public sealed class ElementDataExporter(ILogger<ElementDataExporter> logger)
{
    private const string ExportVersion = "1.0";

    /// <summary>Полный цикл: схема → метаданные → элементы → параметры.</summary>
    public void Export(Document doc, string outputPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        using var connection = new SqliteConnection($"Data Source={outputPath}");
        connection.Open();

        using var tx = connection.BeginTransaction();

        InitializeSchema(connection);

        // Собираем ID всех элементов один раз — избегаем двойного обхода коллектора.
        using var collector = new FilteredElementCollector(doc);
        ElementId[] allIds = [.. collector.WhereElementIsNotElementType().ToElementIds()];

        WriteMetadata(connection, doc);
        WriteElements(connection, doc, allIds);
        WriteParameters(connection, doc, allIds);

        tx.Commit();

        logger.LogInformation("Element data exported: {Path}", outputPath);
    }

    private static void InitializeSchema(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS elements (
                element_id INTEGER,
                unique_id TEXT PRIMARY KEY,
                category_name TEXT,
                family_name TEXT,
                type_name TEXT,
                name TEXT,
                level_name TEXT,
                workset_name TEXT,
                phase_created TEXT,
                phase_demolished TEXT,
                volume REAL,
                area REAL,
                bounding_box_volume REAL,
                location_x REAL,
                location_y REAL,
                location_z REAL,
                is_visible INTEGER,
                is_editable INTEGER
            );
            CREATE TABLE IF NOT EXISTS parameters (
                element_unique_id TEXT,
                param_name TEXT,
                param_value TEXT,
                storage_type TEXT,
                is_instance INTEGER,
                is_read_only INTEGER,
                FOREIGN KEY (element_unique_id) REFERENCES elements(unique_id)
            );
            CREATE INDEX IF NOT EXISTS idx_params_euid ON parameters(element_unique_id);
            CREATE TABLE IF NOT EXISTS metadata (
                key TEXT PRIMARY KEY,
                value TEXT
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private static void WriteMetadata(SqliteConnection connection, Document doc)
    {
        var batch = new Dictionary<string, string>
        {
            ["export_version"] = ExportVersion,
            ["export_time"] = DateTime.UtcNow.ToString("O"),
            ["revit_version"] = RevitFileHelper.GetRevitVersion().ToString(),
            ["project_number"] = doc.ProjectInformation?.Number ?? string.Empty,
            ["project_name"] = doc.ProjectInformation?.Name ?? string.Empty,
            ["project_author"] = doc.ProjectInformation?.Author ?? string.Empty,
        };

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO metadata (key, value) VALUES ($key, $value)";
        var keyParam = cmd.CreateParameter();
        keyParam.ParameterName = "$key";
        var valueParam = cmd.CreateParameter();
        valueParam.ParameterName = "$value";
        cmd.Parameters.Add(keyParam);
        cmd.Parameters.Add(valueParam);

        foreach ((string key, string value) in batch)
        {
            keyParam.Value = key;
            valueParam.Value = value;
            _ = cmd.ExecuteNonQuery();
        }
    }

    private void WriteElements(SqliteConnection connection, Document doc, ElementId[] allIds)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO elements
                (element_id, unique_id, category_name, family_name, type_name,
                 name, level_name, workset_name,
                 phase_created, phase_demolished,
                 volume, area, bounding_box_volume,
                 location_x, location_y, location_z,
                 is_visible, is_editable)
            VALUES
                ($eid, $uid, $cat, $fam, $type,
                 $name, $level, $workset,
                 $phase_c, $phase_d,
                 $vol, $area, $bbox,
                 $lx, $ly, $lz,
                 $vis, $edit)
            """;

        var pEid = AddParam(cmd, "$eid", DbType.Int64);
        var pUid = AddParam(cmd, "$uid", DbType.String);
        var pCat = AddParam(cmd, "$cat", DbType.String);
        var pFam = AddParam(cmd, "$fam", DbType.String);
        var pType = AddParam(cmd, "$type", DbType.String);
        var pName = AddParam(cmd, "$name", DbType.String);
        var pLevel = AddParam(cmd, "$level", DbType.String);
        var pWorkset = AddParam(cmd, "$workset", DbType.String);
        var pPhaseC = AddParam(cmd, "$phase_c", DbType.String);
        var pPhaseD = AddParam(cmd, "$phase_d", DbType.String);
        var pVol = AddParam(cmd, "$vol", DbType.Double);
        var pArea = AddParam(cmd, "$area", DbType.Double);
        var pBbox = AddParam(cmd, "$bbox", DbType.Double);
        var pLx = AddParam(cmd, "$lx", DbType.Double);
        var pLy = AddParam(cmd, "$ly", DbType.Double);
        var pLz = AddParam(cmd, "$lz", DbType.Double);
        var pVis = AddParam(cmd, "$vis", DbType.Int64);
        var pEdit = AddParam(cmd, "$edit", DbType.Int64);

        int count = 0;
        foreach (ElementId id in allIds)
        {
            Element? element = doc.GetElement(id);
            if (element is null || !element.IsValidObject)
            {
                continue;
            }

            pEid.Value = id.IntegerValue;
            pUid.Value = element.UniqueId;
            pCat.Value = element.Category?.Name;
            pFam.Value = GetFamilyName(element);
            pType.Value = GetElementTypeName(element);
            pName.Value = element.Name;

            // Level
            Level? level = doc.GetElement(element.LevelId) as Level;
            pLevel.Value = level?.Name;

            // Workset
            Workset? workset = GetWorkset(doc, element);
            pWorkset.Value = workset?.Name;

            // Phases
            ICollection<ElementId> phases = element.GetPhaseStatusIds();
            if (phases.Count > 0)
            {
                ElementId? createdId = phases.FirstOrDefault();
                pPhaseC.Value = doc.GetElement(createdId)?.Name;
                pPhaseD.Value = phases.Count > 1 ? doc.GetElement(phases.Last())?.Name : null;
            }

            // Geometry — только для категорий с физическим объёмом
            (double volume, double area, double bboxVol, double lx, double ly, double lz) = ComputeGeometry(element);
            pVol.Value = volume;
            pArea.Value = area;
            pBbox.Value = bboxVol;
            pLx.Value = lx;
            pLy.Value = ly;
            pLz.Value = lz;

            // ponytail: doc.ActiveView может быть null при headless-режиме
            pVis.Value = doc.ActiveView is not null && element.IsHidden(doc.ActiveView) ? 0 : 1;
            pEdit.Value = workset?.IsEditable == true ? 1 : 0;

            _ = cmd.ExecuteNonQuery();
            count++;

            if (count % 500 == 0)
            {
                logger.LogDebug("Exported {Count} elements...", count);
            }
        }

        logger.LogInformation("Exported {Count} elements total", count);
    }

    private void WriteParameters(SqliteConnection connection, Document doc, ElementId[] allIds)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO parameters
                (element_unique_id, param_name, param_value, storage_type, is_instance, is_read_only)
            VALUES
                ($uid, $pname, $pval, $stype, $inst, $ro)
            """;

        var pUid = AddParam(cmd, "$uid", DbType.String);
        var pName = AddParam(cmd, "$pname", DbType.String);
        var pVal = AddParam(cmd, "$pval", DbType.String);
        var pStor = AddParam(cmd, "$stype", DbType.String);
        var pInst = AddParam(cmd, "$inst", DbType.Int64);
        var pRo = AddParam(cmd, "$ro", DbType.Int64);

        int count = 0;
        foreach (ElementId id in allIds)
        {
            Element? element = doc.GetElement(id);
            if (element is null || !element.IsValidObject)
            {
                continue;
            }

            IList<Parameter> parameters = element.GetOrderedParameters();
            if (parameters is null || parameters.Count == 0)
            {
                continue;
            }

            foreach (Parameter param in parameters)
            {
                if (param.Definition is null)
                {
                    continue;
                }

                pUid.Value = element.UniqueId;
                pName.Value = param.Definition.Name;
                pVal.Value = GetParamValueAsString(param);
                pStor.Value = param.StorageType.ToString();
                pInst.Value = param.IsInstance ? 1 : 0;
                pRo.Value = param.IsReadOnly ? 1 : 0;

                _ = cmd.ExecuteNonQuery();
                count++;
            }
        }

        logger.LogInformation("Exported {Count} parameters", count);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static SqliteParameter AddParam(SqliteCommand cmd, string name, DbType type)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.DbType = type;
        cmd.Parameters.Add(p);
        return p;
    }

    private static string? GetFamilyName(Element element)
    {
        if (element is FamilyInstance fi)
        {
            return fi.Symbol?.Family?.Name;
        }

        return null;
    }

    /// <summary>Возвращает имя типа элемента Revit (например \"Basic Wall\", \"Floor\").</summary>
    private static string? GetElementTypeName(Element element)
    {
        ElementId typeId = element.GetTypeId();
        if (typeId is not null && typeId != ElementId.InvalidElementId)
        {
            Element? type = element.Document.GetElement(typeId);
            return type?.Name;
        }

        return null;
    }

    /// <summary>Возвращает workset элемента. Ошибка доступа не прерывает экспорт.</summary>
    private static Workset? GetWorkset(Document doc, Element element)
    {
        if (!doc.IsWorkshared)
        {
            return null;
        }

        try
        {
            WorksetId? wsId = element.GetWorksetId();
            return wsId is not null ? WorksetTable.GetWorksetTable(doc).GetWorkset(wsId) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Ожидаемо для элементов без workset (системные).
            return null;
        }
    }

    /// <summary>Безопасно читает значение параметра как строку. Сбой конкретного параметра
    /// (битый тип данных) не прерывает обход остальных.</summary>
    private static string GetParamValueAsString(Parameter param)
    {
        try
        {
            return param.StorageType switch
            {
                StorageType.String => param.AsString() ?? string.Empty,
                StorageType.Integer => param.AsInteger().ToString(),
                StorageType.Double => param.AsDouble().ToString("G6"),
                StorageType.ElementId => param.AsElementId()?.IntegerValue.ToString() ?? string.Empty,
                _ => string.Empty,
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Битый параметр — не прерываем, пропускаем.
            return string.Empty;
        }
    }

    /// <summary>Вычисляет геометрические характеристики элемента: объём, площадь, bbox, координаты.
    /// WHY: ViewDetailLevel.Coarse выбран для скорости — тонкая геометрия не нужна для
    /// статистического анализа. Для 10k физических элементов вызов может занимать минуты:
    /// это ожидаемо для offline-снимка модели.</summary>
    private static (double Volume, double Area, double BboxVol, double Lx, double Ly, double Lz) ComputeGeometry(Element element)
    {
        // Только для категорий с реальной геометрией — остальные не имеют Solid.
        if (!IsModelCategory(element.Category))
        {
            return (0, 0, 0, 0, 0, 0);
        }

        try
        {
            (double lx, double ly, double lz) = GetLocation(element);

            BoundingBoxXYZ? bbox = element.get_BoundingBox(null);
            double bboxVol = bbox is { Enabled: true }
                ? Math.Abs((bbox.Max.X - bbox.Min.X) * (bbox.Max.Y - bbox.Min.Y) * (bbox.Max.Z - bbox.Min.Z))
                : 0;

            // WHY: DetailLevel.Coarse + ComputeReferences=false — минимизируем нагрузку Revit API
            using Options opts = new() { DetailLevel = ViewDetailLevel.Coarse, ComputeReferences = false };
            using GeometryElement geom = element.get_Geometry(opts);
            double volume = 0;
            double area = 0;

            if (geom is not null)
            {
                foreach (GeometryObject obj in geom)
                {
                    if (obj is Solid solid && solid.Faces.Size > 0 && solid.Volume > 0)
                    {
                        volume += solid.Volume;
                        foreach (Face face in solid.Faces)
                        {
                            area += face.Area;
                        }
                    }
                    else if (obj is GeometryInstance gi)
                    {
                        foreach (GeometryObject inner in gi.GetInstanceGeometry())
                        {
                            if (inner is Solid innerSolid && innerSolid.Faces.Size > 0 && innerSolid.Volume > 0)
                            {
                                volume += innerSolid.Volume;
                                foreach (Face face in innerSolid.Faces)
                                {
                                    area += face.Area;
                                }
                            }
                        }
                    }
                }
            }

            // Футы → метры
            const double ftToM = 0.3048;
            return (volume * ftToM * ftToM * ftToM,
                    area * ftToM * ftToM,
                    bboxVol * ftToM * ftToM * ftToM,
                    lx, ly, lz);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Ожидаемо для элементов без геометрии (виды, спецификации, группы).
            logger.LogDebug("Geometry computation failed for element {Id}: {Msg}", element.Id, ex.Message);
            return (0, 0, 0, 0, 0, 0);
        }
    }

    /// <summary>Получает Location элемента в метрах.</summary>
    private static (double X, double Y, double Z) GetLocation(Element element)
    {
        const double ftToM = 0.3048;

        try
        {
            XYZ? point = element switch
            {
                FamilyInstance fi => (fi.Location as LocationPoint)?.Point,
                _ => (element.Location as LocationPoint)?.Point
                       ?? (element.Location as LocationCurve)?.Curve.Evaluate(0.5, true),
            };

            if (point is not null)
            {
                return (point.X * ftToM, point.Y * ftToM, point.Z * ftToM);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Ожидаемо для элементов без Location — падаем на bbox ниже.
        }

        // Fallback — центр BoundingBox
        try
        {
            BoundingBoxXYZ? bbox = element.get_BoundingBox(null);
            if (bbox is { Enabled: true })
            {
                XYZ center = (bbox.Min + bbox.Max) / 2;
                return (center.X * ftToM, center.Y * ftToM, center.Z * ftToM);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Даже bbox недоступен — элемент не имеет пространственных характеристик.
        }

        return (0, 0, 0);
    }

    /// <summary>Проверяет, относится ли категория к Model-категориям с потенциальной геометрией.
    /// Использует CategoryType.Model (охватывает все Model-категории, включая MEP, элементы
    /// инженерных систем), а не хардкод BuiltInCategory — чтобы не пропускать ни одну категорию.</summary>
    private static bool IsModelCategory(Category? category)
    {
        if (category is null)
        {
            return false;
        }

        // CategoryType.Model охватывает все модельные категории: архитектура, конструкции, MEP, генплан.
        // Annotation и аналитические модели не имеют физической геометрии.
        return category.CategoryType == CategoryType.Model;
    }
}
