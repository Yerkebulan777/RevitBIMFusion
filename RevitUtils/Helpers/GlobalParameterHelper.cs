using Autodesk.Revit.DB;

namespace RevitUtils.Helpers
{
    // ForgeTypeId unavailable in REVIT2019 — все публичные методы этого хелпера
    // завязаны на ForgeTypeId specTypeId. В R19 хелпер не компилируется.
#if !REVIT2019
    public static class GlobalParameterHelper
    {
        /// <summary>
        /// Универсальный метод для создания или получения Глобального Параметра.
        /// Если документ уже находится в транзакции (IsModifiable), выполняет операцию без создания новой транзакции.
        /// </summary>
        public static GlobalParameter? GetOrCreateGlobalParameter(Document doc, string name, ForgeTypeId specTypeId)
        {
            if (!GlobalParametersManager.AreGlobalParametersAllowed(doc))
            {
                return null;
            }

            GlobalParameter? gp = null;

            void CreateOrGetParameter()
            {
                ElementId existingId = GlobalParametersManager.FindByName(doc, name);

                if (existingId != ElementId.InvalidElementId)
                {
                    gp = doc.GetElement(existingId) as GlobalParameter;

                    if (gp != null && gp.GetDefinition().GetDataType() != specTypeId)
                    {
                        throw new InvalidOperationException($"Параметр '{name}' имеет другой тип данных.");
                    }
                }
                else
                {
                    gp = GlobalParameter.Create(doc, name, specTypeId);
                }
            }

            // Если документ уже в транзакции, выполняем без создания новой
            if (doc.IsModifiable)
            {
                CreateOrGetParameter();
            }
            else
            {
                TransactionHelper.CreateTransaction(doc, "Создание глобального параметра", CreateOrGetParameter);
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
#endif
}