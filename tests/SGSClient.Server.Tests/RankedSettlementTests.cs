using SGSClient.Infrastructure.Server.Services;

namespace SGSClient.Server.Tests;

public class RankedSettlementTests
{
    [Theory]
    [InlineData(2, "10010", true)]
    [InlineData(1, "10000", true)]
    [InlineData(5, "11111", true)]
    [InlineData(2, null, true)]
    [InlineData(1, "10010", false)]
    [InlineData(2, "1001", false)]
    [InlineData(2, "1x010", false)]
    [InlineData(0, "00000", false)]
    public void ValidateSelection(int count, string? mask, bool expected)
    {
        var request = new StartRun(Guid.NewGuid(), count, FractionMask: mask);
        Assert.Equal(expected, request.HasValidSelection());
    }

    // A and F are 0-0 and 1-1, E is 1-0, B is 0-1.
    private static SubmitRun Run(string log, int wins, bool risk = false, bool abandoned = false) =>
        new(Guid.NewGuid(), wins, log.Length, risk, abandoned, log, 17);

    [Theory]
    [InlineData("AAAAAAAFFF", 10, false, false)]
    [InlineData("EEEEEEEEEEFF", 12, true, false)]
    [InlineData("AAAAAAABBB", 7, false, false)]
    [InlineData("BBBB", 0, false, false)]
    [InlineData("BBEEEEBBB", 4, false, false)]
    [InlineData("AAAAAAAB", 7, false, true)]
    [InlineData("", 0, false, true)]
    [InlineData("EEEEEEEEEEBBB", 10, true, false)]
    public void ReconstructsLivesDrawsAndEndOfRun(string log, int wins, bool risk, bool abandoned)
    {
        var report = Run(log, wins, risk, abandoned);
        Assert.True(report.Valid);
        Assert.Null(report.ReviewReason(17, 1000));
    }

    [Theory]
    [InlineData("AAAAAAA", 7, false, "finish")]
    [InlineData("BBBBB", 0, false, "after-end")]
    [InlineData("EEEEEEEEEEB", 10, false, "after-end")]
    [InlineData("EEEEEEEEEEEEA", 12, true, "after-end")]
    [InlineData("AAAAAAAAAA", 9, false, "score")]
    [InlineData("P", 1, false, "rows")]
    public void HoldsInconsistentReports(string log, int wins, bool risk, string why) =>
        Assert.Equal(why, Run(log, wins, risk).ReviewReason(17, 1000));

    [Fact]
    public void RoutesMissingOrSuspiciousEvidenceToReview()
    {
        var valid = Run("EEEEEEEEEE", 10);
        Assert.Equal("seed", valid.ReviewReason(42, 100));
        Assert.Equal("duration", valid.ReviewReason(17, 1));
        Assert.Equal("incomplete", (valid with { Rounds = 11 }).ReviewReason(17, 100));
        Assert.Equal("legacy", (valid with { RoundLog = null }).ReviewReason(17, 100));
        Assert.Equal("legacy", valid.ReviewReason(0, 100));
        Assert.False((valid with { RoundLog = "!" }).Valid);
        Assert.False((valid with { Wins = 11, Rounds = 11 }).Valid);
    }

    [Theory]
    [InlineData(90, 7, false, 4, 124)]
    [InlineData(90, 10, false, 1, 178)]
    [InlineData(300, 0, false, 1, 300)]
    [InlineData(999, 0, false, 1, 981)]
    public void ComputesPointsOnServer(int lp, int wins, bool risk, int fractions, int expected) =>
        Assert.Equal(expected, RankedRuns.Score(lp, wins, risk, fractions));
}
