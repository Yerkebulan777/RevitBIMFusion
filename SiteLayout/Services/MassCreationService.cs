using Autodesk.Revit.DB;
using SiteLayout.Models;

namespace SiteLayout.Services
{
    public class MassCreationService
    {
        private readonly Document _doc;

        public MassCreationService(Document doc)
        {
            _doc = doc;
        }

        public FamilyInstance CreateParametricMass(
            IList<Curve> boundaryCurves,
            SiteLayoutParameters parameters,
            Level baseLevel)
        {
            FamilyInstance? massInstance = null;

            using (Transaction trans = new(_doc, "Create Parametric Mass"))
            {
                _ = trans.Start();

                // Создание In-Place семейства Mass
                massInstance = _doc.Create.NewFamilyInstance(
                    XYZ.Zero,
                    GetMassSymbol(),
                    baseLevel,
                    Autodesk.Revit.DB.Structure.StructuralType.NonStructural);

                // Редактирование семейства
                // Fix: Access Family from Symbol
                Document familyDoc = _doc.EditFamily(massInstance.Symbol.Family);

                using (Transaction famTrans = new(familyDoc, "Create Mass Form"))
                {
                    _ = famTrans.Start();

                    // Создание CurveLoop из выбранных линий
                    CurveLoop curveLoop = CreateCurveLoop(boundaryCurves, familyDoc);

                    // Создание Extrusion
                    SketchPlane sketchPlane = CreateSketchPlane(familyDoc);
                    double totalHeight = parameters.TotalHeight / 304.8; // мм в футы
                    Extrusion extrusion = CreateExtrusion(familyDoc, curveLoop, sketchPlane, totalHeight);

                    // Добавление параметров
                    AddFamilyParameters(familyDoc, parameters);

                    _ = famTrans.Commit();
                }

                _ = familyDoc.LoadFamily(_doc, new FamilyLoadOptions());
                _ = familyDoc.Close(false);

                _ = trans.Commit();
            }

            return massInstance;
        }

        private CurveLoop CreateCurveLoop(IList<Curve> curves, Document familyDoc)
        {
            CurveLoop curveLoop = new();
            foreach (Curve curve in curves)
            {
                // Трансформация координат в систему семейства
                Curve transformedCurve = TransformCurveToFamily(curve);
                curveLoop.Append(transformedCurve);
            }
            return curveLoop;
        }

        private Curve TransformCurveToFamily(Curve curve)
        {
            // Преобразование кривой из проекта в локальные координаты семейства
            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            return Line.CreateBound(start, end);
        }

        private SketchPlane CreateSketchPlane(Document familyDoc)
        {
            Plane plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
            return SketchPlane.Create(familyDoc, plane);
        }

        private Extrusion CreateExtrusion(
            Document familyDoc,
            CurveLoop profile,
            SketchPlane sketchPlane,
            double height)
        {
            // Fix: Convert CurveLoop to CurveArrArray for FamilyItemFactory
            CurveArrArray curveArrArray = new();
            CurveArray curveArray = new();
            foreach (Curve curve in profile)
            {
                curveArray.Append(curve);
            }
            curveArrArray.Append(curveArray);

            Extrusion extrusion = familyDoc.FamilyCreate.NewExtrusion(
                true,
                curveArrArray,
                sketchPlane,
                height);

            return extrusion;
        }

        private void AddFamilyParameters(Document familyDoc, SiteLayoutParameters parameters)
        {
            FamilyManager famManager = familyDoc.FamilyManager;

            // Fix: Use GroupTypeId and SpecTypeId for Revit 2025
            FamilyParameter firstFloorParam = famManager.AddParameter(
                "Высота_1_Этаж",
                GroupTypeId.Geometry,
                SpecTypeId.Length,
                false);

            FamilyParameter typicalFloorParam = famManager.AddParameter(
                "Высота_Типовой_Этаж",
                GroupTypeId.Geometry,
                SpecTypeId.Length,
                false);

            FamilyParameter floorsCountParam = famManager.AddParameter(
                "Количество_Типовых_Этажей",
                GroupTypeId.Geometry,
                SpecTypeId.Int.Integer,
                false);

            // Установка значений
            famManager.Set(firstFloorParam, parameters.FirstFloorHeight / 304.8);
            famManager.Set(typicalFloorParam, parameters.TypicalFloorHeight / 304.8);
            famManager.Set(floorsCountParam, parameters.TypicalFloorsCount);
        }

        private FamilySymbol? GetMassSymbol()
        {
            Element collector = new FilteredElementCollector(_doc)
                .OfClass(typeof(FamilySymbol))
                .OfCategory(BuiltInCategory.OST_Mass)
                .FirstOrDefault();

            return collector as FamilySymbol;
        }

        private class FamilyLoadOptions : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }

            public bool OnSharedFamilyFound(
                Family sharedFamily,
                bool familyInUse,
                out FamilySource source,
                out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }
    }
}
