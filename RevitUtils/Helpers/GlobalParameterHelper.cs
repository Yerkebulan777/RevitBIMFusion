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
        public static void SetGlobalParameterValue(GlobalParameter globalParameter, object value)
        {
            ParameterValue parameterValue = value switch
            {
                int intValue => new IntegerParameterValue(intValue),
                string stringValue => new StringParameterValue(stringValue),
                double doubleValue => new DoubleParameterValue(doubleValue),
                ElementId elementId => new ElementIdParameterValue(elementId),
                _ => throw new ArgumentException(value.GetType().Name, nameof(value))
            };

            globalParameter.SetValue(parameterValue);
        }


        /// <summary>
        /// Связывает параметр элемента с глобальным параметром
        /// </summary>
        /// <param name="param">Параметр элемента для связывания</param>
        /// <param name="globalParamId">Id глобального параметра</param>
        /// <returns>True если связывание успешно</returns>
        public static bool AssociateParameterWithGlobal(Parameter param, ElementId globalParamId)
        {
            if (param == null || param.IsReadOnly || globalParamId == ElementId.InvalidElementId)
            {
                return false;
            }

            try
            {
                // Проверяем, не связан ли уже параметр с этим глобальным параметром
                ElementId existingAssociation = param.GetAssociatedGlobalParameter();

                if (existingAssociation == globalParamId)
                {
                    return true; // Уже связан
                }

                param.AssociateWithGlobalParameter(globalParamId);
                return true;
            }
            catch
            {
                // Параметр не может быть связан с глобальным параметром
                return false;
            }
        }
    }
}