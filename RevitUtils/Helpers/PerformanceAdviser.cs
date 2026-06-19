using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

internal class FlippedDoorCheck : IPerformanceAdviserRule
{
    private readonly string m_name;
    private readonly string m_description;
    private readonly FailureDefinitionId m_doorWarningId;
    private readonly FailureDefinition m_doorWarning;
    private List<ElementId> m_FlippedDoors = [];

    #region Конструктор

    public FlippedDoorCheck()
    {
        m_name = "Flipped Door Check";
        m_description = "An API-based rule to search for and return any doors that are face-flipped";
        m_doorWarningId = new FailureDefinitionId(new Guid("25570B8FD4AD42baBD78469ED60FB9A3"));
        m_doorWarning = FailureDefinition.CreateFailureDefinition(m_doorWarningId, FailureSeverity.Warning, "Some doors in this project are face-flipped.");
    }

    #endregion


    #region Реализация IPerformanceAdviserRule

    /// <summary>Инициализирует список перевёрнутых дверей перед проверкой.</summary>
    public void InitCheck(Document document)
    {
        if (m_FlippedDoors == null)
        {
            m_FlippedDoors = [];
        }
        else
        {
            m_FlippedDoors.Clear();
        }

        return;
    }

    /// <summary>Проверяет элемент и добавляет его в список, если дверь перевёрнута.</summary>

    public void ExecuteElementCheck(Document document, Element element)
    {
        if (element is FamilyInstance doorCurrent)
        {
            if (doorCurrent.FacingFlipped)
            {
                m_FlippedDoors.Add(doorCurrent.Id);
            }
        }
    }

    /// <summary>Публикует предупреждение, если найдены перевёрнутые двери.</summary>
    public void FinalizeCheck(Document document)
    {
        if (m_FlippedDoors.Count == 0)
        {
            System.Diagnostics.Debug.WriteLine("No doors were flipped.  Test passed.");
        }
        else
        {
            // Передаём идентификаторы перевёрнутых дверей обработчику оповещений Revit.
            FailureMessage fm = new(m_doorWarningId);
            _ = fm.SetFailingElements(m_FlippedDoors);
            Transaction failureReportingTransaction = new(document, "Failure reporting transaction");
            _ = failureReportingTransaction.Start();
            _ = document.PostFailure(fm);
            _ = failureReportingTransaction.Commit();
            m_FlippedDoors.Clear();
        }
    }

    /// <summary>Возвращает описание правила.</summary>
    public string GetDescription() => m_description;

    /// <summary>Возвращает фильтр элементов (только двери).</summary>
    public ElementFilter GetElementFilter(Document document) => new ElementCategoryFilter(BuiltInCategory.OST_Doors);

    /// <summary>Возвращает имя правила.</summary>
    public string GetName() => m_name;

    /// <summary>Сообщает, проходит ли правило по элементам.</summary>
    public bool WillCheckElements() => true;

    #endregion

}


