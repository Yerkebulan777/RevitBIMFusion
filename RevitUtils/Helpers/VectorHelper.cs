using Autodesk.Revit.DB;

namespace RevitUtils.Helpers
{
    public class VectorHelper
    {
        public static XYZ CalculateCentroid(IEnumerable<XYZ> points)
        {
            int count = points.Count();

            double avgX = points.Sum(p => p.X) / count;
            double avgY = points.Sum(p => p.Y) / count;
            double avgZ = points.Sum(p => p.Z) / count;

            return new XYZ(avgX, avgY, avgZ);
        }

        public static XYZ CalculateAverageDirection(IEnumerable<XYZ> directions)
        {
            double mxx = 0, mxy = 0, mxz = 0;
            double myy = 0, myz = 0, mzz = 0;

            foreach (XYZ vec in directions)
            {
                if (!vec.IsZeroLength())
                {
                    mxx += vec.X * vec.X;
                    mxy += vec.X * vec.Y;
                    mxz += vec.X * vec.Z;
                    myy += vec.Y * vec.Y;
                    myz += vec.Y * vec.Z;
                    mzz += vec.Z * vec.Z;
                }
            }

            XYZ eigenvector = new XYZ(1, 1, 1).Normalize();

            for (int idx = 0; idx < directions.Count(); idx++)
            {
                double newX = (mxx * eigenvector.X) + (mxy * eigenvector.Y) + (mxz * eigenvector.Z);
                double newY = (mxy * eigenvector.X) + (myy * eigenvector.Y) + (myz * eigenvector.Z);
                double newZ = (mxz * eigenvector.X) + (myz * eigenvector.Y) + (mzz * eigenvector.Z);

                XYZ newEigenvector = new XYZ(newX, newY, newZ).Normalize();

                if (eigenvector.IsAlmostEqualTo(newEigenvector))
                {
                    return newEigenvector;
                }

                eigenvector = newEigenvector;
            }

            return eigenvector;
        }

        public static bool IsParallel(XYZ vectorA, XYZ vectorB, double tolerance)
        {
            if (vectorA is null)
            {
                throw new ArgumentNullException(nameof(vectorA));
            }
            if (vectorB is null)
            {
                throw new ArgumentNullException(nameof(vectorB));
            }

            double length = Math.Abs(vectorA.CrossProduct(vectorB).GetLength());

            return length < tolerance;
        }


        public static bool IsPerpendicular(XYZ vectorA, XYZ vectorB, double tolerance)
        {
            // Для перпендикулярных векторов скалярное произведение равно 0
            return Math.Abs(vectorA.DotProduct(vectorB)) < tolerance;
        }


        public static bool IsParallel(XYZ vectorA, XYZ vectorB)
        {
            return vectorA.CrossProduct(vectorB).IsZeroLength();
        }


    }
}
