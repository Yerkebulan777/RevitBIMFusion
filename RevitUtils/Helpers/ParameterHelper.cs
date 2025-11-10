using Autodesk.Revit.DB;
using System.Diagnostics;
using System.Text;

namespace RevitUtils.RevitHelpers
{
    public static class ParameterHelper
    {
        /// <summary>
        /// Sets parameter value
        /// </summary>
        public static bool SetParamValue(Element element, string paramName, object value)
        {
            Parameter? parameter = element.LookupParameter(paramName);

            if (parameter != null)
            {
                // Parameter exists and element is guaranteed to be non-null
                Debug.Assert(!parameter.IsReadOnly, $"Parameter '{paramName}' is read-only on element {element.Id}");

                if (!parameter.IsReadOnly)
                {
                    switch (parameter.StorageType)
                    {
                        case StorageType.Double:
                            if (value is double doubleVal)
                            {
                                return parameter!.Set(doubleVal);
                            }
                            return parameter!.Set(Convert.ToDouble(value));

                        case StorageType.Integer:
                            if (value is int intVal)
                            {
                                return parameter!.Set(intVal);
                            }
                            return parameter!.Set(Convert.ToInt32(value));

                        case StorageType.String:
                            if (value is string strVal)
                            {
                                return parameter!.Set(strVal);
                            }
                            return parameter!.Set(Convert.ToString(value));
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Gets numeric parameter value by BuiltInParameter
        /// </summary>
        public static double GetValueAsDouble(Element element, BuiltInParameter paramId)
        {
            Parameter parameter = element.get_Parameter(paramId);
            return parameter.HasValue ? parameter.AsDouble() : 0;
        }

        /// <summary>
        /// Validates presence of shared parameter in project
        /// </summary>
        public static bool ValidateSharedParameter(Document doc, Guid guid, StringBuilder messageBuilder)
        {
            SharedParameterElement sharedParam = SharedParameterElement.Lookup(doc, guid);

            if (sharedParam is null)
            {
                _ = messageBuilder.AppendLine("Shared parameter not found in the project");
                _ = messageBuilder.AppendLine("Add the parameter via Manage > Shared Parameters");
                return false;
            }

            _ = messageBuilder.AppendLine($"Parameter found: {sharedParam.Name}");
            return true;
        }


    }
}