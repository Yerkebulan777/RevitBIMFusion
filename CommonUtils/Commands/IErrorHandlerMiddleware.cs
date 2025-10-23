using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public interface IErrorHandlerMiddleware
{
    Result Execute(Func<Result> action, string commandId, MessageWrapper message, ElementSet elements);
}
