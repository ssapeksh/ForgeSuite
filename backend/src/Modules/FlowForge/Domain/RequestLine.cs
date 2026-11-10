using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.FlowForge.Domain;

/// <summary>
/// One item a stock request needs (ADR-008): a product from a warehouse, and how much. Product and warehouse are
/// StockPilot ids (no foreign key across schemas, DB design rule 2), checked through the catalog contract. The
/// reservation id is filled when the final approval reserves the stock (P5-2).
/// </summary>
public sealed class RequestLine
{
    public const int MaxLinesPerRequest = 20;

    // The same precision as StockPilot's quantities, so a line can always become a reservation.
    public const int QuantityPrecision = 18;
    public const int QuantityScale = 3;

    private RequestLine()
    {
    }

    internal RequestLine(int lineNumber, RequestLineInput input)
    {
        LineNumber = lineNumber;
        ProductId = input.ProductId;
        WarehouseId = input.WarehouseId;
        Quantity = input.Quantity;
    }

    public int Id { get; private set; }
    public Guid BusinessRequestId { get; private set; }

    /// <summary>1, 2, 3… in the order the requester listed them.</summary>
    public int LineNumber { get; private set; }

    public Guid ProductId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }

    /// <summary>The StockPilot reservation holding this line's stock; null until the request is approved (P5-2).</summary>
    public Guid? ReservationId { get; private set; }

    internal void HeldBy(Guid reservationId) => ReservationId = reservationId;

    /// <summary>
    /// The rules that need no catalog: lines only where the request type needs stock, at most
    /// <see cref="MaxLinesPerRequest"/>, one line per (product, warehouse), and a positive quantity with at most
    /// <see cref="QuantityScale"/> decimals. All 400s: the input itself is wrong.
    /// </summary>
    public static void Validate(IReadOnlyList<RequestLineInput> lines, bool requiresStock)
    {
        if (lines.Count == 0)
            return;
        if (!requiresStock)
            throw new DomainValidationException("request.lines_not_allowed", "Only request types that need stock can have lines.");
        if (lines.Count > MaxLinesPerRequest)
            throw new DomainValidationException("request.too_many_lines", $"A request can have at most {MaxLinesPerRequest} lines.");
        if (lines.GroupBy(l => (l.ProductId, l.WarehouseId)).Any(g => g.Count() > 1))
            throw new DomainValidationException("request.duplicate_line",
                "Each product and warehouse pair can appear only once; add the quantities together.");

        var invalid = lines.Select((l, i) => (Line: l, Number: i + 1))
            .FirstOrDefault(x => x.Line.Quantity <= 0 || decimal.Round(x.Line.Quantity, QuantityScale) != x.Line.Quantity);
        if (invalid.Line is not null)
            throw new DomainValidationException("request.line_quantity_invalid",
                $"Line {invalid.Number}: the quantity must be more than zero, with at most {QuantityScale} decimal places.");
    }
}

/// <summary>A line as the requester enters it.</summary>
public sealed record RequestLineInput(Guid ProductId, Guid WarehouseId, decimal Quantity);
