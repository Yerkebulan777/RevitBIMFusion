using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using Color = Autodesk.Revit.DB.Color;
using Level = Autodesk.Revit.DB.Level;
using View = Autodesk.Revit.DB.View;

namespace RevitUtils.Helpers
{
    public static class ViewHelper
    {
        #region 3dView

        public static View3D Create3DView(Document doc, string viewName, ILogger? logger = null)
        {
            View3D? view3d = null;

            ViewFamilyType viewFamly = doc.CollectElements()
                .OfClass<ViewFamilyType>()
                .Cast<ViewFamilyType>()
                .First(vft => vft.ViewFamily == ViewFamily.ThreeDimensional);

            using (Transaction trx = new(doc, "Create3DView"))
            {
                TransactionStatus status = trx.Start();

                if (status == TransactionStatus.Started)
                {
                    try
                    {
                        view3d = View3D.CreateIsometric(doc, viewFamly.Id);
                        view3d.Name = viewName;
                        status = trx.Commit();
                    }
                    catch (Exception ex)
                    {
                        logger?.LogError(ex, "Failed to create 3D view '{ViewName}' in document", viewName);

                        if (!trx.HasEnded())
                        {
                            status = trx.RollBack();
                        }
                    }
                    finally
                    {
                        viewFamly.Dispose();
                    }
                }
            }

            return view3d!;
        }


        public static View3D Get3dView(Document doc, string viewName = "3DView")
        {
            foreach (View3D view3d in doc.CollectElements().OfClass<View3D>())
            {
                if (!view3d.IsTemplate && view3d.Name.Equals(viewName))
                {
                    return view3d;
                }
            }
            return Create3DView(doc, viewName);
        }

        #endregion


        #region PlanView

        public static ViewPlan? GetPlanByLevel(UIDocument uidoc, Level level, string prefix = "Preview")
        {
            if (level == null || uidoc == null || !uidoc.IsValidObject)
            {
                return null;
            }
            Document doc = uidoc.Document;
            string viewName = prefix + level.Name.Trim();
            foreach (ViewPlan plan in doc.CollectElements().OfClass<ViewPlan>())
            {
                if (!plan.IsTemplate && level.Id.Equals(plan.GenLevel.Id))
                {
                    return plan;
                }
            }
            return CreatePlanView(doc, level, viewName);
        }


        public static ViewPlan CreatePlanView(Document doc, Level level, string name)
        {
            ViewPlan? floorPlan = null;

            TransactionHelper.CreateTransaction(doc, "CreateFloorPlan", () =>
            {
                ViewFamilyType vft = doc.CollectElements()
                .OfClass<ViewFamilyType>()
                .Cast<ViewFamilyType>()
                .First(x => ViewFamily.FloorPlan == x.ViewFamily);
                floorPlan = ViewPlan.Create(doc, vft.Id, level.Id);
                floorPlan.DisplayStyle = DisplayStyle.ShadingWithEdges;
                floorPlan.Discipline = ViewDiscipline.Coordination;
                floorPlan.DetailLevel = ViewDetailLevel.Fine;
                floorPlan.Name = name;
            });

            return floorPlan!;
        }

        #endregion


        #region Settings

        public static void SetViewSettings(Document doc, View view, ViewDiscipline discipline, DisplayStyle style, ViewDetailLevel detail, ILogger? logger = null)
        {
            using Transaction trans = new(doc);
            try
            {
                TransactionStatus status = trans.Start("SetViewSettings");
                if (status == TransactionStatus.Started && view is View3D view3D)
                {

                    view3D.ViewTemplateId = ElementId.InvalidElementId;
                    view3D.IsSectionBoxActive = false;
                    view3D.Discipline = discipline;
                    view3D.DisplayStyle = style;
                    view3D.DetailLevel = detail;

                    _ = trans.Commit();
                }
            }
            finally
            {
                logger?.LogDebug("Set view settings for {ViewName}", view.Name);
            }

        }

        #endregion


        #region ZoomInView
        public static void ZoomElementInView(UIDocument uidoc, View view, BoundingBoxXYZ box)
        {
            UIView? uiview = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId.Equals(view.Id));
            if (box != null && box.Enabled)
            {
                uiview?.ZoomAndCenterRectangle(box.Min, box.Max);
            }
        }
        #endregion


