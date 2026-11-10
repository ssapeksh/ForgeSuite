using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.FlowForge.Domain;

namespace FlowForge.UnitTests;

/// <summary>Phase 5 · P5-1 (ADR-008): the lines of a stock request, the rules that need no catalog.</summary>
public sealed class RequestLineTests
{
    private static readonly Guid Alice = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Bolts = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Cable = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid Pune = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid Mumbai = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private const int StockTypeId = 3;

    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.Zero));

    private static RequestLineInput L(Guid product, Guid warehouse, decimal quantity) => new(product, warehouse, quantity);

    private static RequestDetails Stock(params RequestLineInput[] lines) =>
        new(StockTypeId, null, RequestPriority.Normal, RequiresStock: true, lines);

    private BusinessRequest Draft(RequestDetails details) =>
        new("Parts for line 3", "Bolts and cable for the repair.", Alice, details, new RaisedFrom(7, 3), _clock);

    [Fact]
    public void ANewStockRequest_KeepsItsLines_NumberedInOrder()
    {
        var request = Draft(Stock(L(Bolts, Pune, 100), L(Cable, Pune, 12.5m)));

        Assert.Equal([(1, Bolts, Pune, 100m), (2, Cable, Pune, 12.5m)],
            request.Lines.Select(l => (l.LineNumber, l.ProductId, l.WarehouseId, l.Quantity)));
        Assert.All(request.Lines, l => Assert.Null(l.ReservationId)); // filled at approval (P5-2)
    }

    [Fact]
    public void EditingADraft_ReplacesItsLinesAsAWhole()
    {
        var request = Draft(Stock(L(Bolts, Pune, 100), L(Cable, Pune, 12.5m)));

        request.UpdateDraft(Alice, "Parts for line 3", "Only cable now.", Stock(L(Cable, Mumbai, 20)), _clock);

        var line = Assert.Single(request.Lines);
        Assert.Equal((1, Cable, Mumbai, 20m), (line.LineNumber, line.ProductId, line.WarehouseId, line.Quantity));
    }

    [Fact]
    public void ChangingToATypeWithoutStock_WithNoLines_ClearsThem()
    {
        var request = Draft(Stock(L(Bolts, Pune, 100)));

        request.UpdateDraft(Alice, "Parts for line 3", "Not stock after all.", new RequestDetails(RequestType.GeneralId, null, RequestPriority.Normal), _clock);

        Assert.Empty(request.Lines);
    }

    public static TheoryData<string, RequestDetails> BadLines => new()
    {
        { "request.lines_not_allowed", new RequestDetails(RequestType.GeneralId, null, RequestPriority.Normal, RequiresStock: false, [L(Bolts, Pune, 1)]) },
        { "request.too_many_lines", Stock([.. Enumerable.Range(1, RequestLine.MaxLinesPerRequest + 1).Select(i => new RequestLineInput(Guid.NewGuid(), Pune, i))]) },
        { "request.duplicate_line", Stock(L(Bolts, Pune, 1), L(Cable, Pune, 1), L(Bolts, Pune, 2)) },
        { "request.line_quantity_invalid", Stock(L(Bolts, Pune, 1), L(Cable, Pune, 0)) },
        { "request.line_quantity_invalid", Stock(L(Bolts, Pune, -3)) },
        { "request.line_quantity_invalid", Stock(L(Cable, Pune, 1.2345m)) }, // more than 3 decimals
    };

    [Theory]
    [MemberData(nameof(BadLines))]
    public void BadLines_AreRefused_AsInput_AndTheDraftKeepsItsOldLines(string code, RequestDetails details)
    {
        var request = Draft(Stock(L(Bolts, Pune, 100)));

        var error = Assert.Throws<DomainValidationException>(() => request.UpdateDraft(Alice, "Parts", "Parts again", details, _clock));

        Assert.Equal(code, error.Code);
        Assert.Equal((Bolts, 100m), (request.Lines.Single().ProductId, request.Lines.Single().Quantity));
        Assert.Equal(StockTypeId, request.RequestTypeId); // nothing changed before the refusal
    }

    [Fact]
    public void TheSameProduct_FromTwoWarehouses_IsTwoLines()
    {
        var request = Draft(Stock(L(Bolts, Pune, 60), L(Bolts, Mumbai, 40)));

        Assert.Equal(2, request.Lines.Count);
    }

    [Fact]
    public void TwentyLines_AreAllowed()
    {
        var request = Draft(Stock([.. Enumerable.Range(1, RequestLine.MaxLinesPerRequest).Select(i => new RequestLineInput(Guid.NewGuid(), Pune, i))]));

        Assert.Equal(RequestLine.MaxLinesPerRequest, request.Lines.Count);
    }

    [Fact]
    public void AStockRequest_WithoutLines_CantBeSubmitted_OtherTypesNeedNone()
    {
        var empty = Draft(Stock());
        var error = Assert.Throws<DomainRuleViolationException>(() => empty.EnsureLinesReady(requiresStock: true));
        Assert.Equal("request.lines_required", error.Code);

        Draft(Stock(L(Bolts, Pune, 1))).EnsureLinesReady(requiresStock: true);
        Draft(new RequestDetails(RequestType.GeneralId, null, RequestPriority.Normal)).EnsureLinesReady(requiresStock: false);
    }

    // ---------- P5-2: the final approval's holds ----------

    private static readonly Guid Bob = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const int TeamLead = 20;

    private BusinessRequest Submitted(params RequestLineInput[] lines)
    {
        var request = Draft(Stock(lines));
        request.Submit(Alice, "test", 1, [new(1, "Team lead", TeamLead, null)], _clock);
        return request;
    }

    [Fact]
    public void AnApprovedRequest_RecordsWhichHoldIsWhose_AndItsHistorySaysSo()
    {
        var request = Submitted(L(Bolts, Pune, 4), L(Cable, Pune, 5));
        request.Approve(Bob, [TeamLead], null, _clock);
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        request.RecordReservations(new Dictionary<int, Guid> { [1] = first, [2] = second });

        Assert.Equal([first, second], request.Lines.Select(l => l.ReservationId!.Value));
        Assert.Equal("Stock reserved for 2 line(s).", request.History.Single(e => e.Action == RequestAction.Approved).Details);
    }

    [Fact]
    public void Holds_AreRecordedOnlyOnAnApprovedRequest_AndForEveryLine()
    {
        var pending = Submitted(L(Bolts, Pune, 4), L(Cable, Pune, 5));
        Assert.Equal("request.not_approved",
            Assert.Throws<DomainRuleViolationException>(() => pending.RecordReservations(new Dictionary<int, Guid> { [1] = Guid.NewGuid(), [2] = Guid.NewGuid() })).Code);

        pending.Approve(Bob, [TeamLead], null, _clock);
        Assert.Throws<ArgumentException>(() => pending.RecordReservations(new Dictionary<int, Guid> { [1] = Guid.NewGuid() })); // a caller bug
        Assert.All(pending.Lines, l => Assert.Null(l.ReservationId));
    }

    [Fact]
    public void ARejection_SaysHowManyEarlyHoldsItGaveBack_OnlyWhenThereWereAny()
    {
        var withHolds = Submitted(L(Bolts, Pune, 4));
        withHolds.Reject(Bob, [TeamLead], "Not this quarter", _clock);
        withHolds.RecordReleasedHolds(1);
        Assert.Equal("Released 1 stock hold(s) left by an earlier approval attempt.", withHolds.History.Single(e => e.Action == RequestAction.Rejected).Details);

        var without = Submitted(L(Bolts, Pune, 4));
        without.Reject(Bob, [TeamLead], "Not this quarter", _clock);
        without.RecordReleasedHolds(0);
        Assert.Null(without.History.Single(e => e.Action == RequestAction.Rejected).Details);
    }

    [Fact]
    public void Editing_IsCheckedForWhoAndWhen_BeforeTheLines()
    {
        var request = Draft(Stock(L(Bolts, Pune, 1)));
        var notAllowed = new RequestDetails(RequestType.GeneralId, null, RequestPriority.Normal, RequiresStock: false, [L(Bolts, Pune, 1)]);

        // Someone else editing gets "not yours" (403), not a complaint about their input.
        Assert.Throws<DomainForbiddenException>(() => request.UpdateDraft(Guid.NewGuid(), "Parts", "Parts again", notAllowed, _clock));
    }
}
