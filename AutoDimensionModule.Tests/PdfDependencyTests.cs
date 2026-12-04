using iTextSharp.text.pdf;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PdfDependencyTests
{
    // Каждая ссылка itextsharp должна лежать рядом: иначе в Revit её ищут чужие AssemblyResolve и роняют PdfCopy.
    [Fact]
    public void ItextSharpReferencesShipWithPackage()
    {
        foreach (System.Reflection.AssemblyName reference in typeof(PdfCopy).Assembly.GetReferencedAssemblies())
        {
            if (reference.Name is null or "mscorlib" or "netstandard" || reference.Name.StartsWith("System", StringComparison.Ordinal))
            {
                continue;
            }

            // Revit без binding redirects: нужна именно эта версия сборки, иначе снова AssemblyResolve.
            string path = Path.Combine(AppContext.BaseDirectory, reference.Name + ".dll");
            Assert.True(File.Exists(path), reference.Name);
            Assert.Equal(reference.Version, System.Reflection.AssemblyName.GetAssemblyName(path).Version);
        }
    }
}
