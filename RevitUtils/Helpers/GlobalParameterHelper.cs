using Autodesk.Revit.DB;

namespace RevitUtils.Helpers
{
    public static class GlobalParameterHelper
    {
        /// <summary>
        /// Универсальный метод для создания или получения Глобального Параметра.
        /// </summary>
        public static GlobalParameter? GetOrCreateGlobalParameter(Document doc, string name, ForgeTypeId specTypeId)
        {
            GlobalParameter? gp = null;

            if (GlobalParametersManager.AreGlobalParametersAllowed(doc))
            {
                ElementId existingId = GlobalParametersManager.FindByName(doc, name);

                using Transaction t = new(doc, "Создание/Настройка глоб. параметра");

                _ = t.Start();

                if (existingId != ElementId.InvalidElementId)
                {
                    gp = doc.GetElement(existingId) as GlobalParameter;

                    if (gp != null && gp.GetDefinition().GetDataType() != specTypeId)
                    {
                        throw new InvalidOperationException($"Параметр имеет другой тип");
                    }
                }
                else if (existingId == ElementId.InvalidElementId)
                {
                    gp = GlobalParameter.Create(doc, name, specTypeId);
                }

                _ = t.Commit();
            }

            return gp;
        }

        /// <summary>
        /// Вспомогательный метод для установки значения Глобального Параметра.
        /// Определяет тип значения (Double, Int, String, ElementId) автоматически.
        /// </summary>
        public static void SetGlobalParameterValue(GlobalParameter gp, object? value)
        {
            if (value == null)
            {
                return;
            }

            ParameterValue pv = value is double dVal
                ? new DoubleParameterValue(dVal)
                : value is int iVal
                    ? new IntegerParameterValue(iVal)
                    : value is string sVal
                    ? new StringParameterValue(sVal)
                    : value is ElementId idVal
                    ? (ParameterValue)new ElementIdParameterValue(idVal)
                    : throw new ArgumentException($"Тип данных '{value.GetType().Name}' не поддерживается для глобальных параметров.", nameof(value));

            // Определяем тип входящего значения и создаем соответствующий ParameterValue

            // Устанавливаем значение
            if (pv != null)
            {
                gp.SetValue(pv);
            }
        }
    }
}