        #region BoundingBox
        public static BoundingBoxXYZ CreateBoundingBox(XYZ centroid, double offset = 7)
        {
            BoundingBoxXYZ bbox = new();
            XYZ vector = new(offset, offset, offset);
            bbox.Min = centroid - vector;
            bbox.Max = centroid + vector;
            bbox.Enabled = true;
            return bbox;
        }


        public static BoundingBoxXYZ CreateBoundingBox(View view, Element element, XYZ? centroid, double offset = 7)
        {
            BoundingBoxXYZ bbox = element.get_BoundingBox(view);
            if (centroid != null && bbox != null && bbox.Enabled)
            {
                bbox.Min = new XYZ(centroid.X - offset, centroid.Y - offset, bbox.Min.Z);
                bbox.Max = new XYZ(centroid.X + offset, centroid.Y + offset, bbox.Max.Z);
            }
            else
            {
                bbox = CreateBoundingBox(centroid ?? XYZ.Zero, offset);
                bbox.Min = new XYZ(bbox.Min.X, bbox.Min.Y, view.Origin.Z);
                bbox.Max = new XYZ(bbox.Max.X, bbox.Max.Y, view.Origin.Z);
            }
            return bbox;
        }

        #endregion


        #region Categories

        public static void SetCategoriesToVisible(Document doc, View view, IList<BuiltInCategory>? toHide = default, ILogger? logger = null)
        {
            using Transaction trx = new(doc, "CategoriesVisible");

            try
            {
                HashSet<ElementId> toHideIds = toHide != null
                    ? [.. toHide.Select(bic => new ElementId(bic))]
                    : [];

                if (TransactionStatus.Started == trx.Start())
                {
                    foreach (ElementId catId in ParameterFilterUtilities.GetAllFilterableCategories())
                    {
                        Category cat = Category.GetCategory(doc, catId);

                        if (cat is Category category && view.CanCategoryBeHidden(category.Id))
                        {
                            if (toHide != null && toHideIds.Contains(catId))
                            {
                                view.SetCategoryHidden(catId, true);
                            }
                            else if (cat.SubCategories.Size > 0)
                            {
                                view.SetCategoryHidden(catId, false);
                            }
                        }
                    }

                    _ = trx.Commit();
                }
            }
            finally
            {
                logger?.LogDebug("Set categories to visible for view {ViewName}", view.Name);

                if (!trx.HasEnded())
                {
                    _ = trx.RollBack();
                }
            }

        }


        public static void SetCategoryTransparency(Document doc, View3D view, Category category, int transparency = 15, bool halftone = false)
        {
            ElementId catId = category.Id;
            OverrideGraphicSettings graphics;
            if (view.IsCategoryOverridable(catId))
            {
                graphics = new OverrideGraphicSettings();
                graphics = graphics.SetHalftone(halftone);
                graphics = graphics.SetSurfaceTransparency(transparency);
                TransactionHelper.CreateTransaction(doc, "Override", () =>
                {
                    view.SetCategoryOverrides(catId, graphics);
                });
            }
        }

        public static bool SetCategoryVisibleSafe(View view, BuiltInCategory category, ILogger? logger = null)
        {
            try
            {
                Category? cat = Category.GetCategory(view.Document, category);

                if (cat is null || !view.CanCategoryBeHidden(cat.Id))
                {
                    return false;
                }

                if (view.GetCategoryHidden(cat.Id))
                {
                    view.SetCategoryHidden(cat.Id, false);
                    return true;
                }
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                logger?.LogWarning(ex, "Cannot modify category visibility for {Category}", category);
            }

            return false;
        }

        #endregion


        #region CustomColor
        public static ElementId GetSolidFillPatternId(Document doc)
        {
            ElementId solidFillPatternId = ElementId.InvalidElementId;
            foreach (FillPatternElement fp in doc.CollectElements().OfClass<FillPatternElement>())
            {
                FillPattern pattern = fp.GetFillPattern();
                if (pattern != null && pattern.IsSolidFill)
                {
                    solidFillPatternId = fp.Id;
                    break;
                }
            }
            return solidFillPatternId;
        }

        #endregion


        #region Colorize


        //    }
        //}

        #endregion


        #region ViewFilter

