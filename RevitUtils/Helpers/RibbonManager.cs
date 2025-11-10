using Autodesk.Revit.UI;
using System.Diagnostics;
using System.Windows.Media;

namespace RevitUtils.RevitHelpers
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
                RibbonPanel panel = RibbonPanelHelper.CreatePanel(application, panelName, tabName);
                List<PushButton> buttons = [];

                foreach (Tuple<Type, string> buttonData in buttonDataList)
                {
                    Type commandType = buttonData.Item1;
                    string buttonText = buttonData.Item2;
                    PushButton pushButton = panel.AddPushButton(commandType, buttonText);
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