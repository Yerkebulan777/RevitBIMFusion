using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

/// <summary>
/// Тесты <see cref="WallContourRayCloser"/> — самого сложного и самого меняемого модуля
/// (последние коммиты: «отсечь T-стыки», «параллельные хорды дуг», «уточнить порог»).
/// Пороги — боевые значения из DimensionThresholds (мм), tolerance=1e-9 как в проде.
/// </summary>
public sealed class WallContourRayCloserTests
{
    // Боевые пороги контура (мм). Совпадают с AutoDimensionModule/Core/DimensionThresholds.cs.
    private const double MaxExtension = 1500.0;
    private const double NaturalGap = 500.0;
    private const double Tolerance = 1e-9;
    private const double MinTurnSin = 0.5; // sin 30°
    private const double MaxParallelStubSin = 0.17365; // sin 10°
    private const double MaxParallelStubPerp = 500.0;

    private static WallContourSourceSegment Seg(
        long id, double x1, double y1, double x2, double y2, double dx, double dy) =>
        new(id, new TopologyPoint(x1, y1), new TopologyPoint(x2, y2), new TopologyPoint(dx, dy));

    /// <summary>Прямоугольник 4×3 м из 4 осей должен замкнуться в кольцо без висящих концов.</summary>
    [Fact]
    public void Close_FourAxisRectangle_ReturnsClosedRing()
    {
        // 4 стены по осям прямоугольника (центральные линии), углы точно сопрягаются.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),    // низ
            Seg(2, 4000, 0, 4000, 3000, 0, 1),  // право
            Seg(3, 4000, 3000, 0, 3000, -1, 0), // верх
            Seg(4, 0, 3000, 0, 0, 0, -1)        // лево
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.Null(result.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.Equal(4, result.Edges.Count);
        Assert.All(result.Edges, edge => Assert.Equal(WallContourEdgeKind.Wall, edge.Kind));
    }

    /// <summary>&lt; 3 участков → Failure с понятной причиной, пустые рёбра.</summary>
    [Fact]
    public void Close_FewerThanThreeSegments_ReturnsFailure()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 1000, 0, 1000, 1000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.NotNull(result.FailureReason);
        Assert.Empty(result.Edges);
    }

    /// <summary>
    /// T-стык: торец одной стены приходит в середину другой. Пересечение в interior длинной оси
    /// не должно становиться углом контура — короткая стена отбрасывается как interior T-stub
    /// (не попадает ни в Edges, ни в Hangs — просто исчезает).
    /// (Регрессия коммита 9f51a604 «Отсечь T-стыки».)
    /// </summary>
    [Fact]
    public void Close_TJunctionAtInterior_StubFilteredOut()
    {
        // Длинная горизонтальная ось 0..6000, короткая вертикальная приходит в её середину (x=3000).
        // Это T-стык: торец (start=3000,0) короткой оси 2 лежит на interior оси 1 → interior T-stub.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 6000, 0, 1, 0),
            Seg(2, 3000, 0, 3000, 2000, 0, 1),
            // третья ось, чтобы Close не упал на «меньше трёх»
            Seg(3, 0, 0, 0, 2000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        // Короткая вертикаль (id=2) — interior T-stub: не в рёбрах (нет валидного угла) и не в hangs
        // (фильтр IsInteriorTStub отбрасывает её до проверки углов).
        Assert.DoesNotContain(result.Edges, e => e.SourceId == 2);
        Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2);
    }

