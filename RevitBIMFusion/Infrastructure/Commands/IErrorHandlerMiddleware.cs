
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;

namespace RevitBIMFusion.Infrastructure.Commands;

public interface IErrorHandlerMiddleware
{
    Result Execute(Func<Result> action, string commandId, MessageWrapper message, ElementSet elements);
}
