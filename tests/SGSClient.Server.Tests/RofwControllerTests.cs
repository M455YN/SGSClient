using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using SGSClient.Api.Controllers.Legacy;
using SGSClient.Core.DTOs.Rofw;
using SGSClient.Core.Interfaces;

namespace SGSClient.Server.Tests;

public sealed class RofwControllerTests : IAsyncLifetime
{
    private readonly RofwStub _rofw = (RofwStub)(object)DispatchProxy.Create<IRofwLegacyService, RofwStub>();
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(RofwController).Assembly);
        builder.Services.AddSingleton((IRofwLegacyService)(object)_rofw);
        _app = builder.Build();
        _app.MapControllers();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("/api/rofw/update-face", 1, 0, true, FaceSaveResult.Saved, 200, "\"face\":0")]
    [InlineData("/rofw/update-face", 1, 31, true, FaceSaveResult.Saved, 200, "\"face\":31")]
    [InlineData("/api/rofw/update-face", 1, 16, true, FaceSaveResult.Locked, 403, "face_locked")]
    [InlineData("/api/rofw/update-face", 9, 1, true, FaceSaveResult.PlayerMissing, 404, "player_not_found")]
    [InlineData("/api/rofw/update-face", 1, 32, true, FaceSaveResult.Saved, 400, "NewFaceId")]
    [InlineData("/api/rofw/update-face", 1, -1, true, FaceSaveResult.Saved, 400, "NewFaceId")]
    [InlineData("/api/rofw/update-face", 0, 1, true, FaceSaveResult.Saved, 400, "PlayerId")]
    [InlineData("/api/rofw/update-face", 1, 1, false, FaceSaveResult.Saved, 503, "not configured")]
    public async Task UpdateFace_MapsEveryOutcomeToItsStatus(
        string path, int playerId, int newFaceId, bool configured, FaceSaveResult result, int status, string body)
    {
        _rofw.Configured = configured;
        _rofw.FaceResult = result;

        using var response = await _http.PostAsJsonAsync(path, new { PlayerId = playerId, NewFaceId = newFaceId });

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Contains(body, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Health_ReportsWhetherTheDatabaseIsConfigured(bool configured)
    {
        _rofw.Configured = configured;

        Assert.Equal(
            $"{{\"ok\":true,\"database\":{(configured ? "true" : "false")}}}",
            await _http.GetStringAsync("/api/rofw/health"));
    }

    [Theory]
    [InlineData("/api/rofw/top-runs", 0, 12, 0)]
    [InlineData("/rofw/top-runs?offset=5&take=3&playerId=7", 5, 3, 7)]
    public async Task TopRuns_PassesPagingAndReturnsItems(string path, int offset, int take, int playerId)
    {
        var body = await _http.GetStringAsync(path);

        Assert.Equal([offset, take, playerId], _rofw.Args.Take(3));
        Assert.Contains("\"items\":[{\"name\":\"A\",\"face\":1,\"round\":20,\"win\":10,\"fraction\":\"01001\"}]", body);
        Assert.Contains("\"playerFraction\":null", body);
    }

    [Fact]
    public async Task Opponents_AcceptsARequestWithoutTheCoopFields()
    {
        using var response = await _http.PostAsJsonAsync(
            "/api/rofw/opponents", new { PlayerId = 1, PlayerName = "A", LP = 0, Ranked = false, Rounds = 3 });

        Assert.Equal(200, (int)response.StatusCode);
        Assert.Equal(new RofwOpponentsRequest(1, "A", 0, false, 3, Coop: false, PartnerId: 0, StartRound: 0), _rofw.Args[0]);
    }

    [Theory]
    [InlineData(1, 2, 1, 1, 200)]
    [InlineData(1, 2, 40, 65536, 200)]
    [InlineData(0, 2, 1, 1, 400)]
    [InlineData(1, 0, 1, 1, 400)]
    [InlineData(2, 2, 1, 1, 400)]
    [InlineData(1, 2, 0, 1, 400)]
    [InlineData(1, 2, 41, 1, 400)]
    [InlineData(1, 2, 1, 0, 400)]
    [InlineData(1, 2, 1, 65537, 400)]
    public async Task CoopGhost_SavesOnlyValidPairsAndNeverAsRanked(
        int playerId, int partnerId, int round, int compLength, int status)
    {
        var ghost = new RofwAddGhostRequest(playerId, "A", 0, 500, true, round, "1", new string('x', compLength), partnerId);

        using var response = await _http.PostAsJsonAsync("/api/rofw/coop/ghost", ghost);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(status == 200 ? ghost with { Ranked = false } : null, _rofw.Args.FirstOrDefault());
    }

    [Fact]
    public async Task AddGhost_IgnoresPartnerId()
    {
        var ghost = new RofwAddGhostRequest(1, "A", 0, 500, true, 1, "1", "x", PartnerId: 2);

        using var response = await _http.PostAsJsonAsync("/api/rofw/add-ghost", ghost);

        Assert.Equal(200, (int)response.StatusCode);
        Assert.Equal(ghost with { PartnerId = 0 }, _rofw.Args[0]);
    }

    public class RofwStub : DispatchProxy
    {
        public bool Configured { get; set; } = true;
        public FaceSaveResult FaceResult { get; set; }
        public object?[] Args { get; private set; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == "get_IsConfigured")
            {
                return Configured;
            }

            Args = args!;
            return method.Name switch
            {
                nameof(IRofwLegacyService.UpdateFaceAsync) => Task.FromResult(FaceResult),
                nameof(IRofwLegacyService.GetTopRunsAsync) => Task.FromResult(
                    new RofwTopRunsResponse([new RofwTopRun("A", 1, 20, 10, "01001")], -1, -1, null)),
                nameof(IRofwLegacyService.GetOpponentsAsync) => Task.FromResult(new RofwOpponentsResponse([])),
                nameof(IRofwLegacyService.AddGhostAsync) => Task.CompletedTask,
                _ => throw new NotSupportedException(method.Name)
            };
        }
    }
}
