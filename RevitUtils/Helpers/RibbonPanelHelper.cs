using Autodesk.Revit.UI;
using System.Reflection;

namespace RevitUtils.RevitHelpers
{
    public static class RibbonPanelHelper
    {
        public static PushButton AddPushButton<TCommand>(this RibbonPanel panel, string buttonText) where TCommand : IExternalCommand, new()
        {
            Type commandType = typeof(TCommand);
            return panel.AddPushButton(commandType, buttonText);
        }

        public static PushButton AddPushButton(this RibbonPanel panel, Type commandType, string buttonText)
        {
            string buttonName = commandType.FullName ?? throw new InvalidOperationException($"Не удалось определить полное имя для команды {commandType.Name}");
            Assembly assembly = Assembly.GetAssembly(commandType) ?? throw new InvalidOperationException($"Не удалось определить сборку для команды {commandType.Name}");
            string assemblyPath = assembly.Location;

            if (string.IsNullOrEmpty(assemblyPath))
            {
                throw new InvalidOperationException($"Не удалось определить путь к сборке для команды {commandType.Name}");
            }

            PushButtonData buttonData = new(
                buttonName,
                buttonText,
                assemblyPath,
                commandType.FullName
            );

            return panel.AddItem(buttonData) as PushButton ?? throw new InvalidOperationException("Не удалось создать PushButton");
        }


        public static RibbonPanel CreatePanel(UIControlledApplication application, string panelName, string tabName)
        {
            RibbonPanel? resultPanel = default;
            application.CreateRibbonTab(tabName);

            foreach (RibbonPanel ribbonPanel in application.GetRibbonPanels(tabName))
            {
                if (ribbonPanel.Name.Equals(panelName))
                {
                    resultPanel = ribbonPanel;
                    break;
                }
            }

            RibbonPanel panel = resultPanel ?? application.CreateRibbonPanel(tabName, panelName);
            return panel;
        }


        public static PulldownButton AddPullDownButton(this RibbonPanel panel, string internalName, string buttonText)
        {
            PulldownButtonData itemData = new(internalName, buttonText);
            return panel.AddItem(itemData) as PulldownButton ?? throw new InvalidOperationException("Не удалось создать PulldownButton");
        }


        public static SplitButton AddSplitButton(this RibbonPanel panel, string internalName, string buttonText)
        {
            SplitButtonData itemData = new(internalName, buttonText);
            return (SplitButton)panel.AddItem(itemData) ?? throw new InvalidOperationException("Не удалось создать SplitButton");
        }


        public static RadioButtonGroup AddRadioButtonGroup(this RibbonPanel panel, string internalName)
        {
            RadioButtonGroupData itemData = new(internalName);
            return (RadioButtonGroup)panel.AddItem(itemData) ?? throw new InvalidOperationException("Не удалось создать RadioButtonGroup");
        }


        public static ComboBox AddComboBox(this RibbonPanel panel, string internalName)
        {
            ComboBoxData itemData = new(internalName);
            return (ComboBox)panel.AddItem(itemData) ?? throw new InvalidOperationException("Не удалось создать ComboBox");
        }

    }
}
