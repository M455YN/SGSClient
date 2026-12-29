namespace SGSClient.Core.DTOs.Rofw;

public sealed record RofwScoreResponse(int Id, int LP);

/// <param name="OnlyIfLonger">true = nadpisz tylko, gdy nowy zapis jest dłuższy niż ten w bazie (tak robi gra).</param>
public sealed record RofwUpdateAchievementsRequest(int PlayerId, string NewValue, bool OnlyIfLonger = false);

public sealed record RofwUpdateFaceRequest(
    [param: System.ComponentModel.DataAnnotations.Range(1, int.MaxValue)] int PlayerId,
    [property: System.Text.Json.Serialization.JsonRequired]
    [param: System.ComponentModel.DataAnnotations.Range(0, 31)] int NewFaceId);

public enum FaceSaveResult { PlayerMissing = 0, Saved = 1, Locked = 2 }

public sealed record RofwSaveStatsRequest(
    int PlayerId,
    int Round,
    bool IsWin,
    string Comp,
    int Win,
    int Lose,
    string Fraction);

public sealed record RofwLoginRequest(string Username, string Password);

public sealed record RofwLoginResponse(
    int Id,
    string Name,
    int LP,
    int Face,
    string Synergies,
    string Achievements,
    string Token);

public sealed record RofwRegisterRequest(string Username, string Email, string Password);

public sealed record RofwUpdateSynergiesRequest(int PlayerId, string NewValue);

// ---- Autobattler: ranking, karta gracza, przeciwnicy ("duchy") ----

/// <param name="PlayerIds">Id graczy na stronie rankingu (posortowane po LP malejąco).</param>
/// <param name="PlayerPosition">Miejsce zapytanego gracza, -1 gdy nie podano gracza albo go nie ma.</param>
/// <param name="BestName">Gracz z najwyższą rundą w Stats, pusty gdy brak danych.</param>
public sealed record RofwRankingResponse(
    IReadOnlyList<int> PlayerIds,
    int PlayerPosition,
    string BestName,
    int BestWin);

/// <summary>Jedno podejście z gry swobodnej (tabela Stats) do księgi „Najlepsi gracze” w namiocie.</summary>
/// <param name="Fraction">Frakcje tego podejścia jako maska "01001" (kolejność Fraction.fractionType).</param>
public sealed record RofwTopRun(string Name, int Face, int Round, int Win, string Fraction);

/// <param name="Items">Podejścia, w których ktoś doszedł najdalej (runda, potem wygrane).</param>
/// <param name="PlayerPosition">Miejsce najlepszego podejścia zapytanego gracza, -1 gdy brak.</param>
/// <param name="PlayerRound">Runda najlepszego podejścia zapytanego gracza, -1 gdy brak.</param>
/// <param name="PlayerFraction">Frakcje najlepszego podejścia zapytanego gracza, null gdy brak.</param>
public sealed record RofwTopRunsResponse(
    IReadOnlyList<RofwTopRun> Items,
    int PlayerPosition,
    int PlayerRound,
    string? PlayerFraction);

/// <param name="Fraction">Najczęściej grana frakcja jako maska "01001", "00000" gdy brak gier.</param>
public sealed record RofwPlayerCardResponse(
    int Id,
    string Name,
    int Face,
    double AvgWin,
    int LP,
    string Fraction);

/// <param name="Rounds">Dla ilu rund od StartRound dobrać przeciwnika.</param>
public sealed record RofwOpponentsRequest(int PlayerId, string PlayerName, int LP, bool Ranked, int Rounds, bool Coop = false, int PartnerId = 0, int StartRound = 0, int ThirdPlayerId = 0);

/// <param name="Found">false = brak zapisanego przeciwnika na tę rundę (gra wstawia "System").</param>
public sealed record RofwOpponent(
    bool Found,
    int Id,
    string Version,
    string Name,
    int FaceId,
    int LP,
    int PlayerId,
    string Comp,
    int Round);

public sealed record RofwOpponentsResponse(IReadOnlyList<RofwOpponent> Items);

/// <param name="CurrentRound">StatsManager.Round z gry; tabela liczona z niego, w kolumnie Round ląduje CurrentRound - 1.</param>
public sealed record RofwAddGhostRequest(
    int PlayerId,
    string Name,
    int FaceId,
    int LP,
    bool Ranked,
    int CurrentRound,
    string Version,
    string Comp,
    int PartnerId = 0, int ThirdPlayerId = 0);