    /// <summary>
    /// Периметральная стена: один торец образует нормальный угол цепочки, второй приходит
    /// в середину поперечной стены (T-стык). Такая стена — не внутренняя перегородка,
    /// её сторона должна остаться в контуре, T-конец обрезается по собственному торцу.
    /// (Стена 5375678 из TEST_AR2_M3: линия не строилась вообще.)
    /// </summary>
    [Fact]
    public void Close_PerimeterWallWithCornerAndTJunction_KeepsEdge()
    {
        // id=10 — периметральная стена (0,0)..(3000,0).
        //   левый торец (0,0)   — нормальный угол с id=30 (торец в торец);
        //   правый торец (3000,0) — приходит в середину длинной поперечной id=20 → T-стык.
        List<WallContourSourceSegment> segments =
        [
            Seg(10, 0, 0, 3000, 0, 1, 0),
            Seg(20, 3000, -2000, 3000, 2000, 0, 1),
            Seg(30, 0, 0, 0, 2000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        WallContourEdge edge = Assert.Single(result.Edges, e => e.SourceId == 10);
        Assert.Equal(0, edge.Start.X, 6);
        Assert.Equal(0, edge.Start.Y, 6);
        Assert.Equal(3000, edge.End.X, 6);
        Assert.Equal(0, edge.End.Y, 6);
    }

    /// <summary>
    /// Короткая почти параллельная хорда (тесселяция дуги) вдоль более длинного участка
    /// должна отсекаться как redundant parallel stub.
    /// (Регрессия коммита 6cc7bf59 «Ужесточить порог параллельных хорд дуг до 10°».)
    /// </summary>
    [Fact]
    public void Close_ShortParallelChordAlongLongerAxis_StubFiltered()
    {
        // Длинная ось 0..10000 вдоль X. Короткая хорда (длина 1000) почти параллельна (угол 5°),
        // лежит в пределах MaxParallelStubPerp=500 от длинной и перекрывается по along-проекции.
        double angle = Math.Tan(5.0 * Math.PI / 180.0); // ~0.0875 → perp-сдвиг на длине 1000 ≈ 87 мм < 500
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 10000, 0, 1, 0),
            Seg(2, 1000, 1000 * angle * 0.1, 2000, 2000 * angle * 0.1 + 1000 * angle, 1, angle),
            // ещё две оси, чтобы пройти порог «≥ 3»
            Seg(3, 0, -3000, 0, 0, 0, 1),
            Seg(4, 10000, 0, 10000, -3000, 0, -1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        // Хорда id=2 должна быть отфильтрована (не в рёбрах, не в висящих — просто отброшена).
        Assert.DoesNotContain(result.Edges, e => e.SourceId == 2);
        Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2);
    }

    /// <summary>Угол с небольшим удлинением ≤ NaturalGap считается natural (не extension) в статистике.</summary>
    [Fact]
    public void Close_CornerWithinNaturalGap_CountsAsNaturalConnection()
    {
        // Две оси пересекаются за пределами своих торцов на ~200 мм (< NaturalGap=500).
        // Каждое удлинение ≤ naturalGap → natural.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 1200, -200, 1200, 1000, 0, 1),
            Seg(3, 0, 0, 0, 1000, 0, 1),
            Seg(4, 0, 1000, 1000, 1000, 1, 0)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.True(result.Stats.NaturalConnections > 0);
        Assert.Equal(0, result.Stats.ExtensionConnections);
    }

    /// <summary>Удлинение &gt; MaxExtension → пересечение вне band, угол не назначается → hang.</summary>
    [Fact]
    public void Close_CornerBeyondMaxExtension_EndHangs()
    {
        // Две оси почти сходятся, но пересечение их бесконечных прямых далеко за торцами (> 1500 мм).
        // У одной стороны не находится угла → hang.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(2, 4000, 5000, 4000, 6000, 0, 1), // пересечение с осью 1 далеко за концом (x=4000)
            Seg(3, 0, 0, 0, 1000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        // Как минимум у одной оси торец остался висящим.
        Assert.NotEmpty(result.Hangs);
    }

    /// <summary>Параллельные оси (sin=0) не сопрягаются между собой — угол ищется только у непараллельных.</summary>
    [Fact]
    public void Close_ParallelAxes_DoNotConjugate()
    {
        // Две параллельные горизонтальные оси на разной высоте + две вертикальные замыкают прямоугольник.
        // Параллельные между собой не пересекаются (LineIntersection=null) — это нормально.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 0, 3000, 4000, 3000, 1, 0),
            Seg(3, 0, 0, 0, 3000, 0, 1),
            Seg(4, 4000, 0, 4000, 3000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.Null(result.FailureReason);
        Assert.Equal(4, result.Edges.Count);
    }

    /// <summary>Нулевой аргумент segments → ArgumentNullException.</summary>
    [Fact]
    public void Close_NullSegments_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            WallContourRayCloser.Close(
                null!, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp));
    }

    /// <summary>
    /// Шпора внутрь: один торец у середины фасадной оси, второй свободный.
    /// Должна попасть в Dropped (не Hang / не Edges), чтобы не рисоваться красной.
    /// </summary>
    [Fact]
    public void Close_InteriorSpurIntoFacade_DroppedNotHang()
    {
        // Низ фасада 0..6000; шпора из середины вверх; ещё две оси для порога ≥3.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 6000, 0, 1, 0),
            Seg(2, 3000, 0, 3000, 2500, 0, 1), // spur
            Seg(3, 0, 0, 0, 3000, 0, 1),
            Seg(4, 6000, 0, 6000, 3000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.DoesNotContain(result.Edges, e => e.SourceId == 2);
        Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2);
        Assert.Contains(result.Dropped, d => d.SourceId == 2);
    }

    /// <summary>
    /// Прямоугольник 4×3 м + шпора в середину нижней стороны.
    /// После отсева шпоры контур должен замкнуться без Hang.
    /// </summary>
    [Fact]
    public void Close_RectangleWithInteriorSpur_ClosesWithoutHang()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1),
            Seg(5, 2000, 0, 2000, 1500, 0, 1) // spur into bottom
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.Null(result.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.Equal(4, result.Edges.Count);
        Assert.DoesNotContain(result.Edges, e => e.SourceId == 5);
        Assert.Contains(result.Dropped, d => d.SourceId == 5);
    }

