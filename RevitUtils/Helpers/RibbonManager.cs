using Autodesk.Revit.UI;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows.Media;

namespace RevitUtils.Helpers
{
    public static class RibbonManager
    {
        public static void CreateRibbon(
            UIControlledApplication application,
            string tabName,
            string panelName,
            List<Tuple<Type, string>> buttonDataList,
            ImageSource smallIcon,
            ImageSource largeIcon)
        {
            try
            {
                application.CreateRibbonTab(tabName);
                RibbonPanel panel = application.GetRibbonPanels(tabName)
                    .FirstOrDefault(ribbonPanel => ribbonPanel.Name.Equals(panelName))
                    ?? application.CreateRibbonPanel(tabName, panelName);
                List<PushButton> buttons = [];

                MethodInfo addPushButtonMethod = typeof(Nice3point.Revit.Extensions.RibbonExtensions)
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .First(method => method.Name == "AddPushButton"
                        && method.IsGenericMethodDefinition
                        && method.GetParameters().Length == 2);

                foreach (Tuple<Type, string> buttonData in buttonDataList)
                {
                    Type commandType = buttonData.Item1;
                    string buttonText = buttonData.Item2;
                    MethodInfo genericMethod = addPushButtonMethod.MakeGenericMethod(commandType);
                    PushButton pushButton = (PushButton)genericMethod.Invoke(null, new object[] { panel, buttonText })
                        ?? throw new InvalidOperationException("Не удалось создать PushButton");
                    buttons.Add(pushButton);
                }

                try
                {
                    if (smallIcon != null && largeIcon != null)
                    {
                        foreach (PushButton button in buttons)
                        {
                            button.Image = smallIcon;
                            button.LargeImage = largeIcon;
                        }
                        Debug.WriteLine("Иконки успешно применены ко всем кнопкам");
                    }
                    else
                    {
                        if (smallIcon == null)
                        {
                            Debug.WriteLine("Предупреждение: Маленькая иконка не загружена");
                        }

                        if (largeIcon == null)
                        {
                            Debug.WriteLine("Предупреждение: Большая иконка не загружена");
                        }

                        Debug.WriteLine("Кнопки будут использовать системные иконки по умолчанию");
                    }
                }
                catch (Exception iconEx)
                {
                    Debug.WriteLine($"Ошибка при загрузке иконок: {iconEx.Message}");
                    Debug.WriteLine($"StackTrace: {iconEx.StackTrace}");
                }
            }
            catch (Exception ex)
            {
                _ = TaskDialog.Show("Ошибка создания ribbon", ex.Message);
                throw;
            }
        }
    }
}