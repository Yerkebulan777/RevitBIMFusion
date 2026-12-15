namespace Autodesk.Revit.DB;

public sealed class Line : IDisposable
{
    private Line(XYZ start, XYZ end)
    {
        Start = start;
        End = end;
    }

    public XYZ Start { get; }

    public XYZ End { get; }

    public XYZ Origin => Start;

    public void Dispose() { }

    public XYZ Direction => (End - Start).Normalize();

    public XYZ GetEndPoint(int index) => index == 0 ? Start : End;

    public static Line CreateBound(XYZ start, XYZ end) => new(start, end);
}
