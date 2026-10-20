using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FlowForge.UnitTests;

/// <summary>The BuildingBlocks pieces FlowForge's concurrency relies on (ADR-004): entity tags, If-Match, the 409 handler.</summary>
public sealed class ConcurrencyPlumbingTests
{
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xD1];
    private static readonly string Tag = EntityTag.Format(RowVersion);

    [Fact]
    public void EntityTag_IsTheBase64RowVersion_InQuotes()
    {
        Assert.Equal("\"AAAAAAAAB9E=\"", Tag);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoHeader_IsNoCondition(string? header)
    {
        Assert.Null(IfMatch.Parse(header));
    }

    [Theory]
    [InlineData("\"AAAAAAAAB9E=\"", true)]
    [InlineData("AAAAAAAAB9E=", true)]                       // unquoted single tag: accepted
    [InlineData("*", true)]
    [InlineData("\"other\", \"AAAAAAAAB9E=\"", true)]        // a list: any one may match
    [InlineData("W/\"AAAAAAAAB9E=\"", false)]                // weak never satisfies If-Match
    [InlineData("\"AAAAAAAAB9I=\"", false)]                  // a different version
    public void Matches_UsesStrongComparison(string header, bool matches)
    {
        Assert.Equal(matches, IfMatch.Parse(header)!.Matches(Tag));
    }

    [Fact]
    public void MalformedTag_Is400()
    {
        var error = Assert.Throws<DomainValidationException>(() => IfMatch.Parse("\"unterminated"));
        Assert.Equal("concurrency.if_match_invalid", error.Code);
    }

    [Fact]
    public async Task SaveTimeConcurrencyConflict_Becomes409WithACode()
    {
        var problems = new RecordingProblemDetails();
        var context = new DefaultHttpContext();

        var handled = await new PersistenceExceptionHandler(problems).TryHandleAsync(context, new DbUpdateConcurrencyException("stale"), default);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        Assert.Equal("concurrency.conflict", problems.Last!.ProblemDetails.Extensions["code"]);
    }

    [Fact]
    public async Task OtherExceptions_AreLeftToTheDefaultHandler()
    {
        var handled = await new PersistenceExceptionHandler(new RecordingProblemDetails())
            .TryHandleAsync(new DefaultHttpContext(), new DbUpdateException("not a unique violation"), default);

        Assert.False(handled);
    }

    private sealed class RecordingProblemDetails : IProblemDetailsService
    {
        public ProblemDetailsContext? Last { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Last = context;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Last = context;
            return ValueTask.FromResult(true);
        }
    }
}