    /// <summary>
    /// Длинная колонна: tip с Δperp = NaturalGap «мимо» короткого хоста (проекция за торцом),
    /// свободный конец в комнате. Регрессия TEST_AR2_M3 id=5214437.
    /// </summary>
    [Fact]
    public void Close_ColumnSpurPastHostEnd_DroppedNotHang()
    {
        // Хост короткий 0..1000 по X. Tip колонны при x=1500 (за торцом), y=500 (= NaturalGap).
        // DistanceToLine = 500, IsNearSegmentBand с along=500 — false (вылет 500 на границе?
        // x=1500, length=1000, along=500 → param 1500 > 1500? 1000+500=1500, param<=1500 OK.
        // Безопаснее: tip при x=1600 (вылет 600 > along 500), y=500.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(10, 1600, 500, 1600, 3000, 0, 1), // column past host end
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.DoesNotContain(result.Edges, e => e.SourceId == 10);
        Assert.DoesNotContain(result.Hangs, h => h.SourceId == 10);
        Assert.Contains(result.Dropped, d => d.SourceId == 10);
    }

    /// <summary>
    /// Inset-угол: пересечение на param=1000 у длинного низа и у вертикали (&gt; NaturalGap=500, ≤ ray).
    /// Регрессия TEST_AR2_M3 id=5231296.
    /// </summary>
    [Fact]
    public void Close_LCornerWithThousandMmExtension_ClosesWithoutHang()
    {
        // U-кольцо без левой стены. Низ id=1: 0..10000.
        // Вертикаль id=2 от (1000,-1000): пересечение с низом в (1000,0) — param=1000 на обеих осях.
        // Старт id=2 ниже низа → не interior T на id=1 (иначе BuildEdges обходит conjugacy через T-stub).
        // Верх id=4 от (1000,4000) — tip-в-tip с id=2, без interior T на верхней стене.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 10000, 0, 1, 0),            // длинный низ
            Seg(2, 1000, -1000, 1000, 4000, 0, 1),    // inset-вертикаль, param=1000 у обоих углов
            Seg(3, 10000, 0, 10000, 4000, 0, 1),      // право
            Seg(4, 1000, 4000, 10000, 4000, 1, 0)     // верх от x=1000
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.Null(result.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.DoesNotContain(result.Dropped, d => d.SourceId == 2);
        Assert.Contains(result.Edges, e => e.SourceId == 2);
    }

    /// <summary>
    /// Короткая стена L≤2×ray: пересечение в геометрической середине обеих осей
    /// принимается conjugacy как торец (полоса = ray); без второго угла на оси — Hang.
    /// </summary>
    [Fact]
    public void Close_ShortWallMidIntersection_AcceptsMidAsEndpointWhenMutualAndTurnValid()
    {
        // Две оси L=2000 (≤ 2×MaxExtension=3000), крест в (1000,1000) — param=1000 у обеих (середина).
        // id=3 далеко — без T-стыка с id=2 (иначе interior spur drop).
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 1000, 2000, 1000, 1, 0),      // короткая горизонталь
            Seg(2, 1000, 0, 1000, 2000, 0, 1),      // короткая вертикаль
            Seg(3, 5000, 0, 8000, 0, 1, 0)           // длинный низ без пересечений с 1/2
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        // Conjugacy приняла mid: не interior spur, не T-drop; один угол на ось → Hang.
        Assert.DoesNotContain(result.Dropped, d => d.SourceId == 1 || d.SourceId == 2);
        Assert.Contains(result.Hangs, h => h.SourceId == 1);
        Assert.Contains(result.Hangs, h => h.SourceId == 2);
        Assert.DoesNotContain(result.Edges, e => e.SourceId == 1 || e.SourceId == 2);
    }

