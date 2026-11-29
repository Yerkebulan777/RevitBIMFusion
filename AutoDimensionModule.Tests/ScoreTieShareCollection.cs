using Xunit;

namespace AutoDimensionModule.Tests;

// Tests in this collection change the static DimLineScoreTieShare, so nothing runs beside them.
[CollectionDefinition("Score tie share", DisableParallelization = true)]
public sealed class ScoreTieShareCollection;
