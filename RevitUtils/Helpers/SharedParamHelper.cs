using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Models;
using System.IO;

namespace RevitUtils.Helpers;

// ForgeTypeId unavailable in REVIT2019. Хелпер завязан на SharedParameterDescriptor
// (тоже ForgeTypeId) и на API ExternalDefinitionCreationOptions/Parameter.Create,
// появившийся в Revit 2022. В R19 соответствующая функциональность не используется.
#if !REVIT2019
/// <summary>
/// Helper for creating and binding shared (project) parameters in a Revit document.
/// </summary>
public static class SharedParamHelper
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
    public static void EnsureProjectSharedParameters(Document doc, Application app, IEnumerable<SharedParameterDescriptor> descriptors, ILogger? logger = null)
    {
        string originalFilePath = app.SharedParametersFilename;
        string tempFilePath = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion_{Guid.NewGuid():N}.txt");

        try
        {
            // Create temp shared parameter file with valid header
            using (StreamWriter sw = File.CreateText(tempFilePath))
            {
                sw.WriteLine("# This is a Revit shared parameter file.");
                sw.WriteLine("*META	VERSION	MINVERSION");
                sw.WriteLine("META	2	1");
                sw.WriteLine("*GROUP	ID	NAME");
                sw.WriteLine("*PARAM	GUID	NAME	DATATYPE	DATACATEGORY	GROUP	VISIBLE	DESCRIPTION	USERMODIFIABLE");
            }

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

            try
            { File.Delete(tempFilePath); }
            catch (IOException ex) { logger?.LogDebug(ex, "Temp shared parameter file already deleted or locked: {Path}", tempFilePath); }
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
        Definition? projectDefinition = GetProjectDefinition(doc, descriptor.Guid);
        ElementBinding? existingBinding = projectDefinition != null
            ? bindingMap.get_Item(projectDefinition) as ElementBinding
            : null;

        if (IsBindingCorrect(doc, projectDefinition, existingBinding, descriptor))
        {
            return;
        }

        // Remove incorrect binding if present
        if (projectDefinition != null)
        {
            _ = bindingMap.Remove(projectDefinition);
        }

        // Create correct binding
        CategorySet categorySet = new();
        _ = categorySet.Insert(doc.Settings.Categories.get_Item(descriptor.Category));

        ElementBinding binding = descriptor.IsInstance
            ? new InstanceBinding(categorySet)
            : new TypeBinding(categorySet);

        _ = bindingMap.Insert(definition, binding, descriptor.GroupTypeId);
    }

    private static bool IsBindingCorrect(Document doc, Definition? definition, ElementBinding? existing, SharedParameterDescriptor descriptor)
    {
        if (existing == null || definition == null)
        {
            return false;
        }

        if (definition.GetDataType() != descriptor.SpecTypeId)
        {
            return false;
        }

        if (definition.GetGroupTypeId() != descriptor.GroupTypeId)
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

    private static Definition? GetProjectDefinition(Document doc, Guid guid)
    {
        DefinitionBindingMapIterator it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext())
        {
            Definition d = it.Key;
            if (d is ExternalDefinition ed && ed.GUID == guid)
            {
                return d;
            }
        }
        return null;
    }
    /// <summary>
    /// Adds a shared parameter to a family document.
    /// </summary>
    public static void AddSharedParameterToFamily(Document familyDoc, Application app, SharedParameterDescriptor descriptor, ILogger? logger = null)
    {
        if (!familyDoc.IsFamilyDocument)
        {
            throw new ArgumentException("Document is not a family document.", nameof(familyDoc));
        }

        string originalFilePath = app.SharedParametersFilename;
        string tempFilePath = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion_Family_{Guid.NewGuid():N}.txt");

        try
        {
            // Create temp shared parameter file with valid header
            using (StreamWriter sw = File.CreateText(tempFilePath))
            {
                sw.WriteLine("# This is a Revit shared parameter file.");
                sw.WriteLine("*META	VERSION	MINVERSION");
                sw.WriteLine("META	2	1");
                sw.WriteLine("*GROUP	ID	NAME");
                sw.WriteLine("*PARAM	GUID	NAME	DATATYPE	DATACATEGORY	GROUP	VISIBLE	DESCRIPTION	USERMODIFIABLE");
            }

            app.SharedParametersFilename = tempFilePath;
            DefinitionFile defFile = app.OpenSharedParameterFile();
            DefinitionGroup defGroup = defFile.Groups.get_Item(DefinitionGroupName)
                                       ?? defFile.Groups.Create(DefinitionGroupName);

            // Create external definition with stable GUID
            ExternalDefinitionCreationOptions options = new(descriptor.Name, descriptor.SpecTypeId)
            {
                GUID = descriptor.Guid
            };

            ExternalDefinition? definition = defGroup.Definitions.get_Item(descriptor.Name) as ExternalDefinition
                             ?? defGroup.Definitions.Create(options) as ExternalDefinition;

            if (definition is null)
            {
                throw new InvalidOperationException($"Could not create external definition for {descriptor.Name}");
            }

            FamilyManager familyManager = familyDoc.FamilyManager;
            FamilyParameter? existingParam = familyManager.get_Parameter(descriptor.Name);

            if (existingParam is not null)
            {
                if (existingParam.IsShared
                    && existingParam.GUID == descriptor.Guid
                    && existingParam.Definition.GetGroupTypeId() == descriptor.GroupTypeId
                    && existingParam.IsInstance == descriptor.IsInstance)
                {
                    return;
                }

                familyManager.RemoveParameter(existingParam);
            }

            _ = familyManager.AddParameter(definition, descriptor.GroupTypeId, descriptor.IsInstance);
        }
        finally
        {
            app.SharedParametersFilename = originalFilePath;

            try
            { File.Delete(tempFilePath); }
            catch (IOException ex) { logger?.LogDebug(ex, "Temp shared parameter family file already deleted or locked: {Path}", tempFilePath); }
        }
    }
}
#endif
