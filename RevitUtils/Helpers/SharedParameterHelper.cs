using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using RevitUtils.Models;
using System.IO;

namespace RevitUtils.Helpers;

/// <summary>
/// Helper for creating and binding shared (project) parameters in a Revit document.
/// </summary>
public static class SharedParameterHelper
{
    private const string DefinitionGroupName = "RevitBIMFusion";

    /// <summary>
    /// Ensures that all specified shared parameters exist in the project and are correctly bound.
    /// If a parameter does not exist, it is created. If it exists but is misconfigured, it is recreated.
    /// Must be called within an active transaction.
    /// </summary>
    /// <param name="doc">The Revit document.</param>
    /// <param name="app">The Revit application (needed for shared parameter file access).</param>
    /// <param name="descriptors">Parameter descriptors to ensure.</param>
    public static void EnsureProjectSharedParameters(Document doc, Application app, IEnumerable<SharedParameterDescriptor> descriptors)
    {
        string originalFilePath = app.SharedParametersFilename;
        string tempFilePath = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion_{Guid.NewGuid():N}.txt");

        try
        {
            // Create temp shared parameter file
            using (File.Create(tempFilePath)) { }

            app.SharedParametersFilename = tempFilePath;
            DefinitionFile defFile = app.OpenSharedParameterFile();
            DefinitionGroup defGroup = defFile.Groups.get_Item(DefinitionGroupName)
                                       ?? defFile.Groups.Create(DefinitionGroupName);

            foreach (SharedParameterDescriptor descriptor in descriptors)
            {
                EnsureSingleParameter(doc, defGroup, descriptor);
            }
        }
        finally
        {
            app.SharedParametersFilename = originalFilePath;

            try { File.Delete(tempFilePath); }
            catch { /* best effort cleanup */ }
        }
    }

    private static void EnsureSingleParameter(Document doc, DefinitionGroup defGroup, SharedParameterDescriptor descriptor)
    {
        // Create external definition with stable GUID
        ExternalDefinitionCreationOptions options = new(descriptor.Name, descriptor.SpecTypeId)
        {
            GUID = descriptor.Guid
        };

        ExternalDefinition? definition = defGroup.Definitions.get_Item(descriptor.Name) as ExternalDefinition
                         ?? defGroup.Definitions.Create(options) as ExternalDefinition;

        if (definition == null)
        {
            return;
        }

        BindingMap bindingMap = doc.ParameterBindings;
        ElementBinding? existingBinding = bindingMap.get_Item(definition) as ElementBinding;

        if (IsBindingCorrect(doc, definition, existingBinding, descriptor))
        {
            return;
        }

        // Remove incorrect binding if present
        if (existingBinding != null)
        {
            _ = bindingMap.Remove(definition);
        }

        // Create correct binding
        CategorySet categorySet = new();
        _ = categorySet.Insert(doc.Settings.Categories.get_Item(descriptor.Category));

        ElementBinding binding = descriptor.IsInstance
            ? new InstanceBinding(categorySet)
            : new TypeBinding(categorySet);

        _ = bindingMap.Insert(definition, binding, descriptor.GroupTypeId);
    }

    private static bool IsBindingCorrect(Document doc, ExternalDefinition definition, ElementBinding? existing, SharedParameterDescriptor descriptor)
    {
        if (existing == null)
        {
            return false;
        }

        if (definition.GetDataType() != descriptor.SpecTypeId)
        {
            return false;
        }

        // Check binding type (instance vs type)
        bool isInstanceBinding = existing is InstanceBinding;
        if (isInstanceBinding != descriptor.IsInstance)
        {
            return false;
        }

        // Check that target category is included
        Category targetCategory = doc.Settings.Categories.get_Item(descriptor.Category);
        return existing.Categories.Contains(targetCategory);
    }
}
