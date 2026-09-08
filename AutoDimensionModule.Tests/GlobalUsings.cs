// WHY: tes-linked исходники и тесты видят stub XYZ/Outline как Autodesk.Revit.DB
// (см. RevitStubs/). Не удалять: после Clean/Code Cleanup VS иначе сыпет CS0246 на XYZ.
global using Autodesk.Revit.DB;
