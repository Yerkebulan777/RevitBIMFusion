using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using RevitUtils.Models;
using SiteLayout.Models;

namespace SiteLayout.Services;

public sealed class MassFamilyParameterizationService(ILogger<MassFamilyParameterizationService> logger)
{
    private readonly ILogger<MassFamilyParameterizationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public bool EnsureFamilyParameters(Document familyDoc, Application app, bool markCreatedFromLines)
    {
        if (!familyDoc.IsFamilyDocument)
        {
            throw new ArgumentException("Document is not a family document.", nameof(familyDoc));
        }

        FamilyManager familyManager = familyDoc.FamilyManager;
        bool modified = false;

        foreach (SharedParameterDescriptor descriptor in ParameterConstants.ProjectSharedParameters)
        {
            if (EnsureSharedParameter(familyDoc, app, familyManager, descriptor))
            {
                modified = true;
            }
        }

        foreach (ParameterConstants.FamilyParameterDescriptor descriptor in ParameterConstants.FamilyParameters)
        {
            bool created;
            FamilyParameter parameter = EnsureFamilyParameter(familyManager, descriptor, out created);
            if (created)
            {
                modified = true;
                ApplyDefaultValue(familyManager, parameter, descriptor.Name);
            }
        }

        if (EnsureFormula(familyManager, ParameterConstants.TotalSaleableAreaParam, ParameterConstants.TotalSaleableAreaFormula))
        {
            modified = true;
        }

        if (EnsureFormula(familyManager, ParameterConstants.SaleableDensityParam, ParameterConstants.SaleableDensityFormula))
        {
            modified = true;
        }

        if (markCreatedFromLines && EnsureIntegerValue(familyManager, ParameterConstants.CreatedFromLinesParam, 1))
        {
            modified = true;
        }

        return modified;
    }

    private bool EnsureSharedParameter(
        Document familyDoc,
        Application app,
        FamilyManager familyManager,
        SharedParameterDescriptor descriptor)
    {
        FamilyParameter? existing = familyManager.get_Parameter(descriptor.Name);
        if (existing is not null
            && existing.IsShared
            && existing.GUID == descriptor.Guid
            && existing.Definition.GetDataType() == descriptor.SpecTypeId
            && existing.Definition.GetGroupTypeId() == descriptor.GroupTypeId
            && existing.IsInstance == descriptor.IsInstance)
        {
            return false;
        }

        SharedParameterHelper.AddSharedParameterToFamily(familyDoc, app, descriptor);
        return true;
    }

    private static FamilyParameter EnsureFamilyParameter(
        FamilyManager familyManager,
        ParameterConstants.FamilyParameterDescriptor descriptor,
        out bool created)
    {
        created = false;
        FamilyParameter? existing = familyManager.get_Parameter(descriptor.Name);

        if (existing is not null)
        {
            bool correct =
                !existing.IsShared &&
                existing.Definition.GetDataType() == descriptor.SpecTypeId &&
                existing.Definition.GetGroupTypeId() == descriptor.GroupTypeId &&
                existing.IsInstance == descriptor.IsInstance;

            if (correct)
            {
                return existing;
            }

            familyManager.RemoveParameter(existing);
        }

        created = true;
        return familyManager.AddParameter(descriptor.Name, descriptor.GroupTypeId, descriptor.SpecTypeId, descriptor.IsInstance);
    }

    private static void ApplyDefaultValue(FamilyManager familyManager, FamilyParameter parameter, string parameterName)
    {
        if (!TryGetDefaultValue(parameterName, out object? defaultValue))
        {
            return;
        }

        EnsureCurrentType(familyManager);
        FamilyType currentType = familyManager.CurrentType!;

        switch (parameter.StorageType)
        {
            case StorageType.Integer when defaultValue is int intValue:
            {
                int current = currentType.AsInteger(parameter) ?? 0;
                if (current != intValue)
                {
                    familyManager.Set(parameter, intValue);
                }
                break;
            }
            case StorageType.Double when defaultValue is double doubleValue:
            {
                double current = currentType.AsDouble(parameter) ?? 0.0;
                if (Math.Abs(current - doubleValue) > 1e-9)
                {
                    familyManager.Set(parameter, doubleValue);
                }
                break;
            }
        }
    }

    private static bool EnsureIntegerValue(FamilyManager familyManager, string parameterName, int expectedValue)
    {
        FamilyParameter? parameter = familyManager.get_Parameter(parameterName);
        if (parameter is null || parameter.StorageType != StorageType.Integer)
        {
            return false;
        }

        EnsureCurrentType(familyManager);
        FamilyType currentType = familyManager.CurrentType!;
        int currentValue = currentType.AsInteger(parameter) ?? 0;
        if (currentValue == expectedValue)
        {
            return false;
        }

        familyManager.Set(parameter, expectedValue);
        return true;
    }

    private bool EnsureFormula(FamilyManager familyManager, string parameterName, string expectedFormula)
    {
        FamilyParameter? parameter = familyManager.get_Parameter(parameterName);
        if (parameter is null)
        {
            _logger.LogWarning("Family parameter '{ParameterName}' not found for formula assignment", parameterName);
            return false;
        }

        string current = parameter.Formula ?? string.Empty;
        if (string.Equals(current, expectedFormula, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            familyManager.SetFormula(parameter, expectedFormula);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to set formula for parameter '{ParameterName}'", parameterName);
            return false;
        }
    }

    private static bool TryGetDefaultValue(string parameterName, out object? value)
    {
        value = parameterName switch
        {
            ParameterConstants.TotalFloorsParam => 1,
            ParameterConstants.ParapetHeightParam => UnitManager.MmToFoot(1000),
            ParameterConstants.FirstFloorHeightParam => UnitManager.MmToFoot(3500),
            ParameterConstants.TypicalFloorHeightParam => UnitManager.MmToFoot(3000),
            ParameterConstants.TypicalFloorSaleableAreaParam => 0.0,
            ParameterConstants.SaleableBuiltInCommercialAreaParam => 0.0,
            ParameterConstants.SaleableAttachedCommercialAreaParam => 0.0,
            ParameterConstants.SiteAreaParameterName => 0.0,
            ParameterConstants.CreatedFromLinesParam => 0,
            _ => null
        };

        return value is not null;
    }

    private static void EnsureCurrentType(FamilyManager familyManager)
    {
        if (familyManager.CurrentType is null)
        {
            _ = familyManager.NewType("Default");
        }
    }
}
