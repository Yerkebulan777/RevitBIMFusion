using Autodesk.Revit.DB;

namespace RevitUtils.Helpers
{
    public static class GlobalParameterHelper
    {
        /// <summary>
        /// Универсальный метод для создания или получения Глобального Параметра.
        /// </summary>
        public static GlobalParameter GetOrCreateGlobalParameter(Document doc, string name, ForgeTypeId specTypeId, object value = null)
        {
            if (!GlobalParametersManager.AreGlobalParametersAllowed(doc))
            {
                throw new InvalidOperationException("Глобальные параметры не поддерживаются в этом документе.");
            }

            GlobalParameter gp = null;
            ElementId existingId = GlobalParametersManager.FindByName(doc, name);

            using (Transaction t = new Transaction(doc, "Создание/Настройка глоб. параметра"))
            {
                t.Start();

                // 1. Получаем или Создаем
                if (existingId != ElementId.InvalidElementId)
                {
                    gp = doc.GetElement(existingId) as GlobalParameter;

                    // Проверка: если параметр существует, но имеет другой тип данных — это проблема.
                    if (gp != null && gp.GetDefinition().GetDataType() != specTypeId)
                    {
                        // Вариант А: Выбросить ошибку
                        // throw new InvalidOperationException($"Параметр '{name}' уже существует, но имеет другой тип.");

                        // Вариант Б: Удалить старый и создать новый (ОПАСНО, если параметр уже используется в размерах!)
                        // Для безопасности лучше просто вернуть существующий или предупредить пользователя.
                    }
                }
                else
                {
                    // Создаем новый
                    gp = GlobalParameter.Create(doc, name, specTypeId);
                }

                // 2. Задаем значение (если передано)
                if (gp != null && value != null)
                {
                    try
                    {
                        SetGlobalParameterValue(gp, value);
                    }
                    catch (Exception ex)
                    {
                        // Логируем ошибку, но не прерываем транзакцию создания, если это не критично
                        System.Diagnostics.Debug.WriteLine($"Не удалось установить значение для {name}: {ex.Message}");
                    }
                }

                t.Commit();
            }

            return gp;
        }

        /// <summary>
        /// Вспомогательный метод для установки значения Глобального Параметра.
        /// Определяет тип значения (Double, Int, String, ElementId) автоматически.
        /// </summary>
        public static void SetGlobalParameterValue(GlobalParameter gp, object value)
        {
            if (value == null) return;

            ParameterValue pv = null;

            // Определяем тип входящего значения и создаем соответствующий ParameterValue
            if (value is double dVal)
            {
                pv = new DoubleParameterValue(dVal);
            }
            else if (value is int iVal)
            {
                pv = new IntegerParameterValue(iVal);
            }
            else if (value is string sVal)
            {
                pv = new StringParameterValue(sVal);
            }
            else if (value is ElementId idVal)
            {
                pv = new ElementIdParameterValue(idVal);
            }
            else
            {
                throw new ArgumentException($"Тип данных '{value.GetType().Name}' не поддерживается для глобальных параметров.", nameof(value));
            }

            // Устанавливаем значение
            if (pv != null)
            {
                gp.SetValue(pv);
            }
        }
    }
}