    /// <summary>
    /// Участок с T у interior хоста, но free tip уже у торца фасадного L на ~800 мм
    /// (&gt; NaturalGap, ≤ MaxExtension) — не Dropped как spur; участвует в conjugacy.
    /// </summary>
    [Fact]
    public void Close_SpurCandidateWithFreeTipNearLWithinRay_KeptNotDropped()
    {
        // Хост фасада низ: (0,0)..(6000,0). Кандидат id=2: (2000,0)..(2000,2000) — start T на низ.
        // Free tip (2000,2000); L-сосед id=5: (2000,2800)..(5000,2800) — торец в 800 мм от free tip.
        // Фасад: лево/право/верх для контекста контура.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 6000, 0, 1, 0),           // низ (хост T)
            Seg(2, 2000, 0, 2000, 2000, 0, 1),      // кандидат: T start + free end
            Seg(5, 2000, 2800, 5000, 2800, 1, 0),   // L-сосед free tip на 800 мм
            Seg(3, 0, 0, 0, 4000, 0, 1),
            Seg(4, 6000, 0, 6000, 4000, 0, 1),
            Seg(6, 0, 4000, 6000, 4000, 1, 0)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.DoesNotContain(result.Dropped, d => d.SourceId == 2 && d.Reason.StartsWith("interior spur", StringComparison.Ordinal));
        // id=2 не обязан дать Edge (может Hang на одном конце), но не Spur-Dropped.
        Assert.True(
            result.Edges.Any(e => e.SourceId == 2) || result.Hangs.Any(h => h.SourceId == 2),
            "id=2 должен остаться в Edges или Hangs, не только исчезнуть как Dropped spur");
    }

    /// <summary>
    /// Tip мимо короткого хоста (вне band conjugacy, DistanceToLine ≤ NaturalGap),
    /// второй tip у L на ~800 мм. Не Dropped как interior spur hang.
    /// Регрессия TEST_AR2_M3 id=5375771 после endpoint-band.
    /// </summary>
    [Fact]
    public void Close_HangWithOtherTipNearLWithinRay_KeptAsHangNotSpurDropped()
    {
        // Хост 0..1000. Start id=10 при x=2600 (вылет 1600 > ray+length band) y=500 → Δperp=500.
        // Conjugacy с хостом: вне band. End (2600,3000); L id=5 на y=3800 (~800 мм).
        // Seg 2 до y=3000 — иначе end id=5 interior T; seg 3 на y=5000 — иначе end id=10 interior T.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 1000, 0, 1, 0),
            Seg(10, 2600, 500, 2600, 3000, 0, 1),
            Seg(5, 2600, 3800, 6000, 3800, 1, 0),
            Seg(2, 6000, 0, 6000, 3000, 0, 1),
            Seg(3, 6000, 5000, 0, 5000, -1, 0),
            Seg(4, 0, 5000, 0, 0, 0, -1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.DoesNotContain(
            result.Dropped,
            d => d.SourceId == 10 && d.Reason.StartsWith("interior spur hang", StringComparison.Ordinal));
        Assert.Contains(result.Hangs, h => h.SourceId == 10 && h.IsStartEnd);
    }

    /// <summary>
    /// Ближайшая непараллельная ось даёт валидный угол у противоположного tip —
    /// RejectKind висящего tip не ValidButUnassigned.
    /// </summary>
    [Fact]
    public void Close_HangDiagnose_ValidCornerAtOtherTip_NotValidButUnassigned()
    {
        // Левая ось id=2 от угла (0,0) вверх до y=2000 — start сопряжён с низом, end Hang
        // (зазор до любого торца &gt; ray). Ближайший низ даёт валидный угол у start.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 5000, 0, 1, 0),
            Seg(2, 0, 0, 0, 2000, 0, 1),
            Seg(3, 5000, 0, 5000, 4000, 0, 1)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        WallContourHangInfo? hang = result.Hangs.FirstOrDefault(h => h.SourceId == 2 && !h.IsStartEnd);
        Assert.NotNull(hang);
        Assert.NotEqual(WallContourHangRejectKind.ValidButUnassigned, hang!.RejectKind);
    }

    /// <summary>
    /// A×C line-hit вне band на C; оба tip (start A, start C) открыты после conjugacy.
    /// Bridge закрывает пару tip-to-tip ~1118 мм без line-hit у этих tip.
    /// </summary>
    [Fact]
    public void Close_HangTipsWithinRay_BridgeClosesWithoutLineHitAtTips()
    {
        // A id=1: (0,0)..(0,2500). C id=2: start (1300,500), dir ≈(0.515,0.857), len 3000.
        // A×C hit (0,−1665) → SelfOutsideBand; C×D hit onD≈2502 near D end → закрывает C end.
        // tip A start (0,0) ↔ C start (1300,500): ~1393 ≤ 1500; |sin|≈0.515 ≥ 0.5.
        // D id=3 закрывает A end: (0,2500)..(4000,2500).
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 0, 2500, 0, 1),
            Seg(2, 1300, 500, 2845, 3071, 0.515, 0.857),
            Seg(3, 0, 2500, 4000, 2500, 1, 0)
        ];

