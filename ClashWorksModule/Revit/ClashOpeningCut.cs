using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CutResult = ClashWorksModule.Core.ClashOpeningDecision.CutResult;

namespace ClashWorksModule.Revit;

/// <summary>Checks the regenerated host before the pair is tagged and the transaction commits.</summary>
internal static class ClashOpeningCut
{
    // False requests a fresh native attempt. Any other failure must stop the operation.
    public static bool Verify(Element host, ElementId assemblyId, Element created, double before, bool updatingFamily)
    {
        Document document = host.Document;
        if (document.IsWorkshared && created.WorksetId.IntegerValue != host.WorksetId.IntegerValue
            && created.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM) is { IsReadOnly: false } partition)
        {
            _ = partition.Set(host.WorksetId.IntegerValue);
        }
        document.Regenerate();
        double after = MeasureElementSolidVolume(host);
        // Moving or shrinking an existing family need not decrease volume. It must still cut this host.
        CutResult result = updatingFamily
            ? CheckExistingFamily(host, created)
            : ClashOpeningDecision.CheckNewCut(before, after, ClashOpeningGeometry.MinimumIntersectionVolume, created is FamilyInstance);
        ClashOpeningHostedFamily.LogState(created, host, result, before, after);
        if (host.AssemblyInstanceId != assemblyId)
        {
            throw new ClashOpeningException("Изменилась принадлежность конструкции к сборке. Операция отменена.");
        }
        if (result == CutResult.RetryNative)
        {
            return false;
        }
        if (result == CutResult.Reject)
        {
            throw new ClashOpeningException(updatingFamily
                ? "Семейство больше не вырезает проём в конструкции. Изменение отменено."
                : "Не подтверждено уменьшение объёма конструкции. Системный проём отменён.");
        }
        if (document.IsWorkshared && created.WorksetId.IntegerValue != host.WorksetId.IntegerValue)
        {
            throw new ClashOpeningException("Не удалось разместить отверстие в рабочем наборе конструкции.");
        }
        return true;
    }

    private static CutResult CheckExistingFamily(Element host, Element created)
    {
        // FindInserts also reports hosted objects that haven't made a cut. Use the
        // original faces here, as copies of the solids lose the generating IDs.
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        using GeometryElement? geometry = host.get_Geometry(options);
        if (geometry is null)
        {
            return CutResult.Reject;
        }
        foreach (Solid solid in geometry.OfType<Solid>())
        {
            foreach (Face face in solid.Faces)
            {
                if (host.GetGeneratingElementIds(face).Contains(created.Id))
                {
                    return CutResult.Verified;
                }
            }
        }
        return CutResult.Reject;
    }

    public static double MeasureElementSolidVolume(Element element)
    {
        try
        {
            using ExtractedElementGeometry geometry = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(element);
            return geometry.Solids.Sum(solid => Math.Abs(solid.Volume));
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return 0;
        }
    }
}