        public static void CreateViewFilter(Document doc, View view, Element elem, ElementFilter filter)
        {
            string filterName = "Filter" + elem.Name;
            OverrideGraphicSettings ogSettings = new();
            IList<ElementId> categories = CheckFilterableCategoryByElement(elem);
            ParameterFilterElement prmFilter = ParameterFilterElement.Create(doc, filterName, categories, filter);

            // Ensure filter is added to the view before applying overrides
            if (!view.GetFilters().Contains(prmFilter.Id))
            {
                view.AddFilter(prmFilter.Id);
            }

            ogSettings = ogSettings.SetProjectionLineColor(new Color(255, 0, 0));
            view.SetFilterOverrides(prmFilter.Id, ogSettings);
        }


        private static IList<ElementId> CheckFilterableCategoryByElement(Element elem)
        {
            ICollection<ElementId> catIds = ParameterFilterUtilities.GetAllFilterableCategories();
            IList<ElementId> categories = [];
            foreach (ElementId catId in catIds)
            {
                if (elem.Category.Id == catId)
                {
                    categories.Add(catId);
                    break;
                }
            }
            return categories;
        }

        #endregion


        #region ViewSheet

        public static void OpenView(UIDocument uidoc, View view, ILogger? logger = null)
        {
            ActivateView(uidoc, view, logger);

            IList<UIView> allviews = uidoc.GetOpenUIViews();

            if (view.IsValidObject && allviews.Count > 1)
            {
                foreach (UIView uv in allviews)
                {
                    try
                    {
                        if (view.Id == uv.ViewId)
                        {
                            uv.ZoomSheetSize();
                        }
                        else
                        {
                            uv.Close();
                            uv.Dispose();
                        }
                    }
                    catch (Exception ex)
                    {
                        logger?.LogError(ex, "Failed to close view {ViewId} while opening {ViewName}", uv.ViewId, view.Name);
                    }
                }
            }
        }


        private static void ActivateView(UIDocument uidoc, View view, ILogger? logger = null)
        {
            lock (uidoc)
            {
                try
                {
                    uidoc.ActiveView = view;
                    uidoc.RefreshActiveView();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to activate view {ViewName}", view.Name);
                }
                finally
                {
                    logger?.LogDebug("Activated view: {ViewName}", view.Name);
                }
            }
        }

        #endregion


        public static void CropAroundRoom(Room room, View view)
        {
            if (view != null)
            {
                IList<IList<BoundarySegment>> segments = room.GetBoundarySegments(new SpatialElementBoundaryOptions());

                if (segments != null)  // Помещение может не иметь замкнутой границы
                {
                    foreach (IList<BoundarySegment> segmentList in segments)
                    {
                        CurveLoop loop = new();

                        foreach (BoundarySegment boundarySegment in segmentList)
                        {
                            loop.Append(boundarySegment.GetCurve());
                        }

                        ViewCropRegionShapeManager vcrShapeMgr = view.GetCropRegionShapeManager();

                        vcrShapeMgr.SetCropShape(loop);

                        break;  // Если найдено несколько контуров, используем первый для обрезки
                    }
                }
            }
        }


        public static void HideElementsInView(Document doc, IList<Element> elements, View activeView, ILogger? logger = null)
        {
            List<ElementId> hideIds = [];

            using Transaction trx = new(doc, "HideElements");

            foreach (Element instance in elements.Where(e => e.CanBeHidden(activeView)))
            {
                if (instance is null)
                {
                    continue;
                }

                if (!instance.IsHidden(activeView))
                {
                    hideIds.Add(instance.Id);
                }
            }

            if (hideIds.Count > 0 && TransactionStatus.Started == trx.Start())
            {
                try
                {
                    activeView.HideElements(hideIds);
                    _ = trx.Commit();
                }
                finally
                {
                    logger?.LogDebug("Hidden {Count} elements in view {ViewName}", hideIds.Count, activeView.Name);

                    if (!trx.HasEnded())
                    {
                        _ = trx.RollBack();
                    }
                }
            }
        }


        public static bool IsElementVisibleInView(this View view, Element element)
        {
            FilterRule idRule = ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ID_PARAM), element.Id);
            return element.Document.CollectElements(view.Id)
                .WherePasses(new ElementCategoryFilter(element.Category.Id))
                .WherePasses(new ElementParameterFilter(idRule))
                .WhereElementIsNotElementType()
                .Any();
        }

    }
}