        TopologyPoint tipA = new(0, 0);
        TopologyPoint tipC = new(1300, 500);
        TopologyPoint expectedMidpoint = (tipA + tipC) * 0.5;
        TopologyPoint dirA = new(0, 1);
        TopologyPoint dirC = new(0.515, 0.857);

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.DoesNotContain(result.Hangs, h => h.SourceId == 1 && h.IsStartEnd);
        Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2 && h.IsStartEnd);
        WallContourEdge edgeA = Assert.Single(result.Edges, e => e.SourceId == 1);
        WallContourEdge edgeC = Assert.Single(result.Edges, e => e.SourceId == 2);

        TopologyPoint bridgedA = NearestEndpoint(edgeA, tipA);
        TopologyPoint bridgedC = NearestEndpoint(edgeC, tipC);
        Assert.True((bridgedA - ProjectOnAxis(tipA, dirA, expectedMidpoint)).Length <= Tolerance);
        Assert.True((bridgedC - ProjectOnAxis(tipC, dirC, expectedMidpoint)).Length <= Tolerance);
    }

    /// <summary>
    /// Те же оси, но tip-to-tip &gt; MaxExtension — bridge не срабатывает, Hang остаётся.
    /// </summary>
    [Fact]
    public void Close_HangTipsBeyondRay_NoBridgeRemainsHang()
    {
        // C start (2000,500): sqrt(2000²+500²)≈2062 &gt; 1500; C end через C×D как в within-ray кейсе.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 0, 2500, 0, 1),
            Seg(2, 2000, 500, 3545, 3071, 0.515, 0.857),
            Seg(3, 0, 2500, 4000, 2500, 1, 0)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.Contains(result.Hangs, h => h.SourceId == 1 && h.IsStartEnd);
    }

    /// <summary>
    /// Пологий излом контура: два участка сходятся торец-в-торец, но поворот меньше
    /// <c>MinTurnSin</c> — conjugacy их не берёт (почти параллельны), merge тоже (не коллинеарны).
    /// Совпавшие торцы — вершина контура, а не разрыв: bridge обязан закрыть оба.
    /// (Дуговая стена 5263949 TEST_AR2_M3: касательная сторона дуги и примыкающая стена 5263947
    /// висли в общей точке (0,−3151) — сторона дуги не рисовалась вовсе.)
    /// </summary>
    [Fact]
    public void Close_ShallowBendAtSharedTip_BridgeClosesBothTips()
    {
        // Прямоугольник 10×8 м, левая сторона сломана в (500,4000) на 14° — |sin| ≈ 0.246 < 0.5.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 10000, 0, 1, 0),
            Seg(2, 10000, 0, 10000, 8000, 0, 1),
            Seg(3, 10000, 8000, 0, 8000, -1, 0),
            Seg(4, 0, 8000, 500, 4000, 0.124, -0.992),
            Seg(5, 500, 4000, 0, 0, -0.124, -0.992)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(
            segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

        Assert.Empty(result.Hangs);
        Assert.Equal(5, result.Edges.Count);

        // Вершина излома сохранена: обе стороны доведены до общего торца.
        WallContourEdge upper = Assert.Single(result.Edges, e => e.SourceId == 4);
        WallContourEdge lower = Assert.Single(result.Edges, e => e.SourceId == 5);
        Assert.Equal(500, upper.End.X, 3);
        Assert.Equal(4000, upper.End.Y, 3);
        Assert.Equal(500, lower.Start.X, 3);
        Assert.Equal(4000, lower.Start.Y, 3);
    }

    private static TopologyPoint NearestEndpoint(WallContourEdge edge, TopologyPoint reference) =>
        (edge.Start - reference).Length <= (edge.End - reference).Length ? edge.Start : edge.End;

    private static TopologyPoint ProjectOnAxis(TopologyPoint start, TopologyPoint direction, TopologyPoint point)
    {
        TopologyPoint unit = direction / direction.Length;
        return start + unit * (point - start).Dot(unit);
    }
}
